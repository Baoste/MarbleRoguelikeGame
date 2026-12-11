namespace MarblesECS
{
    /// <summary>A detached projection of the campaign's ECS components.</summary>
    public struct SessionSnapshot
    {
        public bool IsCampaign;
        public RoundPhase Phase;
        public long TotalScore;
        public long ConfirmedScore;
        public long RoundScore;
        public long TargetScore;
        public int OriginalMarblesLaunched, MarbleSupplyCount;
        public bool HasMarbleSupply => MarbleSupplyCount > 0;
        public int ShellMarblesExited, UnbrokenShellMarblesExited;
        public double UnbrokenShellExitRatio => ShellMarblesExited == 0
            ? 0 : (double)UnbrokenShellMarblesExited / ShellMarblesExited;
        public ProductionSettings Production;
        public long CompanyScripBalance, BiomassScrapBalance, LastCompanyScripReward;
        public int ShopRefreshCount;
        public int LayoutRevision;
        public bool CanCashOut;
    }
}
