#ifndef MARBLES_DEVICE_WEAR_LIT_SURFACE_INCLUDED
#define MARBLES_DEVICE_WEAR_LIT_SURFACE_INCLUDED

#include "DeviceWear.hlsl"

inline void InitializeDeviceLitSurfaceData(float2 uv, float3 positionWS, half3 normalWS, out SurfaceData surface)
{
    InitializeStandardLitSurfaceData(uv, surface);
    ApplyDeviceWear(uv, positionWS, normalWS, surface.albedo, surface.smoothness);
}

// Insert wear before URP applies lighting, fog and decals. Both stock Lit color passes use this call.
#define InitializeStandardLitSurfaceData(uv, surface) InitializeDeviceLitSurfaceData(uv, input.positionWS, input.normalWS, surface)

#endif
