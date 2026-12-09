using System;
using System.Collections.Generic;
using System.Linq;

namespace MarblesECS
{
    public enum DayPhase : byte { WakeUp, Production, DaySettlement, Rest }
    public enum DayTrigger : byte
    {
        WakeUpEntered, WakeUpExited, ProductionEntered, ProductionExited,
        DaySettlementEntered, DaySettlementExited, RestEntered, RestExited,
        BuildEntered, PlayingEntered, DrainingEntered, ShopEntered, RoundSettled,
        ProductionSucceeded, ProductionFailed, DayRetried, DayCompleted
    }
    public enum DayEventPolicy : byte { OncePerAttempt, EveryOccurrence }
    public enum DayRuleScope : byte { Campaign, Day, Phase, Temporary }
    public enum DeviceBenefit : byte { BiomassScrapCredited, MarbleValueIncreased }

    public readonly struct DaySuccessRequirement
    {
        public uint DeviceId { get; }
        public DeviceBenefit Benefit { get; }
        public int MinimumCount { get; }

        internal DaySuccessRequirement(uint deviceId, DeviceBenefit benefit, int minimumCount)
        {
            DeviceId = deviceId;
            Benefit = benefit;
            MinimumCount = minimumCount;
        }
    }

    public sealed class DayCampaignDefinition
    {
        internal const int LegacySchemaVersion = 2;
        internal const int CurrentSchemaVersion = 3;
        public int SchemaVersion { get; }
        public long StartingCompanyScrip { get; }
        public string SequenceId { get; }
        public IReadOnlyList<DayDefinition> Days { get; }
        public DeviceUnlockCatalog DeviceUnlocks { get; }
        public bool IsConfigured => Days.Count != 0;
        internal IReadOnlyList<DayRuleDefinition> CampaignRules { get; }

        internal DayCampaignDefinition(int schemaVersion, string id, long startingCompanyScrip,
            DayDefinition[] days, DayRuleDefinition[] campaignRules, DeviceUnlockCatalog deviceUnlocks = null)
        {
            if (days.Any(day => day.EmployeeQualificationOnClear && (deviceUnlocks == null || day != days[days.Length - 1])))
                throw new ArgumentException("employeeQualificationOnClear requires the final day of a chapter with saved device permissions.");
            SchemaVersion = schemaVersion;
            SequenceId = id;
            StartingCompanyScrip = startingCompanyScrip;
            Days = Array.AsReadOnly(days);
            CampaignRules = Array.AsReadOnly(campaignRules);
            DeviceUnlocks = deviceUnlocks;
        }

        public DayCampaignDefinition WithDays(params DayDefinition[] days) =>
            new DayCampaignDefinition(SchemaVersion, SequenceId, StartingCompanyScrip, days.ToArray(),
                CampaignRules.ToArray(), DeviceUnlocks);

        internal int IndexOfDay(string id)
        {
            for (int i = 0; i < Days.Count; i++)
                if (Days[i].DayId == id) return i;
            return -1;
        }
    }

    public sealed class DayDefinition
    {
        public string DayId { get; }
        public int Order { get; }
        public long TargetScore { get; }
        public long InitialBiomassScrap { get; }
        public long ClearCompanyScripReward { get; }
        public bool SkipMorningPrep { get; }
        public bool RequireMorningPrepBeforeLoadout { get; }
        public ProductionSettings Production { get; }
        public DailyLoadoutDefinition DailyLoadout { get; }
        public BloodProgressionDefinition BloodProgression { get; }
        public IReadOnlyList<MarbleSupplyEntry> MarbleSupply { get; }
        public IReadOnlyList<MarbleSupplyBatch> MaterialBatches { get; }
        internal bool EmployeeQualificationOnClear { get; }
        public IReadOnlyList<TrainingStockEntry> TrainingStock { get; }
        public ProductionFeature ProductionFeatures { get; }
        public string BoardLayoutFile { get; }
        public BoardLayoutDefinition BoardLayout { get; }
        public IReadOnlyList<MorningPrepDefinition> MorningPrep { get; }
        public IReadOnlyList<DaySuccessRequirement> SuccessRequirements { get; }
        public IReadOnlyList<DayEventDefinition> Events { get; }
        public IReadOnlyList<DayRuleDefinition> Rules { get; }

        internal DayDefinition(string id, int order, long targetScore, ProductionFeature features,
            string boardLayoutFile, BoardLayoutDefinition boardLayout, MorningPrepDefinition[] morningPrep,
            DayEventDefinition[] events, DayRuleDefinition[] rules, DailyLoadoutDefinition dailyLoadout,
            BloodProgressionDefinition bloodProgression, long initialBiomassScrap, long clearCompanyScripReward, bool skipMorningPrep,
            ProductionSettings production, DaySuccessRequirement[] successRequirements = null,
            MarbleSupplyEntry[] marbleSupply = null, TrainingStockEntry[] trainingStock = null,
            bool requireMorningPrepBeforeLoadout = false,
            MarbleSupplyBatch[] materialBatches = null, bool employeeQualificationOnClear = false)
        {
            DayId = id;
            Order = order;
            TargetScore = targetScore;
            InitialBiomassScrap = initialBiomassScrap;
            ClearCompanyScripReward = clearCompanyScripReward;
            SkipMorningPrep = skipMorningPrep;
            RequireMorningPrepBeforeLoadout = requireMorningPrepBeforeLoadout;
            Production = production;
            DailyLoadout = dailyLoadout;
            BloodProgression = bloodProgression;
            MaterialBatches = Array.AsReadOnly(materialBatches ?? Array.Empty<MarbleSupplyBatch>());
            MarbleSupply = Array.AsReadOnly(MaterialBatches.Count == 0
                ? marbleSupply ?? Array.Empty<MarbleSupplyEntry>()
                : MaterialBatches.SelectMany(batch => batch.Entries).GroupBy(entry => entry.TypeId, StringComparer.Ordinal)
                    .Select(group => new MarbleSupplyEntry(group.Key, group.Sum(entry => entry.Count),
                        group.First().InitialShell, group.First().PassiveBounceScale)).ToArray());
            EmployeeQualificationOnClear = employeeQualificationOnClear;
            TrainingStock = Array.AsReadOnly(trainingStock ?? Array.Empty<TrainingStockEntry>());
            ProductionFeatures = features;
            BoardLayoutFile = boardLayoutFile;
            BoardLayout = boardLayout;
            MorningPrep = Array.AsReadOnly(morningPrep);
            SuccessRequirements = Array.AsReadOnly(successRequirements ?? Array.Empty<DaySuccessRequirement>());
            Events = Array.AsReadOnly(events);
            Rules = Array.AsReadOnly(rules);
        }

        public DayDefinition WithSetup(string boardLayoutFile, BoardLayoutDefinition boardLayout, long initialBiomassScrap,
            DailyLoadoutDefinition loadout, bool skipMorningPrep, ProductionSettings? production = null)
        {
            var settings = production ?? Production;
            if (MarbleSupply.Count > 0 && settings.OriginalMarbleQuota != Production.OriginalMarbleQuota)
                throw new ArgumentException("A configured marble supply must match originalMarbleQuota.", nameof(production));
            if (settings.UsesTrainingStock != (TrainingStock.Count > 0))
                throw new ArgumentException("Training stock must match the production supply mode.", nameof(production));
            return new DayDefinition(DayId, Order, TargetScore, ProductionFeatures, boardLayoutFile, boardLayout,
                MorningPrep.ToArray(), Events.ToArray(), Rules.ToArray(), loadout, BloodProgression, initialBiomassScrap, ClearCompanyScripReward,
                skipMorningPrep, settings, SuccessRequirements.ToArray(), MarbleSupply.ToArray(), TrainingStock.ToArray(),
                RequireMorningPrepBeforeLoadout && !skipMorningPrep, MaterialBatches.ToArray(), EmployeeQualificationOnClear);
        }
    }

    public readonly struct BloodValueStage
    {
        public double SpentBlood { get; }
        public double BaseValue { get; }

        internal BloodValueStage(double spentBlood, double baseValue)
        {
            SpentBlood = spentBlood;
            BaseValue = baseValue;
        }
    }

    public sealed class BloodProgressionDefinition
    {
        public float InitialBlood { get; }
        public IReadOnlyList<BloodValueStage> Stages { get; }

        internal BloodProgressionDefinition(float initialBlood, IReadOnlyList<BloodValueStage> stages)
        {
            InitialBlood = initialBlood;
            Stages = stages;
        }

        internal int StageAt(double spentBlood)
        {
            int index = Stages.Count - 1;
            while (index >= 0 && spentBlood < Stages[index].SpentBlood) index--;
            return index;
        }
    }

    public sealed class DayEventDefinition
    {
        public string EventId { get; }
        public DayTrigger Trigger { get; }
        public int Priority { get; }
        public DayEventPolicy Policy { get; }
        internal Func<DayLifecycleNotice, bool> Condition { get; }
        internal IReadOnlyList<DayAction> Actions { get; }

        internal DayEventDefinition(string id, DayTrigger trigger, int priority, DayEventPolicy policy,
            Func<DayLifecycleNotice, bool> condition, DayAction[] actions)
        {
            EventId = id;
            Trigger = trigger;
            Priority = priority;
            Policy = policy;
            Condition = condition;
            Actions = Array.AsReadOnly(actions);
        }
    }

    public sealed class DayRuleDefinition
    {
        public string RuleId { get; }
        public string Type { get; }
        public DayRuleScope Scope { get; }
        public DayPhase? Phase { get; }
        public long DurationTicks { get; }
        internal AttributeEffect? Attribute { get; }
        internal Func<IDayFeature> CreateFeature { get; }

        internal DayRuleDefinition(string id, string type, DayRuleScope scope, DayPhase? phase, long durationTicks,
            AttributeEffect? attribute, Func<IDayFeature> createFeature)
        {
            RuleId = id;
            Type = type;
            Scope = scope;
            Phase = phase;
            DurationTicks = durationTicks;
            Attribute = attribute;
            CreateFeature = createFeature;
        }
    }
}
