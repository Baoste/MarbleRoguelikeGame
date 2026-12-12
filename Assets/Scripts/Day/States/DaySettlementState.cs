using MarblesECS.Core.FSM;

namespace MarblesECS.Day.States
{
    internal sealed class DaySettlementState : IState<DayFlowContext, DayPhase, DayTransitionReason>
    {
        public void Enter(DayFlowContext context, DayTransitionReason reason)
        {
            context.Days.SettleDay();
            context.Install(DayRuleScope.Phase);
            context.Publish(DayTrigger.DaySettlementEntered);
        }

        public StateTransition<DayPhase, DayTransitionReason>? Tick(DayFlowContext context, DayTransitionReason signal)
        {
            if (signal != DayTransitionReason.DaySettlementCompleted) return null;
            var state = context.State;
            if (state.Result != DayResult.Succeeded || state.SettlementCommitted) return null;
            return new(DayPhase.Rest, signal);
        }

        public void Exit(DayFlowContext context, DayTransitionReason reason) => context.Publish(DayTrigger.DaySettlementExited);
    }
}
