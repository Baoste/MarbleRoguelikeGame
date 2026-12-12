using MarblesECS.Core.FSM;
using MarblesECS.Day.States;

namespace MarblesECS.Day
{
    internal sealed class DayStateMachine : StateMachine<DayFlowContext, DayPhase, DayTransitionReason>
    {
        private bool processing, faulted;

        internal bool Busy => processing || faulted || HasPending || Context.Events.IsBusy;

        internal DayStateMachine(DayFlowContext context) : base(context)
        {
            Register(DayPhase.WakeUp, new WakeUpState());
            Register(DayPhase.Production, new ProductionState());
            Register(DayPhase.DaySettlement, new DaySettlementState());
            Register(DayPhase.Rest, new RestState());
        }

        internal void Start(bool completed)
        {
            if (Context.State.Status != DayCampaignStatus.NotStarted) return;
            Advance(completed ? DayTransitionReason.CampaignCompleted : DayTransitionReason.CampaignStarted);
        }

        internal bool TryComplete(DayTransitionReason reason) =>
            (reason is DayTransitionReason.WakeUpCompleted or DayTransitionReason.DaySettlementCompleted or DayTransitionReason.RestCompleted)
            && !Busy && Context.State.Status == DayCampaignStatus.Active && Advance(reason);

        internal void Pump() => Advance(DayTransitionReason.None);

        internal bool StartAttempt(bool retry) => !Busy &&
            Advance(retry ? DayTransitionReason.DayRestarted : DayTransitionReason.DaySelected);

        private bool Advance(DayTransitionReason signal)
        {
            if (processing || faulted) return false;
            processing = true;
            try
            {
                if (signal == DayTransitionReason.CampaignStarted) Reset(DayPhase.WakeUp, signal);
                else if (signal == DayTransitionReason.CampaignCompleted) Reset(DayPhase.Rest, signal);
                else if (signal is DayTransitionReason.DaySelected or DayTransitionReason.DayRestarted)
                    BeginReset(DayPhase.WakeUp, signal);
                else if (signal != DayTransitionReason.None && !Tick(signal)) return false;

                // Finish notices from the previous boundary before committing an exit or
                // considering an automatic transition (production result or skipped morning).
                while (Context.Events.Drain())
                {
                    if (HasPending) Commit();
                    else if (!Tick()) break;
                }
                return true;
            }
            catch { faulted = true; throw; }
            finally { processing = false; }
        }

        protected override void OnTransition(DayPhase? target, DayTransitionReason reason)
        {
            var state = Context.State;
            if (reason == DayTransitionReason.DaySelected) Context.Days.PrepareSelectedDay(ref state);
            else if (state.Status == DayCampaignStatus.Active)
            {
                // Keep the failed attempt visible until its checkpoint can actually be restored.
                if (reason is DayTransitionReason.ProductionFailed or DayTransitionReason.DayRestarted)
                    Context.Days.RestoreCheckpoint();
                else if (state.Phase == DayPhase.Rest) Context.Days.EndDay(ref state, !target.HasValue);
                else
                {
                    Context.Rules.RemoveSource(Context.Days.Current.DayId, DayRuleScope.Phase);
                    if (state.Phase == DayPhase.Production)
                        Context.Rules.RemoveSource(Context.Days.Current.DayId, DayRuleScope.Temporary);
                }
            }

            state.PreviousPhase = state.Phase;
            state.Phase = target ?? state.Phase;
            state.LastTransition = reason;
            state.Version = checked(state.Version + 1);
            state.Status = reason == DayTransitionReason.CampaignCompleted ? DayCampaignStatus.Completed : DayCampaignStatus.Active;
            Context.State = state;
        }
    }
}
