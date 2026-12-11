using UnityEngine;

namespace MarblesECS.Presentation
{
    [CreateAssetMenu(menuName = "Marbles ECS/Impact Scale Profile")]
    public sealed class ImpactScaleProfile : ScriptableObject
    {
        internal const float AttackPeakTime = .12f;
        internal const float DefaultExpansion = .15f;
        internal const float DefaultCompression = .03f;
        private const float ScaleLimit = 1.25f;

        [SerializeField] private bool feedbackEnabled = true;
        [SerializeField, Min(.01f)] private float duration = .35f;
        [SerializeField, Range(0f, .25f)] private float expansion = DefaultExpansion;
        [SerializeField, Range(0f, .99f)] private float compression = DefaultCompression;
        [SerializeField, Range(1f, ScaleLimit)] private float maximumScale = ScaleLimit;
        [SerializeField, Range(0f, 1f)] private float repeatGain = .75f;
        [SerializeField, Tooltip("Scale multiplier over normalized time. Keep both endpoints at 1.")]
        private AnimationCurve curve = new AnimationCurve(
            new Keyframe(0f, 1f, 2.5f, 2.5f),
            new Keyframe(AttackPeakTime, 1.15f, 0f, 0f),
            new Keyframe(.32f, 1f, -.32f, -.32f),
            new Keyframe(.44f, .97f, 0f, 0f),
            new Keyframe(.62f, 1f, .07f, .07f),
            new Keyframe(.76f, 1.006f, 0f, 0f),
            new Keyframe(1f, 1f, 0f, 0f));

        private static ImpactScaleProfile defaultProfile;
        internal static ImpactScaleProfile Default => defaultProfile != null
            ? defaultProfile : (defaultProfile = Resources.Load<ImpactScaleProfile>("DeviceImpact/Default"));

        internal bool FeedbackEnabled => feedbackEnabled;
        internal float Duration => Mathf.Max(.01f, duration);
        internal float Expansion => Mathf.Clamp(expansion, 0f, .25f);
        internal float Compression => Mathf.Clamp(compression, 0f, .99f);
        internal float MaximumScale => Mathf.Clamp(maximumScale, 1f, ScaleLimit);
        internal float RepeatGain => Mathf.Clamp01(repeatGain);
        internal AnimationCurve Curve => curve;
    }
}
