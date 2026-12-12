using MarblesECS.Core.FSM;

namespace MarblesECS.Session.States
{
    // Only a new session or a restored Day checkpoint can leave this terminal state.
    internal sealed class LostState : IState<SimulationContext, RoundPhase, RoundTransitionReason>
    {
        public void Enter(SimulationContext context, RoundTransitionReason reason) { }
        public StateTransition<RoundPhase, RoundTransitionReason>? Tick(SimulationContext context, RoundTransitionReason signal) => null;
        public void Exit(SimulationContext context, RoundTransitionReason reason) { }
    }
}
