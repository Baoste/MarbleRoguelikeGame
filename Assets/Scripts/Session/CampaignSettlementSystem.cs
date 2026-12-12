namespace MarblesECS
{
    internal static class CampaignSettlementSystem
    {
        internal static RoundPhase Settle(SimulationContext context)
        {
            var round = context.Round;
            var campaign = context.Campaign;
            var rules = context.Balance.Campaign;
            round.SettlementComplete = true;
            campaign.TotalScore = MarbleRules.AddScore(campaign.TotalScore, round.Score, rules.MaxTotalScore);
            context.Campaign = campaign;
            context.Round = round;
            if (round.Score < round.TargetScore || !MeetsSuccessRequirements(context)) return RoundPhase.Lost;
            return campaign.RepeatRounds ? RoundPhase.Build : RoundPhase.Won;
        }

        internal static void RecordDeviceBenefit(SimulationContext context, uint deviceId, DeviceBenefit benefit)
        {
            var progress = context.Manager.GetBuffer<DayBenefitProgress>(context.RoundEntity);
            for (int i = 0; i < progress.Length; i++)
            {
                var item = progress[i];
                if (item.Requirement.DeviceId != deviceId || item.Requirement.Benefit != benefit) continue;
                if (item.Count < item.Requirement.MinimumCount)
                {
                    item.Count++;
                    progress[i] = item;
                }
                return;
            }
        }

        private static bool MeetsSuccessRequirements(SimulationContext context)
        {
            foreach (var item in context.Manager.GetBuffer<DayBenefitProgress>(context.RoundEntity))
                if (item.Count < item.Requirement.MinimumCount) return false;
            return true;
        }
    }
}
