using MarblesECS.Core.FSM;

namespace MarblesECS.Session.States
{
    internal sealed class DrainingState : IState<SimulationContext, RoundPhase, RoundTransitionReason>
    {
        private bool waitingForSave;

        public void Enter(SimulationContext context, RoundTransitionReason reason)
        {
            waitingForSave = reason == RoundTransitionReason.SaveDeferred;
            if (reason == RoundTransitionReason.CheckpointRestored) return;
            var round = context.Round;
            if (waitingForSave) round.SettlementComplete = false;
            else
            {
                round.DrainStartedAt = round.Time + context.Rush.Snapshot.RemainingDuration;
                if (reason == RoundTransitionReason.CashOut) round.CashoutRequested = true;
                context.ClearFireInput();
            }
            context.Round = round;
        }

        public StateTransition<RoundPhase, RoundTransitionReason>? Tick(SimulationContext context, RoundTransitionReason signal)
        {
            if (waitingForSave)
            {
                if (signal == RoundTransitionReason.ProgressSaved) return new(RoundPhase.Won, signal);
                return null;
            }

            var round = context.Round;
            if (round.SettlementComplete) return null;
            if (signal == RoundTransitionReason.None)
            {
                if (round.ActiveMarbleCount != 0 || context.Rush.IsActive) return null;
                // A final wheel payout can start a burst even after the last original leaves.
                GamblingWheelSystem.Draw(context);
                if (context.Rush.IsActive) return null;
                return new(RoundFlowSystem.Settle(context), RoundTransitionReason.RoundSettled);
            }

            if (round.CashoutRequested) return null;
            if (context.HasMarbleSupply && (round.OriginalMarblesLaunched >= context.OriginalMarbleSupply.Length ||
                signal != RoundTransitionReason.BloodRestored)) return null;
            if (signal == RoundTransitionReason.MarbleRefunded ||
                (signal == RoundTransitionReason.BloodRestored && RoundFlowSystem.CanAffordShot(context)))
                return new(RoundPhase.Playing, signal);
            return null;
        }

        public void Exit(SimulationContext context, RoundTransitionReason reason)
        {
            waitingForSave = false;
            if (reason == RoundTransitionReason.RoundSettled) RoundFlowSystem.ClearRoundEffects(context);
        }
    }
}
