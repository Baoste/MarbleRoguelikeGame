using System;
using System.Collections.Generic;

namespace MarblesECS
{
    /// <summary>One score window per simulation. Only positive, committed production credits enter it.</summary>
    internal sealed class RushSystem
    {
        private const double Epsilon = 1e-6;
        private readonly SimulationContext context;
        private readonly Queue<(double Expires, long Points)> credits = new Queue<(double, long)>();
        private RushState state;
        private double startedAt;
        private int spawned;
        private long score;

        internal RushSystem(SimulationContext context, RushTuning tuning)
        {
            this.context = context;
            Tuning = tuning;
        }

        internal RushTuning Tuning { get; }
        private bool Enabled => context.HasProductionFeature(ProductionFeature.Rush);
        internal bool IsActive => state == RushState.Active && Enabled;
        internal event Action<RushState, RushSnapshot> StateChanged;
        internal event Action<RushSnapshot> ProgressChanged;

        internal RushSnapshot Snapshot
        {
            get
            {
                double untilEnd = startedAt + Tuning.DurationSeconds - context.Round.Time;
                return new RushSnapshot(Enabled, state, score, Tuning,
                    state == RushState.Active ? Math.Max(0, untilEnd) : 0,
                    state == RushState.Cooldown ? Math.Max(0, untilEnd + Tuning.CooldownSeconds) : 0);
            }
        }

        internal void RecordScore(long credited)
        {
            if (credited <= 0 || state != RushState.Accumulating || !Enabled || !context.IsRunning) return;
            double now = context.Round.Time;
            Expire(now);
            score += credited;
            if (score < Tuning.ScoreThreshold)
            {
                credits.Enqueue((now + Tuning.ScoreWindowSeconds, credited));
                ProgressChanged?.Invoke(Snapshot);
                return;
            }

            startedAt = now;
            spawned = 0;
            credits.Clear();
            score = 0;
            // A late score or wheel draw can reopen supply during draining. Give the
            // last drop the same time to settle as the last player shot.
            var round = context.Round;
            if (round.Phase == (byte)RoundPhase.Draining)
            {
                round.DrainStartedAt = now + Tuning.DurationSeconds;
                context.Round = round;
            }
            ChangeState(RushState.Active);
            ProgressChanged?.Invoke(Snapshot);
        }

        internal void Tick()
        {
            if (!Enabled) return;
            double now = context.Round.Time;
            if (state == RushState.Accumulating)
            {
                Expire(now);
                return;
            }

            // Anchor both deadlines to activation, so even a step spanning a boundary
            // consumes exactly the elapsed simulation time. Retry blocked slots only while active.
            double elapsed = now - startedAt;
            if (state == RushState.Active)
            {
                int due = (int)Math.Floor(Math.Min(elapsed + Epsilon, Tuning.DurationSeconds) * Tuning.SpawnRate + 1e-7);
                while (spawned < due && ContentSpawnSystem.TryDrop(context, context.RushShell)) spawned++;
                if (elapsed + Epsilon < Tuning.DurationSeconds) return;
                ChangeState(RushState.Cooldown);
            }
            if (elapsed + Epsilon >= Tuning.DurationSeconds + Tuning.CooldownSeconds)
                ChangeState(RushState.Accumulating);
        }

        private void Expire(double now)
        {
            long before = score;
            while (credits.Count != 0 && credits.Peek().Expires <= now + Epsilon)
                score -= credits.Dequeue().Points;
            if (score != before) ProgressChanged?.Invoke(Snapshot);
        }

        private void ChangeState(RushState next)
        {
            if (next == state) return;
            var previous = state;
            state = next;
            StateChanged?.Invoke(previous, Snapshot);
        }

        internal void Shutdown()
        {
            StateChanged = null;
            ProgressChanged = null;
            Reset();
        }

        internal void Reset()
        {
            bool hadScore = score != 0;
            score = 0;
            credits.Clear();
            spawned = 0;
            startedAt = 0;
            ChangeState(RushState.Accumulating);
            if (hadScore) ProgressChanged?.Invoke(Snapshot);
        }
    }
}
