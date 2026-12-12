namespace MarblesECS
{
    public enum RoundPhase : byte { Playing, Draining, Won, Lost, Build, Settling = Draining }

    public enum RoundTransitionReason : byte
    {
        None, SessionStarted, DayStarted, RoundStarted, SupplyExhausted, FiringEnded, CashOut,
        BloodRestored, MarbleRefunded, RushStarted, RoundSettled, SaveDeferred, ProgressSaved,
        CheckpointRestored, ChapterRestored
    }
}
