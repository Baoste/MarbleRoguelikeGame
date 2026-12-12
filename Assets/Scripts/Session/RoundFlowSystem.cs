namespace MarblesECS.Session
{
    internal static class RoundFlowSystem
    {
        internal static RoundPhase Settle(SimulationContext context)
        {
            GamblingWheelSystem.Draw(context);
            if (context.Balance != null) return CampaignSettlementSystem.Settle(context);
            var round = context.Round;
            return round.Score >= round.TargetScore ? RoundPhase.Won : RoundPhase.Lost;
        }

        internal static void ClearRoundEffects(SimulationContext context)
        {
            var round = context.Round;
            round.RushEndTick = 0;
            round.RushRemaining = round.RushMeter = round.RushDuration = round.RushCooldownRemaining = 0;
            round.ScoreStackCount = 0;
            round.ScoreStackExpiresAt = 0;
            round.ScoreStackWindowSeconds = 0;
            context.Round = round;
            context.Transients.Clear();
            context.BoardScores.Clear();
            context.BoardRush.Clear();
            context.ClearFireInput();
        }

        internal static bool SupplyFinished(SimulationContext context)
        {
            if (context.HasMarbleSupply) return context.Round.OriginalMarblesLaunched >= context.OriginalMarbleSupply.Length;
            if (RushSystem.Active(context)) return false;
            return !CanAffordShot(context);
        }

        internal static bool CanAffordShot(SimulationContext context)
        {
            // Players can lower flow when the current shot is unaffordable.
            float cost = AttributeRuntime.Enabled(context)
                ? AttributeRuntime.MinimumShotCost(context) : MarbleRules.Quote(context.Tuning, 0).Cost;
            return context.Player.Blood >= cost;
        }
    }
}
