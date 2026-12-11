#ifndef MARBLES_DEVICE_WEAR_INCLUDED
#define MARBLES_DEVICE_WEAR_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

TEXTURE2D(_DamageMask);
SAMPLER(sampler_DamageMask);

half DeviceWearCoverage(float2 uv, float3 positionWS, float3 normalWS)
{
    half mask;
    UNITY_BRANCH
    if (_DamageSettings.w > 0.5)
    {
        mask = SAMPLE_TEXTURE2D(_DamageMask, sampler_DamageMask, uv * _DamageSettings.z).r;
    }
    else
    {
        float3 local = TransformWorldToObject(positionWS) * _DamageSettings.z;
        float3 weights = abs(TransformWorldToObjectNormal(normalWS));
        weights *= weights;
        weights *= weights;
        weights /= max(dot(weights, float3(1.0, 1.0, 1.0)), 1e-6);
        mask = dot(weights, half3(
            SAMPLE_TEXTURE2D(_DamageMask, sampler_DamageMask, local.zy).r,
            SAMPLE_TEXTURE2D(_DamageMask, sampler_DamageMask, local.xz).r,
            SAMPLE_TEXTURE2D(_DamageMask, sampler_DamageMask, local.xy).r));
    }

    float cutoff = _DamageSettings.x;
    // Bound the transition so minified, high-contrast scratches still reach their intended strength.
    float feather = clamp(fwidth(mask) * 0.5, 0.015, 0.075);
    return smoothstep(cutoff - feather, cutoff + feather, mask) * _DamageSettings.y;
}

void ApplyDeviceWear(float2 uv, float3 positionWS, float3 normalWS, inout half3 albedo, inout half smoothness)
{
    UNITY_BRANCH
    if (_Durability01 >= 1.0) return;

    UNITY_BRANCH
    if (_DamageSettings.y > 0.0)
    {
        half wear = DeviceWearCoverage(uv, positionWS, normalWS);
        albedo = lerp(albedo, albedo * (_DamageColor.rgb * _DamageBrightness), wear);
        smoothness = lerp(smoothness, 1.0h - _DamageRoughness, wear);
    }

    if (_WearWarningTint.a > 0.0h)
    {
        // Keep texture contrast while making the warning visible on dark materials.
        half brightness = lerp(0.35h, 1.0h, Luminance(albedo));
        albedo = lerp(albedo, _WearWarningTint.rgb * brightness, _WearWarningTint.a);
    }
}

#endif
