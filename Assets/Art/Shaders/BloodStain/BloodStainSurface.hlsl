#ifndef MARBLES_BLOOD_STAIN_SURFACE_INCLUDED
#define MARBLES_BLOOD_STAIN_SURFACE_INCLUDED

TEXTURE2D(_StainMask);
SAMPLER(sampler_StainMask);
float4 _StainMask_TexelSize;
float4x4 _StainWorldToBoard;
float4 _StainBoard;
half4 _StainColor;
half _StainSmoothness;

float2 StainAt(float2 uv)
{
    return SAMPLE_TEXTURE2D_LOD(_StainMask, sampler_StainMask, uv, 0).rg;
}

void InitializeBoardSurface(float2 uv, float3 positionWS, float3 normalWS, half4 tangentWS, out SurfaceData surface)
{
    InitializeStandardLitSurfaceData(uv, surface);

    // The floor, rails and casing share one mesh and texture atlas. Only the upward
    // facing floor (2.5 mm below the collision plane in TestScene) can receive stains.
    float3 local = mul(_StainWorldToBoard, float4(positionWS, 1)).xyz;
    float2 maskUV = local.zx / _StainBoard.xy + .5;
    float width = lerp(_StainBoard.z, _StainBoard.w, maskUV.y);
    if (abs(local.y) > .01 || abs(local.x) * 2 > _StainBoard.y || abs(local.z) * 2 > width ||
        dot(normalWS, normalize(_StainWorldToBoard[1].xyz)) < .98) return;

    float2 film = StainAt(maskUV);
    if (film.r <= 0) return;

    // Cap the colour blend separately from density so even heavy crossings keep
    // the board readable underneath the marbles and score text.
    half coverage = _StainColor.a * (1 - pow(saturate(1 - film.r), 2.4));
    half wet = film.g * smoothstep(0, .3, film.r) * saturate(_StainColor.a * 1.5);
    half3 blood = _StainColor.rgb * lerp(1.32h, .37h, film.r);
    surface.albedo = lerp(surface.albedo, blood, coverage);
    surface.metallic *= 1 - coverage;
    surface.smoothness = lerp(surface.smoothness, _StainSmoothness, wet);

    // A shallow meniscus bends reflections along the edges. Project its slope
    // into the mesh's actual tangent frame, independent of the albedo UV islands.
    float2 du = float2(_StainMask_TexelSize.x, 0);
    float2 dv = float2(0, _StainMask_TexelSize.y);
    float2 slope = float2(StainAt(maskUV + du).r - StainAt(maskUV - du).r,
                          StainAt(maskUV + dv).r - StainAt(maskUV - dv).r);
    slope *= .005 / (_StainMask_TexelSize.xy * _StainBoard.xy);
    float3 gradient = slope.x * normalize(_StainWorldToBoard[2].xyz) + slope.y * normalize(_StainWorldToBoard[0].xyz);
    float3 bitangent = cross(normalWS, tangentWS.xyz) * tangentWS.w;
    half2 tilt = half2(dot(gradient, tangentWS.xyz), dot(gradient, bitangent));
    surface.normalTS = normalize(lerp(surface.normalTS, half3(-tilt, 1), wet * .85h));
}

// Insert the film before URP's normal transformation and lighting, as in DeviceWearLitSurface.
#define InitializeStandardLitSurfaceData(uv, surface) InitializeBoardSurface(uv, input.positionWS, input.normalWS, input.tangentWS, surface)

#endif
