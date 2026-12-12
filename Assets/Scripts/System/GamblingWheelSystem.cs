using System;

namespace MarblesECS
{
    /// <summary>One shared pool. All clocks and draws belong to the simulation, never the UI.</summary>
    internal static class GamblingWheelSystem
    {
        internal static void Deposit(SimulationContext context, double value, MarbleContact? contact = null, bool isRushSource = false)
        {
            if (!context.IsRunning || !context.HasProductionFeature(ProductionFeature.GamblingWheel) ||
                !MarbleRules.IsFinite(value) || value < 0) return;
            // Expire the previous pool before accepting a ball on the deadline.
            Tick(context);
            var round = context.Round;
            double total = Math.Min(context.Tuning.MaxRoundScore,
                round.PendingScore + round.FractionalPendingScore + value);
            if (isRushSource) round.WheelRushPool += total - (round.PendingScore + round.FractionalPendingScore);
            round.PendingScore = (long)Math.Floor(total);
            round.FractionalPendingScore = total - round.PendingScore;
            round.WheelBallCount = Math.Min(int.MaxValue - 1, round.WheelBallCount) + 1;
            round.WheelWindowSeconds = GamblingWheelRules.WindowSeconds(round.WheelBallCount);
            round.WheelExpiresAt = round.Time + round.WheelWindowSeconds;
            context.Round = round;
            if (contact.HasValue && context.FloatingText != null) context.FloatingText.WheelAnchor = contact;
        }

        internal static void Tick(SimulationContext context)
        {
            var round = context.Round;
            if (context.IsRunning && round.WheelBallCount > 0 && round.Time >= round.WheelExpiresAt)
                Draw(context);
        }

        internal static bool Draw(SimulationContext context)
        {
            var round = context.Round;
            // A zero-value ball is still an entry; an empty pool consumes no randomness.
            if (round.WheelBallCount == 0 || !context.HasProductionFeature(ProductionFeature.GamblingWheel)) return false;
            round.WheelLastPool = round.PendingScore + round.FractionalPendingScore;
            round.WheelLastMultiplier = GamblingWheelRules.Outcome(MarbleRules.NextRandom(ref round.RandomState));
            double payout = round.WheelLastPool * round.WheelLastMultiplier;
            double oldScore = round.Score + round.FractionalScore;
            double newScore = Math.Max(0, Math.Min(context.Tuning.MaxRoundScore, oldScore + payout));
            long previous = round.Score;
            round.Score = (long)Math.Floor(newScore);
            round.FractionalScore = newScore - round.Score;
            round.WheelLastScoreChange = round.Score - previous;
            round.WheelDrawCount++;
            // A mixed draw credits the whole pool to production, but only the ordinary share
            // of a positive, actually paid result is eligible for the score window.
            long eligible = round.WheelLastScoreChange;
            if (round.WheelRushPool > 0 && eligible > 0)
                eligible = Math.Min(eligible, (long)Math.Floor(
                    Math.Max(0, round.WheelLastPool - round.WheelRushPool) * round.WheelLastMultiplier));
            round.WheelRushPool = 0;
            round.PendingScore = 0;
            round.FractionalPendingScore = 0;
            round.WheelBallCount = 0;
            round.WheelExpiresAt = round.WheelWindowSeconds = 0;
            context.Round = round;
            context.Rush.RecordScore(eligible);
            var text = context.FloatingText;
            if (text != null && text.WheelAnchor is MarbleContact anchor)
            {
                text.WheelAnchor = null;
                text.Enqueue(FloatingTextEvent.FromInteger(anchor.Position, FloatingTextSource.Zone, anchor.TargetId,
                    FloatingTextType.Score, round.WheelLastScoreChange, anchor.Key));
            }
            return true;
        }
    }
}
