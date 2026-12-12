using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MarblesECS.Core.FSM
{
    internal abstract class StateMachine<TContext, TId, TReason> where TId : struct, Enum
    {
        private readonly Dictionary<TId, IState<TContext, TId, TReason>> states = new();
        private IState<TContext, TId, TReason> current;
        private StateTransition<TId, TReason>? pending;
        private bool dispatching;
        private long enteredAt;

        protected TContext Context { get; }
        internal TId? Current { get; private set; }
        internal TReason LastTransition { get; private set; }
        internal double ElapsedSeconds => current == null ? 0 :
            (Stopwatch.GetTimestamp() - enteredAt) / (double)Stopwatch.Frequency;
        protected bool HasPending => pending.HasValue;

        protected StateMachine(TContext context) => Context = context;

        protected void Register(TId id, IState<TContext, TId, TReason> state) => states.Add(id, state);

        // A new session or a restored checkpoint starts a fresh lifetime.
        protected void Reset(TId id, TReason reason)
        {
            BeginReset(id, reason);
            Commit();
        }

        // Starting a fresh lifetime can require asynchronous exit work, even for the same state.
        protected void BeginReset(TId id, TReason reason)
        {
            if (dispatching || HasPending) throw new InvalidOperationException("Cannot reset during a state transition.");
            if (!states.ContainsKey(id)) throw new InvalidOperationException($"Unregistered state {id}.");
            dispatching = true;
            try
            {
                pending = new StateTransition<TId, TReason>(id, reason);
                current?.Exit(Context, reason);
            }
            catch { pending = null; throw; }
            finally { dispatching = false; }
        }

        // Accept at most one request. Exit may enqueue work that must finish before Commit.
        protected bool Tick(TReason signal = default)
        {
            if (dispatching || HasPending || current == null) return false;
            dispatching = true;
            try
            {
                var request = current.Tick(Context, signal);
                if (!request.HasValue) return false;
                var change = request.Value;
                if (change.Target.HasValue)
                {
                    if (EqualityComparer<TId>.Default.Equals(change.Target.Value, Current.Value)) return false;
                    if (!states.ContainsKey(change.Target.Value))
                        throw new InvalidOperationException($"Unregistered state {change.Target.Value}.");
                }
                pending = change;
                current.Exit(Context, change.Reason);
                return true;
            }
            finally { dispatching = false; }
        }

        protected bool Commit()
        {
            if (dispatching || !HasPending) return false;
            dispatching = true;
            try
            {
                var change = pending.Value;
                pending = null;
                Enter(change.Target, change.Target.HasValue ? states[change.Target.Value] : null, change.Reason);
                return true;
            }
            finally { dispatching = false; }
        }

        private void Enter(TId? id, IState<TContext, TId, TReason> next, TReason reason)
        {
            // Commit hooks may still capture the outgoing state's snapshot (including its time).
            OnTransition(id, reason);
            Current = id;
            LastTransition = reason;
            enteredAt = Stopwatch.GetTimestamp();
            current = next;
            current?.Enter(Context, reason);
        }

        protected abstract void OnTransition(TId? target, TReason reason);
    }
}
