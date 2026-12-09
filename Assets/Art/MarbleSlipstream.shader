Shader "Marbles/Slipstream"
{
    Properties
    {
        _Color ("Tint", Color) = (0.64, 0.97, 1, 1)
        [Toggle] _Band ("Draw the highlight band", Float) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Band;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                half3 viewNormal : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                output.position = TransformObjectToHClip(input.position.xyz);
                output.viewNormal = mul((float3x3)UNITY_MATRIX_V, TransformObjectToWorldNormal(input.normal));
                output.color = input.color;
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                if (_Band < 0.5) return _Color * input.color;

                // Anchor the curved band to the viewing angle so it stays legible while the core rolls.
                half3 normal = normalize(input.viewNormal);
                half arc = abs(normal.y + .42 * normal.x + .28 * normal.x * normal.x - .36);
                half edge = max(fwidth(arc), .02);
                half band = 1 - smoothstep(.10 - edge, .10 + edge, arc);
                band *= smoothstep(.16, .54, normal.z);
                half white = 1 - smoothstep(0, .10, arc);
                return half4(lerp(_Color.rgb, 1, white * .72), band * _Color.a);
            }
            ENDHLSL
        }
    }
}
