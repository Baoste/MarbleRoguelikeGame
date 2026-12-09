using Unity.Collections;
using Unity.Entities;

namespace MarblesECS
{
    public enum DayCampaignStatus : byte { NotStarted, Active, Completed }
    public enum DayResult : byte { Pending, InProgress, Succeeded, Failed }
    public enum DayTransitionReason : byte
    {
        None, CampaignStarted, WakeUpCompleted, ProductionSucceeded, ProductionFailed, DaySettlementCompleted, RestCompleted, CampaignCompleted
    }

    public readonly struct MarbleBatchProgress
    {
        public int BatchNumber { get; }
        public int BatchCount { get; }
        public int LaunchedInBatch { get; }
        public int BatchSize { get; }

        private MarbleBatchProgress(int number, int count, int launched, int size)
        {
            BatchNumber = number;
            BatchCount = count;
            LaunchedInBatch = launched;
            BatchSize = size;
        }

        internal static MarbleBatchProgress For(DayDefinition day, int launched, int quota)
        {
            if (quota == 0) return default;
            var batches = day?.MaterialBatches;
            if (batches == null || batches.Count == 0) return new MarbleBatchProgress(1, 1, launched, quota);

            // A completed batch immediately gives way to the next one. Keep the last batch visible while draining.
            int last = batches.Count - 1;
            for (int i = 0; i < last; i++)
            {
                int size = batches[i].Count;
                if (launched < size) return new MarbleBatchProgress(i + 1, batches.Count, launched, size);
                launched -= size;
            }
            return new MarbleBatchProgress(batches.Count, batches.Count, launched, batches[last].Count);
        }
    }

    public readonly struct DayProgressSnapshot
    {
        public DayCampaignStatus Status { get; }
        public string SequenceId { get; }
        public string DayId { get; }
        public int DayIndex { get; }
        public int DayCount { get; }
        public int CompletedDays { get; }
        public DayPhase Phase { get; }
        public DayPhase PreviousPhase { get; }
        public int Attempt { get; }
        public DayResult Result { get; }
        public bool SettlementCommitted { get; }
        public bool IsFormalEmployee { get; }
        public bool ChapterTwoUnlocked { get; }
        public DayTransitionReason LastTransition { get; }
        /// <summary>Pass the version seen by the caller when completing an outer phase.</summary>
        public long Version { get; }
        public bool LifecyclePending { get; }
        public int MorningPrepRemaining { get; }
        public bool ShopOpen { get; }
        public int SettledRounds { get; }
        public long ProductionTicks { get; }
        public uint RunSeed { get; }
        public uint AttemptStartRandomState { get; }
        public uint RandomState { get; }

        internal DayProgressSnapshot(DayRuntimeData state, int count, uint randomState, bool pending, ChapterSaveData progress)
        {
            Status = state.Status;
            SequenceId = state.SequenceId.ToString();
            DayId = state.DayId.ToString();
            DayIndex = state.DayIndex;
            DayCount = count;
            CompletedDays = state.CompletedDays;
            Phase = state.Phase;
            PreviousPhase = state.PreviousPhase;
            Attempt = state.Attempt;
            Result = state.Result;
            SettlementCommitted = state.SettlementCommitted;
            IsFormalEmployee = progress?.formalEmployee ?? false;
            ChapterTwoUnlocked = progress?.chapterTwoUnlocked ?? false;
            LastTransition = state.LastTransition;
            Version = state.Version;
            LifecyclePending = pending;
            MorningPrepRemaining = state.MorningPrepRemaining;
            ShopOpen = state.ShopOpen;
            SettledRounds = state.SettledRounds;
            ProductionTicks = state.ProductionTicks;
            RunSeed = state.RunSeed;
            AttemptStartRandomState = state.AttemptStartRandomState;
            RandomState = randomState;
        }
    }

    public readonly struct DayLifecycleNotice
    {
        public DayProgressSnapshot Day { get; }
        public DayTrigger Trigger { get; }
        public long Occurrence { get; }
        public RoundPhase RoundPhase { get; }
        public int RoundId { get; }

        internal DayLifecycleNotice(DayProgressSnapshot day, DayTrigger trigger, long occurrence, RoundPhase roundPhase, int roundId)
        {
            Day = day;
            Trigger = trigger;
            Occurrence = occurrence;
            RoundPhase = roundPhase;
            RoundId = roundId;
        }
    }

    public readonly struct DayRetryRandomContext
    {
        public DayProgressSnapshot FailedAttempt { get; }
        public uint CheckpointState { get; }

        internal DayRetryRandomContext(DayProgressSnapshot failedAttempt, uint checkpointState)
        {
            FailedAttempt = failedAttempt;
            CheckpointState = checkpointState;
        }
    }

    public delegate uint DayRetryRandomPolicy(DayRetryRandomContext context);

    internal struct DayRuntimeData : IComponentData
    {
        internal FixedString128Bytes SequenceId, DayId;
        internal DayCampaignStatus Status;
        internal int DayIndex, CompletedDays, Attempt;
        internal DayPhase Phase, PreviousPhase;
        internal DayResult Result;
        internal bool SettlementCommitted;
        internal bool ShopOpen, ShopStockReady;
        internal DayTransitionReason LastTransition;
        internal long Version, ProductionTicks;
        internal int SettledRounds, MorningPrepRemaining;
        internal uint RunSeed, AttemptStartRandomState;
    }

    internal struct MorningPrepProgress : IBufferElementData
    {
        internal FixedString128Bytes ObjectiveId;
        internal bool Completed;
    }

    internal struct DayBenefitProgress : IBufferElementData
    {
        internal DaySuccessRequirement Requirement;
        internal int Count;
    }
}
