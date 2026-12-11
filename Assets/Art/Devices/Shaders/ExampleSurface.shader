Shader "Marbles/Devices/ExampleSurface"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1,1,1,1)
        _Gain ("Gain", Float) = 1
        _Blend ("Blend", Range(0,1)) = 1
        _Offset ("Offset", Vector) = (0,0,0,0)
        _Mode ("Mode", Integer) = 1
        [HideInInspector] _Durability01("Durability", Range(0,1)) = 1
        [HideInInspector][NoScaleOffset] _DamageMask("Damage Mask", 2D) = "black" {}
        [HideInInspector] _DamageSettings("Damage Settings", Vector) = (1,0,1,0)
        [HideInInspector] _DamageColor("Damage Color", Color) = (1,1,1,1)
        [HideInInspector] _DamageBrightness("Damage Brightness", Float) = 1
        [HideInInspector] _DamageRoughness("Damage Roughness", Range(0,1)) = 1
        [HideInInspector] _WearWarningTint("Wear Warning Tint", Color) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" "DisableBatching"="True" }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _Gain, _Blend;
                float4 _Offset;
                int _Mode;
                #include "DeviceWearProperties.hlsl"
            CBUFFER_END
            #include "DeviceWear.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv + _Offset.xy) * _BaseColor * lerp(1, _Gain, _Blend);
                half unlitSmoothness = 0.0h;
                ApplyDeviceWear(input.uv, input.positionWS, input.normalWS, color.rgb, unlitSmoothness);
                return color;
            }
            ENDHLSL
        }
    }
}
