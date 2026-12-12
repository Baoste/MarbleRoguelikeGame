using System;
using MarblesECS.Core.FSM;
using MarblesECS.Session.States;

namespace MarblesECS.Session
{
    internal sealed class RoundStateMachine : StateMachine<SimulationContext, RoundPhase, RoundTransitionReason>
    {
        internal RoundStateMachine(SimulationContext context) : base(context)
        {
            Register(RoundPhase.Build, new BuildState());
            Register(RoundPhase.Playing, new PlayingState());
            Register(RoundPhase.Draining, new DrainingState());
            Register(RoundPhase.Won, new WonState());
            Register(RoundPhase.Lost, new LostState());
            Reset(RoundPhase.Lost, RoundTransitionReason.None);
        }

        internal void StartRound(RoundData round, RoundTransitionReason reason)
        {
            if (reason == RoundTransitionReason.RoundStarted && Context.Balance != null)
            {
                Synchronize();
                if (!Tick(reason)) throw new InvalidOperationException("A campaign round must start in Build.");
                Context.Round = round;
                Commit();
                return;
            }

            Context.Round = round;
            Reset(Context.Balance == null ? RoundPhase.Playing : RoundPhase.Build, reason);
        }

        internal void RestoreCheckpoint(RoundData round)
        {
            Context.Round = round;
            Reset((RoundPhase)round.Phase, RoundTransitionReason.CheckpointRestored);
        }

        internal void RestoreCompletedChapter() => Require(RoundTransitionReason.ChapterRestored);

        internal void SetProgressSaved(bool saved) =>
            Require(saved ? RoundTransitionReason.ProgressSaved : RoundTransitionReason.SaveDeferred);

        private void Require(RoundTransitionReason signal)
        {
            if (!Request(signal)) throw new InvalidOperationException($"Invalid round transition {signal} from {Current}.");
        }

        internal bool Request(RoundTransitionReason signal)
        {
            Synchronize();
            return Tick(signal) && Commit();
        }

        internal void Advance()
        {
            // An empty board can finish draining in the same fixed step that exhausted the supply.
            if (!Request(RoundTransitionReason.None) || Current != RoundPhase.Draining) return;
            if (Tick()) Commit();
        }

        private void Synchronize()
        {
            // ECS is authoritative when a complete round component is replaced outside the normal loop.
            var phase = (RoundPhase)Context.Round.Phase;
            if (phase != Current) Reset(phase, RoundTransitionReason.CheckpointRestored);
        }

        protected override void OnTransition(RoundPhase? target, RoundTransitionReason reason)
        {
            var round = Context.Round;
            round.Phase = (byte)target.Value;
            Context.Round = round;
        }
    }
}
