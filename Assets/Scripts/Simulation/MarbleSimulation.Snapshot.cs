using System;

namespace MarblesECS
{
    public sealed partial class MarbleSimulation
    {
        public RushSnapshot Rush { get { ThrowIfDisposed(); return context.Rush.Snapshot; } }
        /// <summary>Previous phase and current state. Includes activation, expiry, cooldown completion and reset.</summary>
        public event Action<RushState, RushSnapshot> RushStateChanged
        {
            add => context.Rush.StateChanged += value;
            remove => context.Rush.StateChanged -= value;
        }
        public event Action<RushSnapshot> RushProgressChanged
        {
            add => context.Rush.ProgressChanged += value;
            remove => context.Rush.ProgressChanged -= value;
        }

        /// <summary>Value copy; changing this snapshot never changes ECS state.</summary>
        public MarbleSnapshot Snapshot
        {
            get
            {
                ThrowIfDisposed();
                var round = context.Round;
                var player = context.Player;
                var flow = context.Launcher.Flow;
                var next = AttributeRuntime.Enabled(context) ? AttributeRuntime.Prepare(context, flow) : null;
                return new MarbleSnapshot
                {
                    RoundId = round.RoundId, Tick = round.Tick, Phase = (RoundPhase)round.Phase,
                    LastTransition = context.RoundFlow.LastTransition, PhaseElapsedSeconds = context.RoundFlow.ElapsedSeconds,
                    Blood = player.Blood, BloodCapacity = context.BloodCapacity, BloodSpent = player.BloodSpent,
                    NextMarbleBaseValue = next?.Quote.BaseValue ?? context.Tuning.BaseScore,
                    NextSuppliedBaseValue = next?.SuppliedBaseValue,
                    BloodValueStage = next?.BloodValueStage ?? -1,
                    Score = round.Score, TargetScore = round.TargetScore,
                    ActiveMarbles = round.ActiveMarbleCount, OriginalMarblesLaunched = round.OriginalMarblesLaunched,
                    TimeSeconds = round.Time,
                    Rush = context.Rush.Snapshot,
                    ScoreStackBonus = ScoreStackSystem.Bonus(context),
                    ScoreStackSecondsRemaining = Math.Max(0, round.ScoreStackExpiresAt - round.Time),
                    ScoreStackWindowSeconds = round.ScoreStackWindowSeconds,
                    ShotsPerSecond = 1d / context.Tuning.FireIntervalSeconds,
                    Flow = flow,
                    NextMarbleRestitution = next != null
                        ? (float)next.Values[(int)GameAttribute.BALL_BOUNCE] : context.Tuning.BaseRestitution
                };
            }
        }

    }
}
