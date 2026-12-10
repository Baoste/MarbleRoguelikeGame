using System.Collections.Generic;
using MarblesECS;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>The manifold reads the launcher's committed original-shot count and the player's actual blood independently.</summary>
internal sealed class BloodBatchGauge : MonoBehaviour
{
    [Header("Supply manifold (metres)")]
    [SerializeField] private BloodBatchSegment chamberTemplate;
    [SerializeField, Min(.01f)] private float chamberRun = 4.38f;
    [SerializeField] private MeshRenderer levelLiquid;
    [SerializeField, Min(.01f)] private float levelTravel = .32f;
    [SerializeField] private Transform valve;
    [SerializeField] private MeshRenderer signalLamp;
    [Header("Instrument plate")]
    [SerializeField] private TMP_Text blood, current, next, progress;
    [SerializeField] private RawImage nextIcon;

    private const float SwitchSeconds = .65f;
    private static readonly Color Ivory = new Color(.98f, .92f, .77f);
    private static readonly Color Amber = new Color(1f, .73f, .27f);
    private static readonly Color Unlit = new Color(.22f, .105f, .045f);
    private static readonly int LensColor = Shader.PropertyToID("_BaseColor");
    private readonly List<BloodBatchSegment> segments = new List<BloodBatchSegment>();
    private IReadOnlyList<MarbleSupplyEntry> supply;
    private int[] ends;
    private int roundId, launched = -1, index = -1, level, lastWarning, lastImminent;
    private bool wasPlaying, wasFlashing, wasUpvalued;
    private float flashUntil, valveFrom, valveTo, valveAngle, lastSignal = -1;
    private float lastBlood = float.NaN, lastCapacity;
    private double lastValue = double.NaN;
    private Quaternion valveRest;
    private Color warningColor;
    private MaterialPropertyBlock lensProperties, levelProperties;
    private string groupStatus, dailyStatus;

    internal TMP_Text Progress => progress;

    internal static BloodBatchGauge Mount(Transform anchor)
    {
        var installed = anchor.GetComponentInChildren<BloodBatchGauge>(true);
        if (installed) return installed;
        var prefab = Resources.Load<BloodBatchGauge>("BloodPipeline/SupplyManifold");
        return prefab ? Instantiate(prefab, anchor, false) : null;
    }

    private void Awake()
    {
        valveRest = valve.localRotation;
        lensProperties = new MaterialPropertyBlock();
    }

    internal void Refresh(MarbleSnapshot snapshot, IReadOnlyList<MarbleSupplyEntry> entries,
        int warningAt, int imminentAt, bool valueIncreased = false)
    {
        if (entries == null || entries.Count == 0) { Hide(); return; }
        bool rebound = !ReferenceEquals(supply, entries);
        if (rebound) Bind(entries);
        int total = ends[ends.Length - 1];
        int fired = Mathf.Clamp(snapshot.OriginalMarblesLaunched, 0, total);
        bool reset = rebound || snapshot.RoundId != roundId || fired < launched;
        bool resumed = !gameObject.activeSelf;
        if (resumed) gameObject.SetActive(true);
        bool playing = snapshot.Phase == RoundPhase.Playing;
        warningAt = Mathf.Max(1, warningAt);
        imminentAt = Mathf.Clamp(imminentAt, 1, warningAt);
        bool rowChanged = reset || resumed;
        if (rowChanged || fired != launched || playing != wasPlaying || warningAt != lastWarning || imminentAt != lastImminent)
        {
            int row = reset ? 0 : index;
            while (row < entries.Count && fired >= ends[row]) row++;
            int remaining = row < entries.Count ? ends[row] - fired : 0;
            bool hasNext = row + 1 < entries.Count;
            bool changesType = hasNext && entries[row].TypeId != entries[row + 1].TypeId;
            level = !playing || !changesType || remaining > warningAt ? 0 : remaining <= imminentAt ? 2 : 1;
            rowChanged |= index != row;
            if (rowChanged || !playing)
            {
                bool switched = playing && !reset && !resumed && index != row && row < entries.Count &&
                    entries[index].TypeId != entries[row].TypeId;
                flashUntil = switched ? Time.unscaledTime + SwitchSeconds : 0;
                valveFrom = valveAngle;
                if (switched) valveTo += 90;
                else if (reset) valveTo = 0;
            }
            int first = reset || resumed ? 0 : index;
            int limit = reset || resumed ? entries.Count : Mathf.Min(row + 2, entries.Count);
            for (int i = first; i < limit; i++)
            {
                float spent = i < row ? 1 : i > row ? 0 : 1 - remaining / (float)entries[i].Count;
                segments[i].SetReading(spent, i == row + 1 ? level : 0, i == row);
            }
            UpdatePreview(row, remaining, hasNext);
            if (rowChanged) levelLiquid.sharedMaterial = MarbleGaugeAppearance.For(entries[Mathf.Min(row, entries.Count - 1)].TypeId).LiquidMaterial;
            if (reset || fired != launched)
            {
                dailyStatus = $"全天发射  {fired}/{total}";
                if (groupStatus == null) progress.text = dailyStatus;
            }
            index = row;
            launched = fired;
            roundId = snapshot.RoundId;
            wasPlaying = playing;
            lastWarning = warningAt;
            lastImminent = imminentAt;
        }

        if (rowChanged || snapshot.Blood != lastBlood || snapshot.BloodCapacity != lastCapacity)
        {
            blood.text = $"血量 {snapshot.Blood:0.#} / {snapshot.BloodCapacity:0.#}";
            float fraction = snapshot.BloodCapacity > 0 ? Mathf.Clamp01(snapshot.Blood / snapshot.BloodCapacity) : 0;
            BloodBatchSegment.SetColumn(levelLiquid, 0, levelTravel * fraction, 0, true, ref levelProperties);
            lastBlood = snapshot.Blood;
            lastCapacity = snapshot.BloodCapacity;
        }
        bool switching = Time.unscaledTime < flashUntil;
        if (rowChanged || snapshot.NextMarbleBaseValue != lastValue || wasFlashing != switching || wasUpvalued != valueIncreased)
        {
            string feedback = switching ? "换料 " : valueIncreased ? "升值 " : "";
            current.text = index < entries.Count
                ? $"{feedback}{index + 1:D2} {MarbleGaugeAppearance.For(entries[index].TypeId).Name} · 基值 {snapshot.NextMarbleBaseValue:G4}"
                : "供料结束";
            current.color = switching || valueIncreased ? Amber : Ivory;
            lastValue = snapshot.NextMarbleBaseValue;
            wasFlashing = switching;
            wasUpvalued = valueIncreased;
        }
        AnimateHardware(switching);
    }

    private void Bind(IReadOnlyList<MarbleSupplyEntry> entries)
    {
        supply = entries;
        ends = new int[entries.Count];
        int total = 0;
        for (int i = 0; i < entries.Count; i++) ends[i] = total += entries[i].Count;
        for (int i = 0; i < entries.Count; i++)
        {
            if (i == segments.Count)
            {
                var chamber = Instantiate(chamberTemplate, chamberTemplate.transform.parent, false);
                chamber.name = $"Chamber {i + 1:D2}";
                segments.Add(chamber);
            }
            float from = chamberRun * (ends[i] - entries[i].Count) / total;
            segments[i].Configure(from, chamberRun * entries[i].Count / total, MarbleGaugeAppearance.For(entries[i].TypeId).LiquidMaterial);
            segments[i].gameObject.SetActive(true);
        }
        for (int i = entries.Count; i < segments.Count; i++) segments[i].gameObject.SetActive(false);
    }

    private void UpdatePreview(int row, int remaining, bool hasNext)
    {
        var upcoming = hasNext ? MarbleGaugeAppearance.For(supply[row + 1].TypeId) : null;
        nextIcon.texture = upcoming?.Icon;
        nextIcon.enabled = nextIcon.texture;
        var offset = next.rectTransform.offsetMin;
        offset.x = nextIcon.enabled ? 19 : 0;
        next.rectTransform.offsetMin = offset;
        string signal = level == 2 ? "!!" : level == 1 ? "!" : "";
        next.text = hasNext ? $"下批{signal} {upcoming.Name} · 余 {remaining:D2} 颗"
            : remaining > 0 ? $"FINAL  最终批 · 余 {remaining:D2} 颗" : "EMPTY  原料耗尽";
        next.color = level > 0 ? Amber : Ivory;
        warningColor = upcoming?.WarningColor ?? Amber;
        lastSignal = -1;
    }

    private void AnimateHardware(bool switching)
    {
        if (!isActiveAndEnabled) return;
        float t = 1 - Mathf.Clamp01((flashUntil - Time.unscaledTime) / SwitchSeconds);
        float angle = Mathf.SmoothStep(valveFrom, valveTo, t);
        if (angle != valveAngle)
        {
            valveAngle = angle;
            valve.localRotation = valveRest * Quaternion.AngleAxis(angle, Vector3.forward);
        }
        float pulse = .5f - .5f * Mathf.Cos(Time.time * (level == 2 ? 8.2f : 4.7f));
        float signal = switching ? 1 : level == 0 ? 0 : level == 2 ? .60f + .40f * pulse : .26f + .48f * pulse;
        if (signal == lastSignal) return;
        lastSignal = signal;
        lensProperties.SetColor(LensColor, Color.Lerp(Unlit, warningColor * 1.8f, signal));
        signalLamp.SetPropertyBlock(lensProperties);
    }

    internal void SetProductionStatus(string status)
    {
        if (status == groupStatus) return;
        groupStatus = status;
        progress.text = status ?? dailyStatus;
    }

    internal void Hide()
    {
        if (gameObject.activeSelf) gameObject.SetActive(false);
    }
}
