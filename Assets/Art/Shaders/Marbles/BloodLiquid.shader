Shader "Marbles/Blood Pipeline/Liquid"
{
    Properties
    {
        _Tint ("Liquid body", Color) = (.68,.09,.14,1)
        _Ink ("Suspended material", Color) = (1,.48,.42,1)
        _Hatch ("Pattern (axial, spiral, chevron, cross)", Vector) = (.6,1,0,0)
        _FlowSpeed ("Flow speed", Range(0,3)) = .65
        _Suspension ("Suspended solids", Range(0,1)) = .25
        _Inclusions ("Colored inclusions", Range(0,1)) = 0
        _PatternTex ("Suspended particles (repeat)", 2D) = "white" {}
        [HDR] _WarningColor ("Changeover lamp", Color) = (1,.54,.09,1)
        [PerRendererData] _Length ("Liquid length in metres", Float) = 1
        [PerRendererData] _WarningLevel ("Next batch warning", Float) = 0
        [PerRendererData] _Current ("In service", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" "DisableBatching"="True" }
        Pass
        {
            Name "Fluid"
            Tags { "LightMode"="SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_PatternTex);
            SAMPLER(sampler_PatternTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint, _Ink, _Hatch, _WarningColor, _PatternTex_ST;
                float _FlowSpeed, _Suspension, _Inclusions, _Length, _WarningLevel, _Current;
            CBUFFER_END

            struct Input { float3 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewWS : TEXCOORD2;
            };
            Varyings Vert(Input v)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(world);
                o.positionOS = v.positionOS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(world);
                return o;
            }
            half Filament(float phase)
            {
                float d = abs(frac(phase + .5) - .5);
                return 1 - smoothstep(.055, .14 + min(.18, fwidth(phase)), d);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                // A capped unit cylinder ranges from -1 to +1 along its local Y axis.
                float axis = (i.positionOS.y * .5 + .5) * _Length;
                float2 radial = i.positionOS.xz * 2;
                float flow = _Time.y * _FlowSpeed;
                float stream = axis * 7.3 - flow * 1.8;
                float drift = .47 * sin(stream + radial.y * 2.8) + .16 * sin(stream * 1.7 - radial.x * 2.3);
                float spiral = lerp(radial.x, abs(radial.x) * 1.5, _Hatch.z) * _Hatch.y;
                float wave = axis * _Hatch.x * 3 - flow * .62;
                half pattern = max(Filament(wave + spiral + drift),
                    _Hatch.w * Filament(wave - spiral - drift));
                float2 uv = float2(axis * 2 - flow * .16, radial.x * .5 + drift) * _PatternTex_ST.xy + _PatternTex_ST.zw;
                // Globules travel through the carrier at a different rate than the surface streaks.
                float cells = sin(stream * 1.37 + radial.x * 2.5) * cos(radial.x * 4.2 - drift * 2.1);
                half clot = _Suspension * smoothstep(.06, .78, cells);
                half streak = (.10 + .31 * (1 - _Suspension)) * pattern;
                half3 body = lerp(_Tint.rgb, _Ink.rgb, streak + .045 * (drift + .65));
                body *= SAMPLE_TEXTURE2D(_PatternTex, sampler_PatternTex, uv).rgb * (1 - .61 * clot);
                body = lerp(body, _Ink.rgb, _Inclusions * smoothstep(.45, .9, cells));
                half3 n = normalize(i.normalWS), view = normalize(i.viewWS);
                half facing = saturate(dot(n, view));
                half shoulder = saturate(dot(n, normalize(view + float3(.1, .95, -.15))));
                half highlight = .13 * pow(shoulder, 13) + .50 * pow(shoulder, 75);
                body *= (.18 + .83 * facing) * (.71 + .29 * saturate(n.y + .5) + .11 * _Current);
                body += lerp(_Ink.rgb, half3(.97,.85,.72), .54) * highlight;
                float edge = min(axis, _Length - axis);
                half rim = 1 - smoothstep(.003, .021, edge);
                half pulse = .5 - .5 * cos(_Time.y * (_WarningLevel > 1.5 ? 8.2 : 4.7));
                body = lerp(body, _Ink.rgb, rim * (.27 + .28 * _Current));
                body = lerp(body, _WarningColor.rgb, rim * saturate(_WarningLevel) * (.38 + .55 * pulse));
                return half4(body, 1);
            }
            ENDHLSL
        }
    }
}
