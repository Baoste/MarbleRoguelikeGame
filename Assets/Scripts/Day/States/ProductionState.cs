using MarblesECS.Core.FSM;

namespace MarblesECS.Day.States
{
    internal sealed class ProductionState : IState<DayFlowContext, DayPhase, DayTransitionReason>
    {
        public void Enter(DayFlowContext context, DayTransitionReason reason)
        {
            context.Days.StartProduction();
            context.Install(DayRuleScope.Temporary);
            context.Install(DayRuleScope.Phase);
            context.Publish(DayTrigger.ProductionEntered);
            context.Publish(DayTrigger.BuildEntered);
        }

        public StateTransition<DayPhase, DayTransitionReason>? Tick(DayFlowContext context, DayTransitionReason signal)
        {
            if (signal != DayTransitionReason.None) return null;
            var state = context.State;
            if (state.Result == DayResult.Failed)
                return new(DayPhase.WakeUp, DayTransitionReason.ProductionFailed);
            if (state.Result == DayResult.Succeeded && !state.SettlementCommitted)
                return new(DayPhase.DaySettlement, DayTransitionReason.ProductionSucceeded);
            return null;
        }

        public void Exit(DayFlowContext context, DayTransitionReason reason) => context.Publish(DayTrigger.ProductionExited);
    }
}
