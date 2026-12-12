Shader "Marbles/Marble Shell"
{
    Properties
    {
        _ShellColor ("Shell color", Color) = (0.38, 0.065, 0.065, 0.66)
        _EdgeColor ("Crack color", Color) = (0.95, 0.36, 0.24, 1)
        _Heavy ("Thick shell", Float) = 0
        _CrackStage ("Crack stage", Range(0,3)) = 0
        _HitFlash ("Hit flash", Float) = 0
        _InclusionColor ("Inclusions (alpha sets visibility)", Color) = (0.54, 0.49, 0.14, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite Off
            Cull Back
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShellColor, _EdgeColor, _InclusionColor;
                half _Heavy, _CrackStage, _HitFlash;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 surface : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 view : TEXCOORD2;
            };

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                float3 world = TransformObjectToWorld(input.position.xyz);
                output.position = TransformWorldToHClip(world);
                output.surface = input.position.xyz * 2;
                output.normal = TransformObjectToWorldNormal(input.normal);
                output.view = GetWorldSpaceViewDir(world);
                return output;
            }

            half Crack(float distance, float width)
            {
                float filter = max(fwidth(distance), .012);
                return 1 - smoothstep(width, width + filter, abs(distance));
            }

            half Inclusion(float3 p)
            {
                float3 cells = p * 3.6;
                float3 id = floor(cells);
                float3 jitter = frac(sin(float3(dot(id, float3(17, 59, 113)),
                    dot(id, float3(71, 23, 79)), dot(id, float3(41, 103, 31)))) * 43758.5);
                float3 offset = frac(cells) - lerp(.26, .74, jitter);
                float distance = length(offset * float3(1, 1.23, .9));
                float radius = lerp(.16, .35, jitter.x);
                return 1 - smoothstep(radius, radius + max(.025, fwidth(distance)), distance);
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                float3 p = input.surface;
                float grain = sin(dot(p, float3(71, 61, 84))) * sin(dot(p, float3(101, -73, 39)));
                float jagged = sin(15 * p.y + 3 * p.z) * .055 + sin(29 * p.y - 8 * p.z) * .021;
                float seamA = p.x + .31 * p.z + jagged;
                float seamB = p.z - .30 * p.y + .09 * sin(13 * p.x + 2 * p.y);
                float seamC = p.y + .39 * p.x + .07 * sin(16 * p.z - 3 * p.x);
                half cracked = step(1, _CrackStage);
                half chipped = step(2, _CrackStage);
                half loose = step(3, _CrackStage);
                half edge = Crack(seamA, .024) * max(cracked, _Heavy * .44);
                half heavyEdges = max(Crack(seamB, .027) * chipped,
                    Crack(seamC, .023) * max(loose, chipped * .40));
                edge = max(edge, _Heavy * heavyEdges);
                half exposedCore = _Heavy * max(chipped * step(.28, -seamA) * step(.54, seamC),
                    loose * step(.05, seamA) * step(.12, seamB));

                half3 normal = normalize(input.normal);
                half3 view = normalize(input.view);
                half rim = pow(1 - saturate(dot(normal, view)), 2);
                half lit = .58 + .42 * saturate(dot(normal, normalize(float3(-.55, 1, -.35))));
                half plates = .77 + step(0, seamA) * .17 + step(0, seamB) * .12;
                half3 body = _ShellColor.rgb * lit * lerp(1, plates, _Heavy) * (1 + grain * .11);
                if (_InclusionColor.a > 0)
                    body = lerp(body, _InclusionColor.rgb * lit, Inclusion(p) * _InclusionColor.a);
                half highlight = edge * (.72 + _HitFlash * .28) + rim * lerp(.45, .18, _Heavy);
                half3 color = lerp(body, _EdgeColor.rgb, saturate(highlight));
                half alpha = saturate(_ShellColor.a + edge * .35 + rim * .20) * (1 - exposedCore);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
