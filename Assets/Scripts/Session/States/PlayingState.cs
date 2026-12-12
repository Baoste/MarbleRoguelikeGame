using MarblesECS.Core.FSM;

namespace MarblesECS.Session.States
{
    internal sealed class PlayingState : IState<SimulationContext, RoundPhase, RoundTransitionReason>
    {
        public void Enter(SimulationContext context, RoundTransitionReason reason)
        {
            if (reason != RoundTransitionReason.BloodRestored && reason != RoundTransitionReason.RushStarted) return;
            var round = context.Round;
            round.DrainStartedAt = 0;
            context.Round = round;
        }

        public StateTransition<RoundPhase, RoundTransitionReason>? Tick(SimulationContext context, RoundTransitionReason signal)
        {
            if (signal == RoundTransitionReason.FiringEnded ||
                (signal == RoundTransitionReason.CashOut && CampaignStateUtility.CanCashOut(context)))
                return new(RoundPhase.Draining, signal);
            if (signal == RoundTransitionReason.None && RoundFlowSystem.SupplyFinished(context))
                return new(RoundPhase.Draining, RoundTransitionReason.SupplyExhausted);
            return null;
        }

        public void Exit(SimulationContext context, RoundTransitionReason reason) { }
    }
}
