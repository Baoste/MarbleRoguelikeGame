using Unity.Entities;

namespace MarblesECS
{
    internal static class SettlementSystem
    {
        internal static void Settle(SimulationContext context, Entity entity, MarbleContact contact)
        {
            var shell = context.Manager.GetComponentData<MarbleShell>(entity);
            if (shell.InitialPoints > 0)
            {
                var tally = context.Round;
                tally.ShellMarblesExited++;
                if (shell.RemainingPoints > 0) tally.UnbrokenShellMarblesExited++;
                context.Round = tally;
            }
            if (AttributeRuntime.Enabled(context)) { ContentSettlementSystem.Settle(context, entity, contact); return; }
            var manager = context.Manager;
            // Close the reward window before changing shared player resources.
            manager.SetComponentData(entity, new SettlementState { IsSettled = true });
            manager.SetComponentData(entity, new DespawnState { PendingDespawn = true,
                Reason = contact.Kind == MarbleContactKind.Drain ? MarbleDespawnReason.Drained : MarbleDespawnReason.Scored });
            if (contact.Kind == MarbleContactKind.Drain) return;

            double zoneMultiplier = ScoreStackSystem.RegisterScore(context, contact);
            var round = context.Round;
            long previousScore = round.Score;
            var marble = manager.GetComponentData<MarbleScore>(entity);
            var modifiers = MarbleModifierSystem.Aggregate(context, entity);
            bool isRushSource = manager.GetComponentData<ShotOrigin>(entity).IsRushSource;
            long score = MarbleRules.Settle(marble.BaseScore, marble.ScoreBonus, modifiers.ScoreAdd,
                marble.ScoreMultiplier, modifiers.ScoreMul,
                zoneMultiplier, contact.FlatScore, context.Tuning.MaxPerMarbleScore);
            bool isPending = contact.Kind == MarbleContactKind.RandomScore;
            if (isPending) { GamblingWheelSystem.Deposit(context, score, contact, isRushSource); round = context.Round; }
            else round.Score = MarbleRules.AddScore(round.Score, score, context.Tuning.MaxRoundScore);

            context.Round = round;
            context.PublishScore(new MarbleScoreEvent
            {
                Key = contact.Key, ZoneId = contact.TargetId, Position = contact.Position,
                BaseValue = marble.BaseScore, ScoreBonus = marble.ScoreBonus, ScoreAdd = modifiers.ScoreAdd,
                FlatScore = contact.FlatScore,
                PermanentMultiplier = marble.ScoreMultiplier, ModifierMultiplier = modifiers.ScoreMul,
                DeviceMultiplier = marble.ScoreMultiplier, ZoneMultiplier = zoneMultiplier,
                ScoreStackBonus = zoneMultiplier - contact.Multiplier,
                LauncherMultiplier = 1, IsRushSource = isRushSource, Score = score, RoundScore = round.Score,
                IsPending = isPending, PendingScore = round.PendingScore
            }, round.Score - previousScore, contact);
        }

    }
}
