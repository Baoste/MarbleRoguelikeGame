using System;

namespace MarblesECS
{
    [Serializable]
    public sealed class RushTuning
    {
        public double ScoreWindowSeconds = 5;
        public long ScoreThreshold = 100;
        public double DurationSeconds = 3;
        public double CooldownSeconds = 3;
        public int SpawnRate = 15;
        public string MarbleTypeId = "rush";

        public RushTuning Copy() => (RushTuning)MemberwiseClone();

        public void Validate()
        {
            if (!MarbleRules.IsFinite(ScoreWindowSeconds) || ScoreWindowSeconds <= 0 ||
                !MarbleRules.IsFinite(DurationSeconds) || DurationSeconds <= 0 ||
                !MarbleRules.IsFinite(CooldownSeconds) || CooldownSeconds < 0 ||
                ScoreThreshold <= 0 || ScoreThreshold > BalanceGuard.MaxInteger ||
                SpawnRate <= 0 || DurationSeconds * SpawnRate > int.MaxValue)
                throw new ArgumentException("Invalid Rush time, score threshold or spawn rate.");
            if (string.IsNullOrEmpty(MarbleTypeId) || MarbleTypeId.Length > 60 ||
                !System.Text.RegularExpressions.Regex.IsMatch(MarbleTypeId, @"^[a-z0-9_-]+\z"))
                throw new ArgumentException("Rush.MarbleTypeId must be a marble resource ID.");
        }
    }
}
