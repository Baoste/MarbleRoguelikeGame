namespace MarblesECS
{
    internal static class CampaignSettlementSystem
    {
        internal static void Execute(SimulationContext context)
        {
            var round = context.Round;
            if (round.SettlementComplete) return;
            var campaign = context.Campaign;
            var rules = context.Balance.Campaign;

            GamblingWheelSystem.Draw(context);
            round = context.Round;
            round.SettlementComplete = true;
            campaign.TotalScore = MarbleRules.AddScore(campaign.TotalScore, round.Score, rules.MaxTotalScore);
            if (round.Score < round.TargetScore || !MeetsSuccessRequirements(context))
                round.Phase = (byte)RoundPhase.Lost;
            else
            {
                round.Phase = (byte)(campaign.RepeatRounds ? RoundPhase.Build : RoundPhase.Won);
            }
            context.Campaign = campaign;
            context.Round = round;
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
