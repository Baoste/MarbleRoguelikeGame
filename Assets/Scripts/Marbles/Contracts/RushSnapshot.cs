namespace MarblesECS
{
    public enum RushState : byte { Accumulating, Active, Cooldown }

    public readonly struct RushSnapshot
    {
        public bool IsEnabled { get; }
        public RushState CurrentState { get; }
        public long CurrentScore { get; }
        public long ScoreThreshold { get; }
        public double Progress => ScoreThreshold > 0 ? (double)CurrentScore / ScoreThreshold : 0;
        public double DurationSeconds { get; }
        public double RemainingDuration { get; }
        public double RemainingCooldown { get; }
        public bool IsDurabilityFrozen => IsEnabled && CurrentState == RushState.Active;

        internal RushSnapshot(bool enabled, RushState state, long score, RushTuning tuning,
            double remainingDuration, double remainingCooldown)
        {
            IsEnabled = enabled;
            CurrentState = state;
            CurrentScore = score;
            ScoreThreshold = tuning.ScoreThreshold;
            DurationSeconds = tuning.DurationSeconds;
            RemainingDuration = remainingDuration;
            RemainingCooldown = remainingCooldown;
        }
    }
}
