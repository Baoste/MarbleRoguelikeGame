Shader "Marbles/Blood Pipeline/Sight Glass"
{
    Properties
    {
        _Tint ("Glass", Color) = (.65,.82,.78,1)
        _Highlight ("Glaze highlight", Color) = (.96,.94,.78,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint, _Highlight;
            CBUFFER_END
            struct Input { float3 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; };
            Varyings Vert(Input v)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(world);
                o.viewWS = GetWorldSpaceViewDir(world);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                half facing = saturate(dot(n, normalize(i.viewWS)));
                half rim = pow(1 - facing, 2.1);
                half reflection = smoothstep(.60,.73,facing) * (1 - smoothstep(.76,.86,facing)) * saturate(n.y * 1.4 + .32);
                return half4(lerp(_Tint.rgb, _Highlight.rgb, reflection), .025 + .37 * rim + .32 * reflection);
            }
            ENDHLSL
        }
    }
}
