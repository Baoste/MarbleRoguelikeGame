using System;

namespace MarblesECS.Core.FSM
{
    internal interface IState<TContext, TId, TReason> where TId : struct, Enum
    {
        void Enter(TContext context, TReason reason);
        StateTransition<TId, TReason>? Tick(TContext context, TReason signal);
        void Exit(TContext context, TReason reason);
    }

    // A null request stays in the state. A request with no target ends the flow.
    internal readonly struct StateTransition<TId, TReason> where TId : struct, Enum
    {
        internal readonly TId? Target;
        internal readonly TReason Reason;

        internal StateTransition(TId? target, TReason reason)
        {
            Target = target;
            Reason = reason;
        }
    }
}
