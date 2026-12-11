using DG.Tweening;
using UnityEngine;

namespace MarblesECS.Presentation
{
    [AddComponentMenu("Marbles ECS/Impact Scale Feedback"), DisallowMultipleComponent]
    public sealed class ImpactScaleFeedback : MonoBehaviour
    {
        // A dense burst can retrigger once during the attack, then the curve gets time to recoil.
        private const float RecoveryProgress = .5f;

        [SerializeField, Tooltip("Leave empty to use the shared DeviceImpact/Default profile.")]
        private ImpactScaleProfile profile;

        private Tween tween;
        private Vector3 initialScale;
        private float multiplier = 1f;
        private bool waitingForRecoil;

        internal void CopySettingsFrom(ImpactScaleFeedback authoring)
        {
            if (authoring == null) return;
            profile = authoring.profile;
            enabled = authoring.enabled;
        }

        private void OnEnable() => initialScale = transform.localScale;
        private void OnDisable() => StopImpact();
        private void OnDestroy() => StopImpact();

        internal void PlayImpact()
        {
            if (!Application.isPlaying || !isActiveAndEnabled) return;
            var settings = profile != null ? profile : ImpactScaleProfile.Default;
            if (settings == null || !settings.FeedbackEnabled || settings.Curve == null || settings.Curve.length == 0)
            {
                StopImpact();
                return;
            }

            bool wasPlaying = tween != null;
            if (wasPlaying && waitingForRecoil) return;
            waitingForRecoil = wasPlaying;

            float maximum = settings.MaximumScale;
            float gain = Mathf.Abs(multiplier - 1f) * settings.RepeatGain;
            float expansion = Mathf.Min(maximum - 1f, settings.Expansion + gain);
            float compression = settings.Compression;
            var curve = settings.Curve;
            float handoffOffset = multiplier - Evaluate(curve, 0f, expansion, compression);
            InterruptTween();

            var active = DOVirtual.Float(0f, 1f, settings.Duration, time =>
            {
                // Fade the incoming offset across the attack so the new curve starts at the visible scale.
                float carry = 1f - Mathf.Clamp01(time / ImpactScaleProfile.AttackPeakTime);
                float scale = Evaluate(curve, time, expansion, compression) + handoffOffset * carry * carry;
                multiplier = Mathf.Clamp(scale, .01f, maximum);
                transform.localScale = initialScale * multiplier;
                if (time >= RecoveryProgress && multiplier <= 1f) waitingForRecoil = false;
            }).SetEase(Ease.Linear).SetUpdate(UpdateType.Normal, false).SetAutoKill(true).SetTarget(this);
            tween = active.OnKill(() =>
            {
                if (tween != active) return;
                tween = null;
                RestoreScale();
            }).Play();
        }

        private static float Evaluate(AnimationCurve curve, float time, float expansion, float compression)
        {
            float offset = curve.Evaluate(time) - 1f;
            return 1f + offset * (offset >= 0f
                ? expansion / ImpactScaleProfile.DefaultExpansion : compression / ImpactScaleProfile.DefaultCompression);
        }

        internal void StopImpact()
        {
            if (tween == null) return;
            InterruptTween();
            RestoreScale();
        }

        private void InterruptTween()
        {
            var interrupted = tween;
            tween = null;
            interrupted?.Kill(false);
        }

        private void RestoreScale()
        {
            multiplier = 1f;
            transform.localScale = initialScale;
        }
    }
}
