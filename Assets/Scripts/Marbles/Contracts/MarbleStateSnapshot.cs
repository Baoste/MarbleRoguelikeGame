namespace MarblesECS
{
    /// <summary>Detached gameplay state for one live marble.</summary>
    public struct MarbleStateSnapshot
    {
        public MarbleKey Key;
        public ulong StableId;
        public uint DefinitionId;
        public string TypeId;
        public int InitialShell, RemainingShell;
        public float BloodInvestment;
        public double BaseScore, ScoreBonus, ScoreMultiplier;
        public double RushChanceBonus;
        public double RushDurationBonus;
        public double RushContribution, EffectiveValue;
        public bool HasScoreRushContribution;
        public double ScoreRushContribution;
        public float Restitution;
        public float PassiveBounceScale;
    }
}
