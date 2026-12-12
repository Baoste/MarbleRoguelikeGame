using MarblesECS.Core.FSM;

namespace MarblesECS.Day.States
{
    internal sealed class RestState : IState<DayFlowContext, DayPhase, DayTransitionReason>
    {
        public void Enter(DayFlowContext context, DayTransitionReason reason)
        {
            if (reason == DayTransitionReason.CampaignCompleted)
            {
                context.Days.RestoreCompletedChapter();
                return;
            }

            var state = context.State;
            state.SettlementCommitted = true;
            context.State = state;
            context.Install(DayRuleScope.Phase);
            context.Publish(DayTrigger.RestEntered);
        }

        public StateTransition<DayPhase, DayTransitionReason>? Tick(DayFlowContext context, DayTransitionReason signal)
        {
            if (signal != DayTransitionReason.RestCompleted || !context.State.SettlementCommitted) return null;
            if (context.Days.IsLastDay) return new(null, DayTransitionReason.CampaignCompleted);
            return new(DayPhase.WakeUp, signal);
        }

        public void Exit(DayFlowContext context, DayTransitionReason reason)
        {
            context.Publish(DayTrigger.RestExited);
            if (reason is DayTransitionReason.RestCompleted or DayTransitionReason.CampaignCompleted)
                context.Publish(DayTrigger.DayCompleted);
        }
    }
}
