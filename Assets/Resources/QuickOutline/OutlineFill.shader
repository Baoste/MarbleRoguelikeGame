// Adapted from QuickOutline by Chris Nolet, copyright © 2018 Chris Nolet.

Shader "Marbles/QuickOutline/Fill"
{
    Properties
    {
        _OutlineColor("Outline Color", Color) = (1, 1, 1, 1)
        _OutlineWidth("Outline Width (Pixels)", Range(0, 10)) = 10
        _OutlinePulse("Pulse (Min, Max, Hz)", Vector) = (1, 1, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+110" "RenderType" = "Transparent" }
        Pass
        {
            Name "OutlineFill"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Cull Off
            ZTest Always
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            Stencil
            {
                Ref 8
                ReadMask 8
                Comp NotEqual
            }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _OutlineColor;
                float _OutlineWidth;
                float4 _OutlinePulse;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half alpha : TEXCOORD0;
            };

            Varyings Vert(float3 positionOS : POSITION, float3 smoothNormal : TEXCOORD3)
            {
                Varyings output;
                float4 positionCS = TransformObjectToHClip(positionOS);
                float3 normalWS = TransformObjectToWorldNormal(smoothNormal);
                float3 normalVS = TransformWorldToViewDir(normalWS);
                float2 direction = normalVS.xy * float2(1, _ProjectionParams.x);
                positionCS.xy += direction * (2 * _OutlineWidth) * positionCS.w / GetScaledScreenParams().xy;
                output.positionCS = positionCS;
                float phase = _OutlinePulse.z > 0.0 ? 0.5 - 0.5 * cos(TWO_PI * _Time.y * _OutlinePulse.z) : 1.0;
                output.alpha = _OutlineColor.a * lerp(_OutlinePulse.x, _OutlinePulse.y, phase);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return half4(_OutlineColor.rgb, input.alpha);
            }
            ENDHLSL
        }
    }
}
