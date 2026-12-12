using System;
using MarblesECS.Day;

namespace MarblesECS
{
    public sealed partial class MarbleSimulation
    {
        private DayFlowSystem dayFlow;
        private bool startingDay;
        internal event Action DayBoardResetting;
        internal event Action DayBoardRestored;

        public DayProgressSnapshot Day => dayFlow == null ? default : dayFlow.Snapshot;
        public DayDefinition CurrentDayDefinition => dayFlow?.Current;
        public string ChapterProgressSaveError => dayFlow?.ProgressSaveError;
        public bool LoadoutConfirmed => dayFlow == null || dayFlow.LoadoutConfirmed;
        public bool HasProductionFeature(ProductionFeature feature) => context.HasProductionFeature(feature);
        internal bool HasDayFlow => dayFlow != null;
        public bool ProductionCommandsAvailable => !startingDay && (dayFlow == null || dayFlow.AllowsProduction);
        internal bool CanSimulateProduction => ProductionCommandsAvailable && context.IsRunning;

        public bool TryStartDayCampaign(DayCampaignDefinition definition, IMarblePhysics physics, out string error,
            uint? randomSeed = null, DayRetryRandomPolicy retryRandom = null) =>
            TryStartDayCampaign(definition, physics, out error, randomSeed, retryRandom, null);

        internal bool TryStartDayCampaign(DayCampaignDefinition definition, IMarblePhysics physics, out string error,
            uint? randomSeed, DayRetryRandomPolicy retryRandom, ChapterSaveStore saveStore)
        {
            ThrowIfDisposed();
            if (dayFlow != null || startingDay || insidePhysicsStep)
            { error = "A Day campaign can only start once at a simulation step boundary."; return false; }
            if (context.Balance == null)
            { error = "Day campaigns require the existing GameBalance production session."; return false; }
            if (definition == null || !definition.IsConfigured)
            { error = "The Day sequence is unconfigured. Add at least one Day before starting."; return false; }
            if (definition.Days[0].DailyLoadout != null && context.Content == null)
            { error = "Daily loadouts require GameContent for their device effects."; return false; }
            if (!(physics is IMarbleDayPhysics dayPhysics) || (started && !ReferenceEquals(physics, context.Physics)))
            { error = "Use the current physics adapter with Day checkpoint support."; return false; }

            try
            {
                ValidateRuleAttributes(definition.CampaignRules);
                if (definition.MarbleTypes.TryGetValue(context.Rush.Tuning.MarbleTypeId, out var rushShell))
                    context.RushShell = rushShell;
                if (definition.DeviceUnlocks != null)
                {
                    _ = ProductionToolCatalog.Entries;
                    foreach (var unlock in definition.DeviceUnlocks.Entries)
                        if (CampaignStateUtility.Device(context, unlock.DeviceId) == null)
                            throw new ArgumentException($"Permission catalog device {unlock.DeviceId} is missing from this balance.");
                }
                foreach (var day in definition.Days)
                {
                    if (day.InitialBiomassScrap < 0 || day.InitialBiomassScrap > CampaignWalletSystem.MaxBalance)
                        throw new ArgumentException($"Day '{day.DayId}' initialBiomassScrap is outside the wallet range.");
                    if (day.Production.InstallsByType && day.DailyLoadout == null)
                        throw new ArgumentException($"Day '{day.DayId}' needs a loadout to install by device type.");
                    if (day.Production.UsesTrainingStock && (day.TrainingStock.Count == 0 || day.DailyLoadout.Shop != null))
                        throw new ArgumentException($"Day '{day.DayId}' needs stock entries and a loadout without shop draws for training.");
                    if (definition.DeviceUnlocks != null && (day.DailyLoadout == null || day.DailyLoadout.Shop != null))
                        throw new ArgumentException($"Day '{day.DayId}' needs a catalog-compatible daily loadout.");
                    if (day.SkipMorningPrep && !day.Production.UsesTrainingStock && day.DailyLoadout is DailyLoadoutDefinition loadout &&
                        loadout.MinLoadoutTypeCount > (loadout.SelectionMode == LoadoutSelectionMode.AutoSelectAvailable
                            ? loadout.DefaultPegIds.Count : loadout.RequiredPegIds.Count))
                        throw new ArgumentException($"Day '{day.DayId}' needs enough preselected types to skip Morning Prep.");
                    if (day.TargetScore > context.Tuning.MaxRoundScore)
                        throw new ArgumentException($"Day '{day.DayId}' targetScore exceeds this session's MaxRoundScore.");
                    if (day.BloodProgression?.Stages.Count > 0 && context.Content == null)
                        throw new ArgumentException($"Day '{day.DayId}' blood progression requires GameContent.");
                    if (day.MarbleSupplyCount > 0 && (context.Content == null ||
                        (double)(day.BloodProgression?.InitialBlood ?? context.Tuning.BloodCapacity) < day.MarbleSupplyCount))
                        throw new ArgumentException($"Day '{day.DayId}' marbleSupply requires GameContent and one starting blood per original marble.");
                    ValidateRuleAttributes(day.Rules);
                    if (day.DailyLoadout != null)
                        foreach (uint id in day.DailyLoadout.UnlockedPegIds)
                        {
                            var device = CampaignStateUtility.Device(context, id);
                            if (device == null || device.PlacementRadius <= 0)
                                throw new ArgumentException($"Day '{day.DayId}' cannot install device {id} with this balance.");
                        }
                    if (day.BoardLayout == null) continue;
                    if (!(physics is IMarbleBoardLayoutPhysics boardPhysics))
                        throw new ArgumentException($"Day '{day.DayId}' requires board layout physics support.");
                    boardPhysics.ValidateBoardLayout(day.BoardLayout);
                }
            }
            catch (ArgumentException validationError) { error = validationError.Message; return false; }

            uint runSeed = randomSeed ?? context.Tuning.RandomSeed;
            int dayIndex = 0;
            ChapterSaveData progress = null;
            if (definition.DeviceUnlocks != null)
            {
                if (saveStore != null && !saveStore.TryLoad(definition.SequenceId, out progress, out error)) return false;
                if (progress == null)
                    progress = new ChapterSaveData
                    {
                        sequenceId = definition.SequenceId, dayId = definition.Days[0].DayId,
                        companyScripBalance = definition.StartingCompanyScrip, runSeed = runSeed, randomState = runSeed
                    };
                dayIndex = definition.IndexOfDay(progress.dayId);
                if (dayIndex < 0)
                { error = $"存档的恢复日期 '{progress.dayId}' 在章节 '{definition.SequenceId}' 中不存在。"; return false; }
                // Version 1 already recorded the final clear. Restore its entitlement without awarding anything again.
                if (progress.version == 1 && progress.recoveryEntry == ChapterSaveData.Completed &&
                    definition.Days[dayIndex].EmployeeQualificationOnClear)
                    progress.formalEmployee = progress.chapterTwoUnlocked = true;
                runSeed = progress.runSeed;
            }

            startingDay = true;
            try
            {
                BeforeDayBoardRestore();
                var firstDay = definition.Days[dayIndex];
                StartSessionCore(physics, progress?.randomState ?? runSeed, firstDay.ProductionFeatures, firstDay.Production,
                    progress?.companyScripBalance ?? definition.StartingCompanyScrip);
                dayPhysics.ResetDayPhysics();
                dayFlow = new DayFlowSystem(this, definition, retryRandom, runSeed, dayIndex, saveStore, progress);
                dayFlow.Start();
                error = null;
                return true;
            }
            finally { startingDay = false; }
        }

        private void ValidateRuleAttributes(System.Collections.Generic.IReadOnlyList<DayRuleDefinition> rules)
        {
            foreach (var rule in rules)
            {
                if (!rule.Attribute.HasValue) continue;
                var effect = rule.Attribute.Value;
                if (context.Content == null || !context.Content.Definition(effect.Attribute).Allows(effect.Operation))
                    throw new ArgumentException($"Day rule '{rule.RuleId}' is incompatible with this balance's {effect.Attribute} attribute.");
            }
        }

        public bool TryCompleteWakeUp(long version, out string error) =>
            TryCompleteDayPhase(DayTransitionReason.WakeUpCompleted, version, out error);

        public bool TryCompleteMorningPrep(string objectiveId, long version) =>
            !insidePhysicsStep && !startingDay && dayFlow != null && dayFlow.TryCompleteMorningPrep(objectiveId, version);

        public bool IsMorningPrepComplete(string objectiveId) => dayFlow != null && dayFlow.IsMorningPrepComplete(objectiveId);

        public bool TryCompleteDaySettlement(long version, out string error) =>
            TryCompleteDayPhase(DayTransitionReason.DaySettlementCompleted, version, out error);

        public bool TryCompleteRest(long version, out string error) =>
            TryCompleteDayPhase(DayTransitionReason.RestCompleted, version, out error);

        public bool TryRetryChapterProgressSave(long version, out string error)
        {
            ThrowIfDisposed();
            if (insidePhysicsStep || startingDay || dayFlow == null)
            { error = "章节尚未就绪。"; return false; }
            return dayFlow.TryRetryProgressSave(version, out error);
        }

        private bool TryCompleteDayPhase(DayTransitionReason reason, long version, out string error)
        {
            ThrowIfDisposed();
            if (insidePhysicsStep || startingDay || dayFlow == null)
            { error = "Day commands require a started campaign at a simulation step boundary."; return false; }
            return dayFlow.TryComplete(reason, version, out error);
        }

        public void PumpDayLifecycle()
        {
            ThrowIfDisposed();
            if (!insidePhysicsStep && !startingDay) dayFlow?.Pump();
        }

        internal void BeforeDayBoardRestore() => DayBoardResetting?.Invoke();
        internal void AfterDayBoardRestore() => DayBoardRestored?.Invoke();

        internal void ClearDailyProduction()
        {
            BeforeDayBoardRestore();
            CampaignStateUtility.ClearDevices(context);
            context.Manager.GetBuffer<TrainingStockData>(context.RoundEntity).Clear();
        }

        internal void PrepareDayProduction(DayDefinition day, bool firstDay, bool resetPhysics = false)
        {
            if (!firstDay) ResetRound(context.Physics, RoundTransitionReason.DayStarted, resetRandom: false);
            if (resetPhysics) ((IMarbleDayPhysics)context.Physics).ResetDayPhysics();
            if (context.Physics is IMarbleBoardLayoutPhysics boardPhysics) boardPhysics.ApplyBoardLayout(day.BoardLayout);
            context.BloodProgression = day.BloodProgression;
            context.OriginalMarbleSupply = MarbleSupplyDefinition.Prepare(day);
            var campaign = context.Campaign;
            campaign.Production = day.Production;
            campaign.RepeatRounds = false;
            campaign.DisabledFeatures = ProductionFeature.All & ~day.ProductionFeatures;
            campaign.TotalScore = 0;
            campaign.LastCompanyScripReward = 0;
            campaign.ShopRefreshCount = 0;
            context.Campaign = campaign;
            context.Manager.GetBuffer<ShopOfferData>(context.RoundEntity).Clear();
            var benefits = context.Manager.GetBuffer<DayBenefitProgress>(context.RoundEntity);
            benefits.Clear();
            foreach (var requirement in day.SuccessRequirements)
                benefits.Add(new DayBenefitProgress { Requirement = requirement });
            var round = context.Round;
            round.TargetScore = day.TargetScore;
            context.Round = round;
            FillBlood();
            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, day.InitialBiomassScrap);
            if (day.DailyLoadout != null) DailyLoadoutSystem.StartDay(context, day.DailyLoadout);
            TrainingStockSystem.StartDay(context, day);
            if (AttributeRuntime.Enabled(context)) AttributeRuntime.Recompute(context, context.PlayerEntity);
        }
    }
}
