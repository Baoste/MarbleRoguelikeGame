using MarblesECS.Core.FSM;

namespace MarblesECS.Session.States
{
    internal sealed class WonState : IState<SimulationContext, RoundPhase, RoundTransitionReason>
    {
        public void Enter(SimulationContext context, RoundTransitionReason reason)
        {
            if (reason != RoundTransitionReason.ProgressSaved && reason != RoundTransitionReason.ChapterRestored) return;
            var round = context.Round;
            round.SettlementComplete = true;
            context.Round = round;
        }

        public StateTransition<RoundPhase, RoundTransitionReason>? Tick(SimulationContext context, RoundTransitionReason signal)
        {
            if (signal == RoundTransitionReason.SaveDeferred) return new(RoundPhase.Draining, signal);
            return null;
        }

        public void Exit(SimulationContext context, RoundTransitionReason reason) { }
    }
}
