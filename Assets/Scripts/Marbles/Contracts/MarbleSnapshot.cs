using UnityEngine;

namespace MarblesECS
{
    public struct MarbleSnapshot
    {
        public int RoundId;
        public long Tick;
        public RoundPhase Phase;
        public RoundTransitionReason LastTransition;
        public double PhaseElapsedSeconds;
        public float Blood, BloodCapacity;
        public double BloodSpent, NextMarbleBaseValue;
        internal double? NextSuppliedBaseValue;
        public int BloodValueStage;
        public long Score;
        public long TargetScore;
        public int ActiveMarbles, OriginalMarblesLaunched;
        public double TimeSeconds;
        public double RushSecondsRemaining;
        public double RushDurationSeconds;
        public double RushCooldownSecondsRemaining;
        public double RushMeter, RushMaximum;
        public double ScoreStackBonus, ScoreStackSecondsRemaining;
        public double ScoreStackWindowSeconds;
        // Fully accelerated held-fire rate, including RUSH. Taps use MaxFireIntervalSeconds.
        public double ShotsPerSecond;
        public float Flow;
        public float NextMarbleRestitution;
    }
}
