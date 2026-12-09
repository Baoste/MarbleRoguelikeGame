using UnityEngine;

namespace MarblesECS.Presentation
{
    [AddComponentMenu("Marbles ECS/Device Wear Override"), DisallowMultipleComponent]
    public sealed class DeviceWearOverride : MonoBehaviour
    {
        private enum ProjectionOverride { UseProfile, Triplanar, UV }

        [SerializeField] private Texture2D damageMask;
        [SerializeField] private ProjectionOverride projection;
        [SerializeField, Min(0f), Tooltip("Zero uses the profile tiling for the selected projection.")]
        private float tiling;

        internal Texture2D Mask => damageMask;
        internal DeviceWearProjection Projection(DeviceWearProfile profile) => projection switch
        {
            ProjectionOverride.Triplanar => DeviceWearProjection.Triplanar,
            ProjectionOverride.UV => DeviceWearProjection.UV,
            _ => profile.Projection
        };
        internal float Tiling(DeviceWearProfile profile, DeviceWearProjection mode) =>
            tiling > 0f ? tiling : profile.Tiling(mode);
    }
}
