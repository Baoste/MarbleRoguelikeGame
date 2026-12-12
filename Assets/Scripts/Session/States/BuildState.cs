using MarblesECS.Core.FSM;

namespace MarblesECS.Session.States
{
    internal sealed class BuildState : IState<SimulationContext, RoundPhase, RoundTransitionReason>
    {
        public void Enter(SimulationContext context, RoundTransitionReason reason) { }

        public StateTransition<RoundPhase, RoundTransitionReason>? Tick(SimulationContext context, RoundTransitionReason signal)
        {
            if (signal == RoundTransitionReason.RoundStarted) return new(RoundPhase.Playing, signal);
            if (signal == RoundTransitionReason.ChapterRestored) return new(RoundPhase.Won, signal);
            return null;
        }

        public void Exit(SimulationContext context, RoundTransitionReason reason) { }
    }
}
