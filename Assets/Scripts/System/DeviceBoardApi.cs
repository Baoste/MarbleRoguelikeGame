using System;
using UnityEngine.Scripting;

namespace MarblesECS
{
    /// <summary>Temporary board-wide effects; this API has the lifetime of its owning Lua callback.</summary>
    [Preserve]
    public sealed class DeviceBoardApi
    {
        public bool RushActive => context().Rush.IsActive;
        public long RushScore => context().Rush.Snapshot.CurrentScore;
        public long RushScoreThreshold => context().Rush.Tuning.ScoreThreshold;
        private readonly Func<SimulationContext> context;
        private readonly int sourceId;
        internal DeviceBoardApi(Func<SimulationContext> context, int sourceId) { this.context = context; this.sourceId = sourceId; }
        public int MultiplyScore(double factor, double seconds)
        {
            var c = context();
            int id = c.BoardScores.Add(c, sourceId, factor, seconds);
            if (id != 0 && factor != 1) FloatingTextFeedback.DeviceAtPose(c, sourceId, FloatingTextType.Multiplier, factor);
            return id;
        }
        public int AddScoreMultiplier(double amount, double seconds) => MultiplyScore(amount, seconds);
        public double GetScoreMultiplierEndTime(int effectId)
        { var c = context(); return c.BoardScores.EndTime(c, effectId); }
    }
}
