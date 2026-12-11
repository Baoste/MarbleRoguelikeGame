Shader "Marbles/Device Placement Area"
{
    Properties
    {
        [MainTexture][NoScaleOffset] _MainTex ("Placement Mask", 2D) = "black" {}
        _AllowedColor ("Allowed", Color) = (0.14, 0.88, 0.34, 0.3)
        _BlockedColor ("Blocked", Color) = (1, 0.13, 0.1, 0.34)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-20" }
        Pass
        {
            Name "PlacementArea"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _AllowedColor;
                half4 _BlockedColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 boardPosition : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.boardPosition = input.positionOS.xz;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half blocked = smoothstep(0.35, 0.65, SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).r);
                float phase = (input.boardPosition.x + input.boardPosition.y) * 4;
                float edge = max(fwidth(phase), 0.001);
                half stripe = 1 - smoothstep(0.10 - edge, 0.10 + edge, abs(frac(phase) - 0.5));
                half4 tint = lerp(_AllowedColor, _BlockedColor, blocked);
                tint.a = saturate(tint.a + 0.13 * stripe * blocked);
                return tint;
            }
            ENDHLSL
        }
    }
}
