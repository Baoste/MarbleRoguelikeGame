Shader "Marbles/Blood Pipeline/Rush Liquid"
{
    Properties
    {
        _BloodColor ("Blood", Color) = (.49,.16,.13,1)
        _GoldColor ("Amber", Color) = (.87,.65,.26,1)
        _GoldHighlight ("Gold leaf", Color) = (1,.89,.64,1)
        _EmptyColor ("Drained bore", Color) = (.18,.078,.065,1)
        _FlowSpeed ("Flow speed (UV/s)", Range(0,.6)) = .16
        _FlowStrength ("Shear", Range(0,.5)) = .23
        _EdgeSoftness ("Meniscus softness", Range(.001,.025)) = .005
        _EmissionStrength ("Highlight intensity", Range(0,1)) = .38
        [PerRendererData] _Fill01 ("Remaining", Range(0,1)) = 1
        [PerRendererData] _DrainPulse ("Drain impulse", Range(0,1)) = 0
        [PerRendererData] _LowReserve ("Low reserve", Range(0,1)) = 0
        [PerRendererData] _FlowTime ("Simulation time", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Bore"
            Tags { "LightMode"="SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BloodColor, _GoldColor, _GoldHighlight, _EmptyColor;
                float _FlowSpeed, _FlowStrength, _EdgeSoftness, _EmissionStrength;
                float _Fill01, _DrainPulse, _LowReserve, _FlowTime;
            CBUFFER_END
            struct Input { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewWS : TEXCOORD2;
            };

            Varyings Vert(Input v)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(world);
                o.viewWS = GetWorldSpaceViewDir(world);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                return o;
            }

            // Advect two staggered layers in the tube's fixed UVs, independent of the fill mask.
            float Flakes(float2 p)
            {
                float3 h = frac(floor(p).xyx * float3(.1031,.1030,.0973));
                h += dot(h, h.yzx + 33.33);
                float3 seed = frac((h.xxy + h.yzz) * h.zyx);
                float2 d = frac(p) - .5 - (seed.xy - .5) * .45;
                float radius = .07 + .17 * seed.z;
                float width = clamp(.55 * max(fwidth(p.x), fwidth(p.y)), .055, .28);
                return (1 - smoothstep(radius - width, radius + width, length(d))) * seed.z;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float x = i.uv.x, y = i.uv.y * 2 - 1;
                float fill = saturate(_Fill01);
                float soft = max(_EdgeSoftness, .6 * fwidth(x));
                float edge = fill - x - .006 * y * y;
                float mask = smoothstep(-soft, soft, edge);
                if (fill <= .0001) mask = 0;
                if (fill >= .9999) mask = 1;
                float rim = 1 - smoothstep(0, 2 * soft + .003, abs(edge));
                float pull = _DrainPulse * saturate(1 - abs(edge) * 6);
                float time = _FlowTime * _FlowSpeed;
                float phase = 23 * (x - time) + .9 * y;
                float drift = sin(phase) + .47 * sin(1.77 * phase + 3.8 * y + time * 9);
                float stream = y + _FlowStrength * drift;
                float plume = .5 + .5 * sin(phase * .64 - stream * 3 + sin(phase * .85));
                float ribbon = 1 - smoothstep(.04, .36, abs(stream + .19 - .17 * sin(2.2 * phase)));
                float2 uv = float2(x - time * .72 - pull * .022, stream * .46);
                float dust = Flakes(uv * float2(83, 5)) + .55 * Flakes((uv + time * .23) * float2(134, 8));
                float gold = (.08 + .28 * plume + .57 * ribbon) * (1 - .65 * _LowReserve * (1 - plume));
                half3 body = lerp(_BloodColor.rgb, _GoldColor.rgb, saturate(gold * gold + pull * .17));
                body += lerp(_GoldColor.rgb, _GoldHighlight.rgb, dust) * dust * (.51 + plume + pull);
                body += _GoldHighlight.rgb * rim * (.38 + _DrainPulse * .62);

                half3 n = normalize(i.normalWS);
                half facing = saturate(dot(n, normalize(i.viewWS)));
                half gleam = pow(saturate(dot(n, normalize(normalize(i.viewWS) + float3(0,.8,0)))), 42);
                half3 wall = _EmptyColor.rgb * (.38 + .62 * facing) + .026 * gleam;
                body *= .34 + .74 * facing;
                body += _GoldColor.rgb * _EmissionStrength * (.41 * ribbon + dust + pull * .31);
                body += _GoldHighlight.rgb * gleam * .17;
                return half4(lerp(wall, body, mask), 1);
            }
            ENDHLSL
        }
    }
}
