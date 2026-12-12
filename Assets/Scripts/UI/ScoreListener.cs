using MarblesECS;
using MarblesECS.PhysX;
using TMPro;
using UnityEngine;

public class ScoreListener : MonoBehaviour
{
    public MarbleGameController Controller;
    public TMP_Text RoundScoreText;
    public TMP_Text TotalScoreText;
    public TMP_Text TargetScoreText;
    public UnityEngine.UI.Slider BloodSlider;
    [Header("换料预警（当前批剩余原珠数）")]
    [SerializeField, Min(1)] private int batchWarningAt = 5;
    [SerializeField, Min(1)] private int batchImminentAt = 2;
    [Header("右上角状态进度条")]
    public CanvasGroup StatusHud;
    public TMP_Text RushText;
    public UnityEngine.UI.Slider RushSlider;
    public TMP_Text ScoreStackText;
    public UnityEngine.UI.Slider ScoreStackSlider;
    private BloodValueBar bloodValueBar;
    internal BloodBatchGauge BloodPipeline { get; set; }
    private bool settled;

    private void OnEnable()
    {
        if (Controller != null) Controller.Scored += OnScored;

        RefreshScoreText();
        RefreshStatusBars();
    }

    private void OnDisable()
    {
        if (StatusHud != null) StatusHud.alpha = 0;
        if (Controller != null) Controller.Scored -= OnScored;
        settled = false;
        bloodValueBar?.Hide();
    }

    private void OnDestroy() => bloodValueBar?.Dispose();

    private void OnScored(MarbleScoreEvent result)
    {
        // Coalesce committed scores before the next snapshot. A wheel deposit is still pending.
        settled |= !result.IsPending && result.Score > 0;
        RefreshScoreText();
    }

    private void Update()
    {
        RefreshScoreText();
        RefreshStatusBars();
    }

    private void RefreshScoreText()
    {
        if (Controller == null || !Controller.IsReady)
            return;

        SessionSnapshot session = Controller.Session;
        if (RoundScoreText != null)
            RoundScoreText.text = session.RoundScore.ToString();
        if (TotalScoreText != null)
            TotalScoreText.text = session.TotalScore.ToString();
        if (TargetScoreText != null)
            TargetScoreText.text = session.TargetScore.ToString();
    }

    private void RefreshBloodSlider(MarbleSnapshot snapshot, DayDefinition day)
    {
        if (bloodValueBar != null && (bloodValueBar.Slider != BloodSlider || bloodValueBar.Pipeline != BloodPipeline))
        {
            bloodValueBar.Dispose();
            bloodValueBar = null;
        }
        if (!BloodSlider && !BloodPipeline) return;
        if (BloodSlider)
        {
            BloodSlider.maxValue = snapshot.BloodCapacity;
            BloodSlider.value = snapshot.Blood;
        }
        if (day != null && day.MarbleSupply.Count > 0)
        {
            if (bloodValueBar == null) bloodValueBar = new BloodValueBar(BloodSlider, BloodPipeline);
            bloodValueBar.RefreshSupply(snapshot, day, batchWarningAt, batchImminentAt, Controller.Paused, settled);
            return;
        }
        var progression = day?.BloodProgression;
        if (!snapshot.NextSuppliedBaseValue.HasValue && (progression == null || snapshot.BloodValueStage < 0))
        {
            bloodValueBar?.Hide();
            return;
        }
        if (bloodValueBar == null) bloodValueBar = new BloodValueBar(BloodSlider, BloodPipeline);
        bloodValueBar.Refresh(snapshot, progression);
    }

    private void RefreshStatusBars()
    {
        bool ready = Controller != null && Controller.IsReady;
        var snapshot = ready ? Controller.Snapshot : default;
        if (ready) RefreshBloodSlider(snapshot, Controller.CurrentDayDefinition);
        else bloodValueBar?.Hide();
        settled = false;
        bool playing = ready && (snapshot.Phase == RoundPhase.Playing || snapshot.Phase == RoundPhase.Draining);
        bool rushVisible = playing && snapshot.Rush.IsEnabled;
        bool rushActive = rushVisible && snapshot.Rush.RemainingDuration > 0;
        bool rushCooling = rushVisible && snapshot.Rush.RemainingCooldown > 0;
        bool stackActive = playing && snapshot.ScoreStackSecondsRemaining > 0;

        if (StatusHud != null)
        {
            StatusHud.alpha = playing ? 1 : 0;
            StatusHud.interactable = StatusHud.blocksRaycasts = false;
        }

        if (RushText != null)
        {
            RushText.enabled = rushVisible;
            RushText.text = rushActive ? $"RUSH  {snapshot.Rush.RemainingDuration:0.0}s · 耐久冻结"
                : rushCooling ? $"RUSH 冷却  {snapshot.Rush.RemainingCooldown:0.0}s"
                : $"RUSH  {(playing ? snapshot.Rush.CurrentScore : 0):0.#} / {snapshot.Rush.ScoreThreshold:0}";
        }

        SetProgress(RushSlider, rushVisible, rushActive
            ? Fraction(snapshot.Rush.RemainingDuration, snapshot.Rush.DurationSeconds)
            : rushCooling ? 0 : Fraction(snapshot.Rush.CurrentScore, snapshot.Rush.ScoreThreshold));
        if (ScoreStackText != null)
        {
            ScoreStackText.enabled = playing;
            ScoreStackText.text = stackActive ? $"得分叠加 +{snapshot.ScoreStackBonus:0.00}  ·  {snapshot.ScoreStackSecondsRemaining:0.00}s"
                : "得分叠加 +0.00  ·  等待进球";
        }
        SetProgress(ScoreStackSlider, playing, stackActive
            ? Fraction(snapshot.ScoreStackSecondsRemaining, snapshot.ScoreStackWindowSeconds) : 0);
    }

    private static float Fraction(double value, double total) => total > 0 ? Mathf.Clamp01((float)(value / total)) : 0;

    private static void SetProgress(UnityEngine.UI.Slider slider, bool visible, float progress)
    {
        if (slider == null) return;
        if (slider.gameObject.activeSelf != visible) slider.gameObject.SetActive(visible);
        slider.minValue = 0;
        slider.maxValue = 1;
        slider.wholeNumbers = false;
        slider.interactable = false;
        slider.SetValueWithoutNotify(visible ? progress : 0);
        if (slider.navigation.mode != UnityEngine.UI.Navigation.Mode.None)
        {
            var navigation = slider.navigation;
            navigation.mode = UnityEngine.UI.Navigation.Mode.None;
            slider.navigation = navigation;
        }
    }
}
