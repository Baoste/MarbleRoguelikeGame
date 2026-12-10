using System.Collections.Generic;
using MarblesECS;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Projects the committed original-shot count onto the ordered rows of one day's supply.</summary>
internal sealed class BloodBatchGauge
{
    private static readonly Color Ivory = new Color(.98f, .92f, .77f);
    private static readonly Color Amber = new Color(1f, .73f, .27f);
    private static readonly Color Unlit = new Color(.36f, .24f, .14f);
    private const float LabelBottom = .01f;
    private readonly RectTransform root, track;
    private readonly TMP_Text blood, current, next;
    private readonly Image lamp;
    private readonly RawImage icon;
    private readonly List<BloodBatchSegment> segments = new List<BloodBatchSegment>();
    private IReadOnlyList<MarbleSupplyEntry> supply;
    private int[] ends;
    private int roundId, launched = -1, index = -1, level, lastWarning, lastImminent;
    private bool wasPlaying, wasFlashing, wasUpvalued;
    private float flashUntil, lastBlood = float.NaN, lastCapacity;
    private double lastValue = double.NaN;

    internal BloodBatchGauge(Slider slider, TMP_Text title)
    {
        root = Area<Image>(slider.transform, "Blood Batch Gauge", 0, 0, 1, 1).rectTransform;
        root.GetComponent<Image>().color = new Color(.095f, .055f, .047f);
        var canvas = slider.GetComponentInParent<Canvas>();
        if (canvas) canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
        // The raised left rail overlaps the first part of the authored canvas in the machine camera.
        var trough = Area<Image>(root, "Supply", .09f, .53f, .988f, .94f);
        trough.color = new Color(.085f, .06f, .05f);
        track = trough.rectTransform;
        blood = Label("Blood", .09f, .305f);
        current = Label("Current", .305f, .58f);
        lamp = Area<Image>(root, "Signal Lamp", .585f, .135f, .60f, .345f);
        icon = Area<RawImage>(root, "Next Icon", .61f, .065f, .64f, .425f);
        next = Label("Next", .604f, .99f);

        TMP_Text Label(string name, float left, float right)
        {
            var text = Area<TextMeshProUGUI>(root, name, left, LabelBottom, right, .46f);
            text.rectTransform.offsetMin = new Vector2(4, 0);
            text.rectTransform.offsetMax = new Vector2(-4, 0);
            if (title) text.font = title.font;
            text.color = Ivory;
            text.enableAutoSizing = true;
            text.fontSizeMin = 16;
            text.fontSizeMax = 27;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.richText = false;
            text.alignment = TextAlignmentOptions.Center;
            return text;
        }
    }

    internal void Refresh(MarbleSnapshot snapshot, IReadOnlyList<MarbleSupplyEntry> entries,
        int warningAt, int imminentAt, bool valueIncreased = false)
    {
        if (entries == null || entries.Count == 0) { Hide(); return; }
        bool rebound = !ReferenceEquals(supply, entries);
        if (rebound) Bind(entries);
        int fired = Mathf.Clamp(snapshot.OriginalMarblesLaunched, 0, ends[ends.Length - 1]);
        bool reset = rebound || snapshot.RoundId != roundId || fired < launched;
        bool resumed = !root.gameObject.activeSelf;
        if (resumed) root.gameObject.SetActive(true);
        bool playing = snapshot.Phase == RoundPhase.Playing;
        warningAt = Mathf.Max(1, warningAt);
        imminentAt = Mathf.Clamp(imminentAt, 1, warningAt);
        bool read = reset || resumed || fired != launched || playing != wasPlaying ||
            warningAt != lastWarning || imminentAt != lastImminent;
        bool updateCurrent = reset || resumed;
        if (read)
        {
            // A boundary belongs to the next row, including adjacent rows with the same material.
            int row = reset ? 0 : index;
            while (row < ends.Length && fired >= ends[row]) row++;
            int remaining = row < ends.Length ? ends[row] - fired : 0;
            bool hasNext = row + 1 < ends.Length;
            bool changesType = hasNext && entries[row].TypeId != entries[row + 1].TypeId;
            level = !playing || !changesType || remaining > warningAt ? 0 : remaining <= imminentAt ? 2 : 1;
            if (reset || resumed || index != row)
            {
                bool switched = playing && !reset && !resumed && index >= 0 && row < entries.Count &&
                    entries[index].TypeId != entries[row].TypeId;
                flashUntil = switched ? Time.unscaledTime + .65f : 0;
            }
            ApplySegments(row, fired, reset);
            UpdatePreview(row, remaining, hasNext);
            updateCurrent |= index != row;
            index = row;
            launched = fired;
            roundId = snapshot.RoundId;
            wasPlaying = playing;
            lastWarning = warningAt;
            lastImminent = imminentAt;
        }

        RefreshReadouts(snapshot, updateCurrent, valueIncreased);
    }

    private void RefreshReadouts(MarbleSnapshot snapshot, bool updateCurrent, bool valueIncreased)
    {
        if (snapshot.Blood != lastBlood || snapshot.BloodCapacity != lastCapacity)
        {
            blood.text = $"BLOOD  {snapshot.Blood:0.#} / {snapshot.BloodCapacity:0.#}";
            lastBlood = snapshot.Blood;
            lastCapacity = snapshot.BloodCapacity;
        }
        bool flashing = Time.unscaledTime < flashUntil;
        if (updateCurrent || snapshot.NextMarbleBaseValue != lastValue || wasFlashing != flashing || wasUpvalued != valueIncreased)
        {
            string feedback = flashing ? "换料 · " : valueIncreased ? "升值 · " : "";
            current.text = index < supply.Count
                ? $"{feedback}{MarbleGaugeAppearance.For(supply[index].TypeId).Name} · 基值 {snapshot.NextMarbleBaseValue:G4}"
                : $"供料 {launched} / {ends[ends.Length - 1]}";
            current.color = flashing || valueIncreased ? Amber : Ivory;
            lastValue = snapshot.NextMarbleBaseValue;
            wasFlashing = flashing;
            wasUpvalued = valueIncreased;
        }
        float pulse = .5f - .5f * Mathf.Cos(Time.time * (level == 2 ? 8.2f : 4.7f));
        float signal = level == 0 ? 0 : level == 2 ? .55f + .45f * pulse : .22f + .56f * pulse;
        lamp.color = flashing ? Ivory : Color.Lerp(Unlit, Amber, signal);
    }

    private void Bind(IReadOnlyList<MarbleSupplyEntry> entries)
    {
        supply = entries;
        ends = new int[entries.Count];
        int total = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            total += entries[i].Count;
            ends[i] = total;
        }
        for (int i = 0; i < entries.Count; i++)
        {
            if (i == segments.Count)
                segments.Add(Area<BloodBatchSegment>(track, $"Batch {i + 1}", 0, 0, 1, 1));
            var segment = segments[i];
            segment.gameObject.SetActive(true);
            segment.rectTransform.anchorMin = new Vector2((ends[i] - entries[i].Count) / (float)total, 0);
            segment.rectTransform.anchorMax = new Vector2(ends[i] / (float)total, 1);
            segment.material = MarbleGaugeAppearance.For(entries[i].TypeId).SegmentMaterial;
        }
        for (int i = entries.Count; i < segments.Count; i++) segments[i].gameObject.SetActive(false);
    }

    private void ApplySegments(int row, int fired, bool reset)
    {
        int first = reset ? 0 : index;
        int limit = reset ? supply.Count : Mathf.Min(row + 2, supply.Count);
        for (int i = first; i < limit; i++)
        {
            float spent = i < row ? 1 : i > row ? 0 : 1 - (ends[i] - fired) / (float)supply[i].Count;
            segments[i].SetReading(spent, i == row + 1 ? level : 0, i == row);
        }
    }

    private void UpdatePreview(int row, int remaining, bool hasNext)
    {
        var upcoming = hasNext ? MarbleGaugeAppearance.For(supply[row + 1].TypeId) : null;
        icon.texture = upcoming?.Icon;
        icon.enabled = icon.texture;
        next.rectTransform.anchorMin = new Vector2(icon.enabled ? .65f : .604f, LabelBottom);
        next.text = hasNext ? $"NEXT  {upcoming.Name} · 余 {remaining:D2} 颗"
            : remaining > 0 ? $"FINAL  最终批次 · 余 {remaining:D2} 颗" : "EMPTY  原料耗尽";
    }

    internal void Hide()
    {
        if (root && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    internal void Dispose()
    {
        Hide();
        if (root) Object.Destroy(root.gameObject);
    }

    private static T Area<T>(Transform parent, string name, float left, float bottom, float right, float top)
        where T : Graphic
    {
        var graphic = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(T)).GetComponent<T>();
        var rect = graphic.rectTransform;
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(left, bottom);
        rect.anchorMax = new Vector2(right, top);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        graphic.raycastTarget = false;
        return graphic;
    }
}
