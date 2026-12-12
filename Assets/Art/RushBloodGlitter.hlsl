#ifndef RUSH_BLOOD_GLITTER_INCLUDED
#define RUSH_BLOOD_GLITTER_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

// The shear transports neighbouring grains at different speeds. It's linear in
// position, so even a refracted ray can be traced in a single grid traversal.
float3 FluidFrame(float3 p, float2 spin, float2 shear)
{
    float3 q = float3(dot(p.xz, spin), p.y, dot(p.xz, float2(-spin.y, spin.x)));
    q.xy = float2(0.8 * q.x - 0.6 * q.y, 0.6 * q.x + 0.8 * q.y);
    q.yz = float2(0.6 * q.y - 0.8 * q.z, 0.8 * q.y + 0.6 * q.z);
    q.xy += q.yz * shear;
    return q;
}

// Neither screen coordinates nor time take part in selecting the flakes.
float4 GrainSeeds(uint bits)
{
    return float4((bits >> uint4(0, 8, 16, 24)) & 255u) / 255.0;
}

struct FluidRay
{
    float3 origin;
    float3 dir;
    float3 halfDir;
    float lengthInCells;
    float radiusPerCell;
    float footprint;
    float extinction;
    float time;
};

float4 Flake(FluidRay ray, float3 cell, float3 offset, float4 seed, float presence, float scale)
{
    // The closest point on the ray gives this flake's actual depth, even when
    // its diameter is much smaller than the distance between cell boundaries.
    float3 delta = cell + 0.5 + offset - ray.origin;
    float travel = dot(delta, ray.dir);
    float3 radial = delta - travel * ray.dir;
    float r2 = dot(radial, radial);
    if (r2 > 0.09 || travel <= 0.0 || travel >= ray.lengthInCells) return 0;
    float depth = travel * ray.radiusPerCell;
    float toWall = min(travel, ray.lengthInCells - travel) * ray.radiusPerCell;
    presence *= smoothstep(0.035, 0.14, toWall);

    // Tumble a thin, chipped plate with its own phase and angular velocity.
    float phase = TWO_PI * seed.y + ray.time * (0.55 + 1.45 * seed.z);
    float2 turn;
    sincos(phase, turn.y, turn.x);
    float tilt = 1.58 * seed.w - 0.79 + 0.19 * turn.x;
    float3 normal = float3(turn * sqrt(1.0 - tilt * tilt), tilt);
    float facing = abs(dot(normal, ray.dir));
    float size = lerp(0.42, seed.x * seed.x, _GlitterSizeVariation);
    float radius = scale * _GlitterSize * (0.019 + 0.076 * size);
    float shard = smoothstep(0.32, 0.90, size);
    float foreshortening = dot(normal, radial) / (0.32 + facing);
    float shape = sqrt(r2 + (0.7 + 2.1 * shard) * foreshortening * foreshortening);
    float cut = abs(dot(radial, float3(turn.y, -turn.x, 0.45)) + radius * 0.26);
    shape = max(shape, shard * cut * 1.46);

    // Only blur the submerged grains. Limit the support to the current cell
    // and reduce coverage as a flake becomes smaller than the pixel footprint.
    float blur = depth * _InternalSoftness;
    float support = min(0.30, 0.5 - Max3(abs(offset.x), abs(offset.y), abs(offset.z)));
    float width = min(0.45 * support, max(0.006, 0.52 * ray.footprint + 0.034 * blur));
    float filtered = min(support - width, max(radius, 0.42 * ray.footprint));
    float cover = 1.0 - smoothstep(filtered - width, filtered + width, shape);
    cover *= presence * min(1.0, radius / filtered) / (1.0 + 1.5 * blur);

    float alignment = saturate(abs(dot(normal, ray.halfDir)));
    float specular = pow(alignment, 2.0 / (_GlitterRoughness * _GlitterRoughness));
    float3 tint = lerp(_GoldColor.rgb, float3(1.0, 0.94, 0.76), specular * 0.8);
    float3 reflected = tint * (0.38 + 0.31 * facing + 0.72 * Pow4(alignment)
        + _GlitterHighlightStrength * specular);
    float3 transmission = exp(-ray.extinction * depth * float3(0.64, 0.98, 1.48));
    return float4(reflected * transmission, transmission.r) * cover;
}

float4 SampleCloud(FluidRay ray, float3 cell)
{
    float3 swirl = sin(cell.yzx * 0.52 + ray.time * float3(0.63, -0.48, 0.57));
    float plume = sin(dot(cell, float3(0.47, -0.54, 0.43)) + 2.0 * swirl.y + 1.55 * swirl.z);
    float cluster = smoothstep(-0.24, 0.85, plume + 0.68 * swirl.x);
    float density = _GlitterDensity * lerp(1.0, 0.04 + 1.22 * cluster, _ClusterStrength);
    uint key = JenkinsHash(uint3(cell));
    float4 seeds = GrainSeeds(key);
    float presence = saturate((density - seeds.w) * 12.0);
    if (presence <= 0.0) return 0;

    // Group a flake with two finer flecks. Keep offsets inside the cell while
    // allowing local eddies to displace the group.
    float3 drift = swirl * (0.065 * _FlowStrength);
    float3 centre = (seeds.xyz - 0.5) * 0.65 + drift;
    float4 a = GrainSeeds(JenkinsHash(key));
    float4 b = GrainSeeds(JenkinsHash(key + 1u));
    float4 c = GrainSeeds(JenkinsHash(key + 2u));
    float3 posB = centre * 0.16 + 0.69 * (b.yzw - 0.5);
    float3 posC = centre * 0.32 + 0.56 * (c.zwy - 0.5);
    float4 grain = Flake(ray, cell, centre, a, presence, 1.0);
    float4 dust = Flake(ray, cell, posB, b, presence, 0.64);
    float4 fine = Flake(ray, cell, posC, c, presence, 0.39);
    return grain + (1.0 - grain.a) * (dust + (1.0 - dust.a) * fine);
}

float4 TraceGlitter(float3 entry, float3 dir, float chord, float pixel, float extinction, float3 halfDir)
{
    const float cellsPerRadius = 6.5;
    FluidRay ray;
    ray.time = _Time.y * _FlowSpeed;
    float2 spin;
    sincos(0.67 + ray.time * 0.34, spin.y, spin.x);
    float2 shear = _FlowStrength * 0.36 * sin(ray.time * float2(0.79, 0.53) + float2(0.5, 2.1));
    ray.origin = FluidFrame(entry, spin, shear) * cellsPerRadius + float3(15.33, 17.59, 13.18);
    float3 velocity = FluidFrame(dir, spin, shear) * cellsPerRadius;
    ray.radiusPerCell = rsqrt(dot(velocity, velocity));
    ray.dir = velocity * ray.radiusPerCell;
    ray.lengthInCells = chord / ray.radiusPerCell;
    ray.halfDir = FluidFrame(halfDir, spin, 0.0);
    ray.footprint = pixel * cellsPerRadius;
    ray.extinction = extinction;

    // 3D DDA visits only cells crossed by the chord, front to back. A diameter
    // spans at most 13 * 1.36 * sqrt(3) cell boundaries plus rounding.
    float3 cell = floor(ray.origin);
    float3 stepDir = step(0.0, ray.dir) * 2.0 - 1.0;
    float3 stride = rcp(max(abs(ray.dir), 1e-6));
    float3 next = (0.5 + stepDir * (0.5 - frac(ray.origin))) * stride;
    float4 acc = 0;
    [loop] for (int i = 0; i < 35; i++)
    {
        float4 grain = SampleCloud(ray, cell);
        acc += (1.0 - acc.a) * grain;
        float edge = Min3(next.x, next.y, next.z);
        if (edge >= ray.lengthInCells || acc.a >= 0.99) break;
        float3 axis = step(next, edge);
        cell += stepDir * axis;
        next += stride * axis;
    }
    return acc;
}
#endif
