Shader "Hidden/Marbles/Blood Stain Brush"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            // Independently accumulate R and G as src + (1 - src) * dst.
            ColorMask RG
            Blend One OneMinusSrcColor

            HLSLPROGRAM
            #pragma target 4.5
            #pragma editor_sync_compilation
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Segment { float2 from, to; float radius, seed; };
            StructuredBuffer<Segment> _Segments;
            float4 _StainBoard; // maximum width, length, downhill width, uphill width
            float4 _Brush;      // width variation, edge noise, log2 transmittance, wetness

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 plane : TEXCOORD0;
                float2 alongAcross : TEXCOORD1;
                nointerpolation float3 stroke : TEXCOORD2;
            };

            Varyings Vert(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
            {
                Segment s = _Segments[instance];
                float2 delta = s.to - s.from;
                float len = length(delta);
                float2 axis = delta / max(len, 1e-6);
                float margin = s.radius * (1 + _Brush.x + _Brush.y);
                // Two triangles tightly enclosing the capsule, even at diagonal angles.
                float x = (vertex == 1 || vertex == 2 || vertex == 4) ? len + margin : -margin;
                float y = (vertex == 2 || vertex == 4 || vertex == 5) ? margin : -margin;
                Varyings o;
                o.plane = s.from + axis * x + float2(-axis.y, axis.x) * y;
                o.alongAcross = float2(x, y);
                o.stroke = float3(len, s.radius, s.seed);
                o.positionCS = float4(o.plane * 2 / _StainBoard.xy, 0, 1);
                #if UNITY_UV_STARTS_AT_TOP
                    o.positionCS.y = -o.positionCS.y;
                #endif
                return o;
            }

            float Hash(float2 p)
            {
                float3 q = frac(p.xyx * float3(.1031, .1030, .0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), t = frac(p);
                t = t * t * (3 - 2 * t);
                return lerp(lerp(Hash(i), Hash(i + float2(1,0)), t.x),
                            lerp(Hash(i + float2(0,1)), Hash(i + 1), t.x), t.y) * 2 - 1;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float halfWidth = .5 * lerp(_StainBoard.z, _StainBoard.w, i.plane.y / _StainBoard.y + .5);
                clip(halfWidth - abs(i.plane.x));

                // Noise is fixed in surface space across every joint in this marble's path.
                float2 p = i.plane / i.stroke.y + i.stroke.z;
                float swell = clamp(1.45 * Noise(p * .33), -1, 1);
                float edge = .7 * Noise(p * 2.7) + .3 * Noise(p * 5.8);
                float radius = i.stroke.y * (1 + swell * _Brush.x + edge * _Brush.y);
                float crossDist = abs(i.alongAcross.y);
                float reach = sqrt(max(0, radius * radius - crossDist * crossDist));

                // Integrate the length inside the disk at this texel. Adjacent substeps
                // partition the same integral, including at the rounded ends of a stroke.
                float start = max(0, i.alongAcross.x - reach);
                float end = min(i.stroke.x, i.alongAcross.x + reach);
                float path = max(0, end - start) / (.5 * i.stroke.y);
                float edgeFade = 1 - smoothstep(.55, 1, crossDist / radius);
                float load = path * edgeFade * (1 + .18 * swell + .12 * edge);
                float density = 1 - exp2(_Brush.z * load);
                float wet = 1 - exp2(-1.6 * load * _Brush.w);
                return float4(density, wet, 0, 0);
            }
            ENDHLSL
        }
    }
}
