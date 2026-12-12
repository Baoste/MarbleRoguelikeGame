Shader "MarblesECS/Rush Blood Bead"
{
    Properties
    {
        [Header(Blood Volume)]
        [MainColor] _BloodColor("Deep blood", Color) = (0.435, 0.019, 0.078, 1)
        _BloodAbsorption("Absorption", Range(0.1, 3)) = 1.64
        _BloodDensity("Blood density", Range(0.25, 2)) = 1
        _SubsurfaceColor("Scattered light", Color) = (1, 0.095, 0.037, 1)
        _SubsurfaceStrength("Scattering", Range(0, 2)) = 0.88

        [Header(Wet Surface)]
        _SurfaceSmoothness("Smoothness", Range(0.4, 0.98)) = 0.76
        _ReflectionStrength("Reflection", Range(0, 2)) = 1.4
        _FresnelStrength("Grazing reflection", Range(0, 2)) = 0.72

        [Header(Suspended Gold)]
        [HDR] _GoldColor("Gold", Color) = (1, 0.82, 0.32, 1)
        _GlitterDensity("Density", Range(0, 1)) = 0.79
        _GlitterSize("Grain size", Range(0.4, 1.6)) = 1
        _GlitterSizeVariation("Size variation", Range(0, 1)) = 0.92
        _GlitterHighlightStrength("Specular intensity", Range(0, 5)) = 2.45
        _GlitterRoughness("Flake roughness", Range(0.08, 0.8)) = 0.28
        _InternalSoftness("Softness at depth", Range(0, 2)) = 0.85

        [Header(Viscous Flow)]
        _FlowSpeed("Speed", Range(0, 2)) = 0.38
        _FlowStrength("Distortion", Range(0, 1)) = 0.72
        _ClusterStrength("Clustering", Range(0, 1)) = 0.96
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Back
        ZWrite On

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BloodColor, _SubsurfaceColor, _GoldColor;
            float _BloodAbsorption, _BloodDensity, _SubsurfaceStrength;
            float _SurfaceSmoothness, _ReflectionStrength, _FresnelStrength;
            float _GlitterDensity, _GlitterSize, _GlitterSizeVariation;
            float _GlitterHighlightStrength, _GlitterRoughness, _InternalSoftness;
            float _FlowSpeed, _FlowStrength, _ClusterStrength;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex BloodVertex
            #pragma fragment BloodFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RushBloodGlitter.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 sphere : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half fog : TEXCOORD2;
                #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                    half3 vertexLight : TEXCOORD3;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings BloodVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS);
                output.positionCS = pos.positionCS;
                output.positionWS = pos.positionWS;
                output.sphere = input.positionOS * 2.0; // Marble.prefab is centred at zero, radius 0.5.
                output.fog = ComputeFogFactor(pos.positionCS.z);
                #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                    output.vertexLight = VertexLighting(pos.positionWS, TransformObjectToWorldNormal(input.positionOS));
                #endif
                return output;
            }

            float InterfaceFresnel(float cosine)
            {
                float edge = 1.0 - saturate(cosine);
                return saturate(0.032 + _FresnelStrength * Pow4(edge) * edge);
            }

            struct BloodLighting
            {
                float3 diffuse;
                float3 back;
                float3 reflection;
                float3 incident;
                float3 direction;
            };

            // Evaluate the URP lights once. The machine is lit mainly by local spotlights.
            void AddBloodLight(inout BloodLighting sum, Light light, float3 n, float3 v, float roughnessSq)
            {
                float3 radiance = light.color * (light.distanceAttenuation * light.shadowAttenuation);
                float nl = dot(n, light.direction);
                float wrap = saturate((nl + 0.37) / 1.37);
                sum.diffuse += radiance * wrap;
                sum.back += radiance * saturate(0.35 - nl) * clamp(0.38 - 0.74 * dot(v, light.direction), 0.045, 1.0);
                float3 illumination = radiance * (0.14 + 0.86 * wrap);
                sum.incident += illumination;
                sum.direction += light.direction * Luminance(illumination);

                float3 h = SafeNormalize(light.direction + v);
                float nh = saturate(dot(n, h));
                float d = nh * nh * (roughnessSq - 1.0) + 1.0;
                float fresnel = InterfaceFresnel(dot(v, h));
                float highlight = fresnel * roughnessSq / (3.0 * d * d);
                sum.reflection += radiance * saturate(nl) * (highlight + 0.009 * Pow4(Pow4(nh)));
            }

            // Two broad, overlapping currents change the optical density only.
            // Keep the outer normal and the reflection perfectly smooth.
            float BloodConcentration(float3 p)
            {
                float t = _Time.y * _FlowSpeed;
                float3 drift = sin(p.yzx * 3.1 + t * float3(0.19, -0.27, 0.16));
                float3 currents = sin(p * 4.2 + drift * 1.8);
                return _BloodDensity * (1.0 + _FlowStrength * dot(currents, float3(0.20, -0.19, 0.15)));
            }

            half4 BloodFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Project the mesh fragment onto its camera ray, then recover both sphere
                // intersections. This works for perspective and orthographic previews.
                float3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float3 ray = -TransformWorldToObjectDir(v);
                float3 p = input.sphere;
                float3 closest = p - dot(p, ray) * ray;
                float halfChord = sqrt(saturate(1.0 - dot(closest, closest)));
                float3 entry = closest - ray * halfChord;
                float3 n = TransformObjectToWorldNormal(p);
                float nv = saturate(dot(n, v));
                float pixel = max(length(cross(ddx(p), ray)), length(cross(ddy(p), ray)));
                float roughness = 1.0 - _SurfaceSmoothness;
                float roughnessSq = max(0.00065, Pow4(roughness) + 0.05 * pixel * pixel);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                half4 shadowMask = unity_ProbesOcclusion;
                BloodLighting light = (BloodLighting)0;
                AddBloodLight(light, GetMainLight(inputData, shadowMask, ao), n, v, roughnessSq);
                #if defined(_ADDITIONAL_LIGHTS)
                    #if USE_FORWARD_PLUS
                        for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                        {
                            FORWARD_PLUS_SUBTRACTIVE_LIGHT_CHECK
                            AddBloodLight(light, GetAdditionalLight(lightIndex, inputData, shadowMask, ao), n, v, roughnessSq);
                        }
                    #endif
                    uint lightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lightCount)
                        AddBloodLight(light, GetAdditionalLight(lightIndex, inputData, shadowMask, ao), n, v, roughnessSq);
                    LIGHT_LOOP_END
                #endif
                float3 ambient = SampleSH(n) * ao.indirectAmbientOcclusion;
                #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                    ambient += input.vertexLight;
                #endif
                light.diffuse += ambient;
                light.incident += ambient;
                light.back += ambient * 0.5;

                // The longer central path absorbs green and blue first. Wrapped light
                // scatters under the wet surface, and backlight passes through the thin rim.
                float3 inside = refract(ray, entry, 0.94);
                float distanceToExit = -2.0 * dot(entry, inside);
                float density = BloodConcentration(entry + inside * (0.35 * distanceToExit));
                float extinction = _BloodAbsorption * density;
                float3 transmittance = exp(-2.0 * halfChord * extinction * float3(1.0, 2.8, 2.15));
                float3 blood = _BloodColor.rgb * light.diffuse * (0.24 + 0.76 * transmittance);
                float3 scatter = light.diffuse * (0.022 + 0.86 * transmittance) + light.back * transmittance;
                // Account for light returned by the far side of the drop. Only the
                // least absorbed wavelengths survive the additional path in blood.
                float3 exitPoint = entry + inside * distanceToExit;
                float3 lightOS = SafeNormalize(TransformWorldToObjectDir(light.direction, false));
                float alignment = saturate(dot(reflect(inside, exitPoint), lightOS));
                scatter += light.incident * Pow4(alignment) * exp(-extinction * distanceToExit * float3(0.76, 1.9, 1.4));
                blood += _SubsurfaceColor.rgb * _SubsurfaceStrength * scatter * (1.0 - exp(-2.1 * density));

                if (_GlitterDensity > 0.0)
                {
                    float3 halfOS = SafeNormalize(lightOS - inside);
                    float4 sand = TraceGlitter(entry, inside, distanceToExit, pixel, extinction, halfOS);
                    blood = blood * (1.0 - sand.a) + light.incident * sand.rgb;
                }

                float fresnel = InterfaceFresnel(nv);
                float3 environment = GlossyEnvironmentReflection(reflect(-v, n), input.positionWS,
                    roughness, ao.indirectAmbientOcclusion, inputData.normalizedScreenSpaceUV);
                float3 film = light.reflection + (environment + 0.085 * light.diffuse) * fresnel;
                float3 color = blood * (1.0 - fresnel) + _ReflectionStrength * film;
                return half4(MixFog(color, input.fog), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"
            ENDHLSL
        }
    }
}
