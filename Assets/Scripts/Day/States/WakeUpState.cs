using MarblesECS.Core.FSM;

namespace MarblesECS.Day.States
{
    internal sealed class WakeUpState : IState<DayFlowContext, DayPhase, DayTransitionReason>
    {
        public void Enter(DayFlowContext context, DayTransitionReason reason)
        {
            context.Days.BeginAttempt(reason);
            context.Install(DayRuleScope.Phase);
            if (reason is DayTransitionReason.ProductionFailed or DayTransitionReason.DayRestarted)
                context.Publish(DayTrigger.DayRetried);
            context.Publish(DayTrigger.WakeUpEntered);
        }

        public StateTransition<DayPhase, DayTransitionReason>? Tick(DayFlowContext context, DayTransitionReason signal)
        {
            bool automatic = signal == DayTransitionReason.None && context.Days.Current.SkipMorningPrep;
            if (!automatic && signal != DayTransitionReason.WakeUpCompleted) return null;
            if (context.Days.WakeUpBlocker != null) return null;
            return new(DayPhase.Production, DayTransitionReason.WakeUpCompleted);
        }

        public void Exit(DayFlowContext context, DayTransitionReason reason) => context.Publish(DayTrigger.WakeUpExited);
    }
}
