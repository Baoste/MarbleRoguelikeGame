using DG.Tweening;
using MarblesECS;
using UnityEngine;

/// <summary>Drives only the moving instrument. The simulator owns both deadlines and all scoring.</summary>
[DisallowMultipleComponent]
internal sealed class BloodRushGaugeView : MonoBehaviour
{
    [SerializeField] private Transform flipPivot;
    [SerializeField] private MeshRenderer rushFill, statusLamp;
    [Header("Mechanical travel")]
    [SerializeField, Min(.1f)] private float startDuration = .72f, endDuration = .56f;
    [SerializeField, Range(0, 8)] private float anticipationAngle = 5, overshootAngle = 4;
    [Header("Liquid and reserve warning")]
    [SerializeField, Min(.01f)] private float drainTweenDuration = .16f, drainPulseDuration = .24f;
    [SerializeField, Range(0, 1)] private float lowRushThreshold = .2f, criticalRushThreshold = .1f;
    [SerializeField, Min(0)] private float lowRushPulseFrequency = 1;

    private static readonly int Fill = Shader.PropertyToID("_Fill01");
    private static readonly int Pulse = Shader.PropertyToID("_DrainPulse");
    private static readonly int FlowTime = Shader.PropertyToID("_FlowTime");
    private static readonly int Low = Shader.PropertyToID("_LowReserve");
    private static readonly int LensColor = Shader.PropertyToID("_BaseColor");
    private static readonly Color Ruby = new Color(.32f, .055f, .03f);
    private static readonly Color Amber = new Color(1.35f, .67f, .17f);

    private MaterialPropertyBlock liquid, lens;
    private Quaternion rest;
    private Sequence flip;
    private Tween drain, pulse;
    private bool initialized, active, paused;
    private float angle, target, displayed, highlight, clock;

    private void Awake()
    {
        rest = flipPivot.localRotation;
        liquid = new MaterialPropertyBlock();
        lens = new MaterialPropertyBlock();
    }

    internal void Refresh(MarbleSnapshot snapshot, bool reset, bool isPaused, bool settled)
    {
        if (!isActiveAndEnabled) return;
        var rush = snapshot.Rush;
        bool running = rush.IsEnabled && rush.CurrentState == RushState.Active;
        float fraction = rush.DurationSeconds > 0
            ? Mathf.Clamp01((float)(rush.RemainingDuration / rush.DurationSeconds)) : 0;
        paused = isPaused;
        clock = (float)snapshot.TimeSeconds;

        if (!initialized || reset)
        {
            StopMotion();
            initialized = true;
            active = running;
            displayed = target = running ? fraction : 0;
            SetAngle(running ? 180 : 0);
            ApplyReading();
            return;
        }

        if (active != running)
        {
            active = running;
            bool empty = !running && rush.IsEnabled && rush.CurrentState == RushState.Cooldown;
            drain?.Kill(false);
            pulse?.Kill(false);
            highlight = 0;
            if (running) displayed = target = fraction;
            else if (empty) DrainTo(0, endDuration * (.10f / .56f));
            // Reset/cancellation has no final debit. Leave the last reading on the retreating face.
            Flip(empty);
        }
        else if (running)
        {
            // The current rules drain by simulation time. A score can accent a real
            // decrease, but can never remove a unit or extend the countdown.
            if (settled && fraction < target)
            {
                DrainTo(fraction, drain == null ? drainTweenDuration : drainTweenDuration * .6f);
                Flash();
            }
            else
            {
                target = fraction;
                if (drain == null) displayed = target;
            }
        }
    }

    private void LateUpdate()
    {
        if (!initialized || (!active && flip == null && drain == null && pulse == null)) return;
        // SetPaused stops the simulation without changing Time.timeScale. Advance
        // only these local tweens, after the listener has supplied this frame's snapshot.
        if (!paused && Time.deltaTime > 0)
        {
            float dt = Time.deltaTime;
            flip?.ManualUpdate(dt, dt);
            drain?.ManualUpdate(dt, dt);
            pulse?.ManualUpdate(dt, dt);
        }
        ApplyReading();
    }

    private void Flip(bool empty)
    {
        bool reversing = flip != null;
        flip?.Kill(false);
        var travel = DOTween.Sequence().SetTarget(this).SetUpdate(UpdateType.Manual);
        flip = travel;
        travel.OnKill(() => { if (flip == travel) flip = null; });
        float end = active ? 180 : 0;
        if (reversing)
        {
            float duration = Mathf.Clamp(Mathf.Abs(end - angle) / 180 * .45f, .12f, .45f);
            travel.Append(Turn(end, duration, Ease.InOutSine));
        }
        else if (active)
        {
            float k = startDuration / .72f;
            travel.Append(Turn(-anticipationAngle, .08f * k, Ease.OutQuad))
                .Append(Turn(180, .46f * k, Ease.InOutSine))
                .Append(Turn(180 + overshootAngle, .06f * k, Ease.OutQuad))
                .Append(Turn(180, .12f * k, Ease.OutCubic));
        }
        else
        {
            float k = endDuration / .56f;
            if (empty) travel.AppendInterval(.10f * k);
            travel.Append(Turn(180 + anticipationAngle * .8f, .04f * k, Ease.OutQuad))
                .Append(Turn(0, .29f * k, Ease.InOutSine))
                .Append(Turn(-overshootAngle * .75f, .05f * k, Ease.OutQuad))
                .Append(Turn(0, .08f * k, Ease.OutCubic));
        }
        if (active) travel.OnComplete(() => { if (flip == travel && active && pulse == null) Flash(); });
        travel.Play();
    }

    private Tween Turn(float degrees, float seconds, Ease ease) =>
        DOTween.To(() => angle, SetAngle, degrees, seconds).SetEase(ease);

    private void SetAngle(float degrees)
    {
        angle = degrees;
        flipPivot.localRotation = rest * Quaternion.AngleAxis(degrees, Vector3.right);
    }

    private void DrainTo(float fraction, float seconds)
    {
        drain?.Kill(false);
        target = fraction;
        float from = displayed;
        // Subsequent simulation ticks retarget this same interpolation in flight.
        drain = DOVirtual.Float(0, 1, seconds, t => displayed = Mathf.Lerp(from, target, t))
            .SetEase(Ease.OutCubic).SetTarget(this).SetUpdate(UpdateType.Manual)
            .OnKill(() => drain = null).Play();
    }

    private void Flash()
    {
        pulse?.Kill(false);
        pulse = DOTween.Sequence().SetTarget(this).SetUpdate(UpdateType.Manual)
            .Append(DOTween.To(() => highlight, x => highlight = x, 1, drainPulseDuration * .28f).SetEase(Ease.OutQuad))
            .Append(DOTween.To(() => highlight, x => highlight = x, 0, drainPulseDuration * .72f).SetEase(Ease.OutCubic))
            .OnKill(() => pulse = null).Play();
    }

    private void ApplyReading()
    {
        bool low = active && target <= lowRushThreshold;
        liquid.SetFloat(Fill, displayed);
        liquid.SetFloat(Pulse, highlight);
        liquid.SetFloat(FlowTime, clock);
        liquid.SetFloat(Low, low ? 1 : 0);
        rushFill.SetPropertyBlock(liquid);
        float brightness = 1;
        if (low)
        {
            float depth = target <= criticalRushThreshold ? .75f : .45f;
            brightness -= depth * (.5f + .5f * Mathf.Cos(clock * lowRushPulseFrequency * 2 * Mathf.PI));
        }
        lens.SetColor(LensColor, Color.Lerp(Ruby, Amber * brightness, angle / 180));
        statusLamp.SetPropertyBlock(lens);
    }

    private void OnDisable() => StopMotion();
    private void OnDestroy() => StopMotion();

    private void StopMotion()
    {
        flip?.Kill(false);
        drain?.Kill(false);
        pulse?.Kill(false);
        highlight = 0;
        initialized = false;
    }
}
