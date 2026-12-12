using UnityEngine;

namespace MarblesECS.PhysX
{
    /// <summary>A solid pin's view. Callbacks report facts; ECS applies the effect once per marble.</summary>
    [DisallowMultipleComponent]
    public sealed class MarblePin : MonoBehaviour
    {
        [Min(1)] public int TargetId = TargetIdAllocator.FirstPinId;
        [Range(0f, 1000f)] public float ScoreMultiplier = 2f;

        public bool IsValid => TargetId > 0 && MarbleRules.IsFinite(ScoreMultiplier) &&
            ScoreMultiplier >= 0 && ScoreMultiplier <= 1000;

        internal MarbleContact CreateContact(MarbleKey key, Vector3 position) => new MarbleContact
        {
            Key = key, TargetId = TargetId, Position = position,
            Kind = MarbleContactKind.Multiplier,
            Multiplier = ScoreMultiplier, IsPin = true
        };

        private void Reset()
        {
            TargetId = TargetIdAllocator.ForPin(this, 0);
        }

        private void OnValidate()
        {
            TargetId = TargetIdAllocator.ForPin(this, TargetId);
        }
    }
}
