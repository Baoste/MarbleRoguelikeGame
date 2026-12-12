using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;

namespace MarblesECS.Day
{
    // Explicitly scheduled like the other Simulation systems. Mutable flow authority lives on RoundEntity.
    internal sealed class DayFlowSystem : IDisposable
    {
        private readonly MarbleSimulation simulation;
        private readonly SimulationContext context;
        private readonly DayCampaignDefinition definition;
        private readonly DayRetryRandomPolicy retryRandom;
        private readonly DayFlowContext flow;
        private readonly DayStateMachine machine;
        private readonly ChapterSaveStore saveStore;
        private ChapterSaveData progress;
        private string progressSaveError;
        private long pendingTotalScore;
        private DayCheckpoint checkpoint;
        private int selectedDay;
        private bool processing, faulted;

        private DayRuntimeData State { get => flow.State; set => flow.State = value; }
        internal DayDefinition Current => definition.Days[State.DayIndex];
        internal DayCampaignDefinition Definition => definition;
        private bool Busy => processing || faulted || machine.Busy || progressSaveError != null;
        internal bool AllowsProduction
        {
            get
            {
                if (Busy) return false;
                var state = State;
                return state.Phase == DayPhase.Production && state.Result == DayResult.InProgress;
            }
        }
        internal DayProgressSnapshot Snapshot => new DayProgressSnapshot(State, definition, context.Round.RandomState,
            Busy, progress, machine.ElapsedSeconds);
        internal bool ShopOpen => State.ShopOpen;
        internal bool AllowsShopping => ShopOpen && !Busy;
        internal bool UsesPermissionCatalog => progress != null;
        internal IReadOnlyList<ProductionToolDefinition> ProductionTools => UsesPermissionCatalog
            ? ProductionToolCatalog.Entries : Array.Empty<ProductionToolDefinition>();
        internal string ProgressSaveError => progressSaveError;
        internal bool LoadoutConfirmed => Current.DailyLoadout == null || DailyLoadoutSystem.State(context).Confirmed;

        internal DayFlowSystem(MarbleSimulation simulation, DayCampaignDefinition definition,
            DayRetryRandomPolicy retryRandom, uint runSeed, int dayIndex, ChapterSaveStore saveStore, ChapterSaveData progress)
        {
            this.simulation = simulation;
            context = simulation.Context;
            this.definition = definition;
            this.retryRandom = retryRandom;
            this.saveStore = saveStore;
            this.progress = progress;
            context.Manager.AddComponentData(context.RoundEntity,
                new DayRuntimeData
                {
                    RunSeed = runSeed, DayIndex = dayIndex, CompletedDays = progress?.clears.Length ?? 0
                });
            context.Manager.AddBuffer<MorningPrepProgress>(context.RoundEntity);
            context.Manager.AddBuffer<DayScripReward>(context.RoundEntity);
            context.Manager.AddBuffer<TrainingStockData>(context.RoundEntity);
            if (definition.Days.Any(day => day.DailyLoadout != null)) DailyLoadoutSystem.Initialize(context);
            if (progress != null) DailyLoadoutSystem.ApplyChapterPermissions(context, progress, definition.DeviceUnlocks);
            flow = new DayFlowContext(context, this);
            machine = new DayStateMachine(flow);
        }

        internal void Start() => machine.Start(progress?.recoveryEntry == ChapterSaveData.Completed);

        internal bool TryStartAttempt(long version, string dayId, bool restart, out string error)
        {
            var state = State;
            if (Busy || version != state.Version || state.Status == DayCampaignStatus.NotStarted)
            { error = progressSaveError ?? "日期阶段已改变或正在处理。"; return false; }
            int index = restart ? state.DayIndex : definition.IndexOfDay(dayId);
            if (index < 0) { error = $"没有配置日期 {dayId}。"; return false; }
            bool retry = restart && checkpoint != null && state.Status == DayCampaignStatus.Active;
            // Reject failed disk writes before sending exit notifications or touching the board.
            if (UsesPermissionCatalog)
            {
                uint random = retry ? state.AttemptStartRandomState : context.Round.RandomState;
                if (!TryCommitProgress(progress.WithMorning(definition.Days[index].DayId, random), out error)) return false;
            }
            selectedDay = index;
            if (!machine.StartAttempt(retry)) { error = "日期切换被拒绝。"; return false; }
            error = null;
            return true;
        }

        // Called only by the FSM at commit, after all exit actions have drained.
        internal void PrepareSelectedDay(ref DayRuntimeData state)
        {
            flow.Rules.ClearAttempt(Snapshot);
            flow.Rules.RemoveSource(definition.SequenceId, DayRuleScope.Campaign);
            flow.Events.ClearAttempt();
            simulation.ClearDailyProduction();
            simulation.PrepareDayProduction(definition.Days[selectedDay], false, resetPhysics: true);
            state.DayIndex = selectedDay;
        }

        internal bool TryGrantDeviceCatalog(out int granted, out string error)
        {
            granted = 0;
            if (!UsesPermissionCatalog || Busy)
            { error = progressSaveError ?? "尚未启用章节装置目录或日期阶段正在处理。"; return false; }
            var ids = definition.DeviceUnlocks.Entries.Where(item => item.Method != DeviceUnlockMethod.Initial &&
                !DailyLoadoutSystem.HasPermanentPermission(context, item.DeviceId))
                .Select(item => item.DeviceId).ToArray();
            if (ids.Length != 0)
            {
                if (!TryCommitProgress(progress.WithDeviceGrants(ids), out error)) return false;
                DailyLoadoutSystem.ApplyChapterPermissions(context, progress, definition.DeviceUnlocks);
                granted = ids.Length;
            }
            error = null;
            return true;
        }

        internal void RestoreCompletedChapter()
        {
            var state = State;
            simulation.PrepareDayProduction(Current, true);
            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, 0);
            context.Manager.GetBuffer<TrainingStockData>(context.RoundEntity).Clear();
            context.RoundFlow.RestoreCompletedChapter();
            state.DayId = new FixedString128Bytes(Current.DayId);
            state.Result = DayResult.Succeeded;
            state.SettlementCommitted = true;
            State = state;
            simulation.AfterDayBoardRestore();
        }

        internal string WakeUpBlocker
        {
            get
            {
                var state = State;
                if (state.ShopOpen) return "Close the shop before using the marble machine.";
                if (state.MorningPrepRemaining != 0) return "Finish Morning Prep before using the marble machine.";
                return LoadoutConfirmed ? null : "Confirm today's device loadout before using the marble machine.";
            }
        }

        internal bool TryComplete(DayTransitionReason reason, long version, out string error)
        {
            var state = State;
            if (state.Version != version) { error = "The Day phase version is stale."; return false; }
            if (Busy) { error = "The Day lifecycle is still processing."; return false; }
            if (!machine.TryComplete(reason))
            {
                error = reason == DayTransitionReason.WakeUpCompleted && state.Phase == DayPhase.WakeUp ? WakeUpBlocker : null;
                error ??= $"Day '{state.DayId}' attempt {state.Attempt}: {reason} is invalid in {state.Status}/{state.Phase}.";
                return false;
            }
            error = null;
            return true;
        }

        internal bool TryCompleteMorningPrep(string objectiveId, long version)
        {
            var state = State;
            if (state.Status != DayCampaignStatus.Active || state.Phase != DayPhase.WakeUp ||
                state.Version != version || state.MorningPrepRemaining == 0 || Busy) return false;
            var objectives = context.Manager.GetBuffer<MorningPrepProgress>(context.RoundEntity);
            for (int i = 0; i < Current.MorningPrep.Count; i++)
            {
                if (Current.MorningPrep[i].ObjectiveId != objectiveId) continue;
                var objective = objectives[i];
                if (objective.Completed) return false;
                objective.Completed = true;
                objectives[i] = objective;
                state.MorningPrepRemaining--;
                State = state;
                return true;
            }
            return false;
        }

        internal bool IsMorningPrepComplete(string objectiveId)
        {
            var objectives = context.Manager.GetBuffer<MorningPrepProgress>(context.RoundEntity);
            foreach (var item in objectives)
                if (item.Completed && item.ObjectiveId.ToString() == objectiveId) return true;
            return false;
        }

        internal bool TryOpenShop(long version)
        {
            var state = State;
            if (state.Version != version || state.Status != DayCampaignStatus.Active || state.Phase != DayPhase.WakeUp ||
                state.ShopOpen || Busy || Current.DailyLoadout == null) return false;
            if (Current.RequireMorningPrepBeforeLoadout && state.MorningPrepRemaining > 0) return false;

            if (!UsesPermissionCatalog && !state.ShopStockReady)
            {
                CampaignShopSystem.Generate(context, Current.DailyLoadout);
                state.ShopStockReady = true;
            }
            state.ShopOpen = true;
            State = state;
            flow.Publish(DayTrigger.ShopEntered);
            Pump();
            return true;
        }

        internal DevicePermissionSnapshot[] GetPermissionCatalog() => UsesPermissionCatalog
            ? CampaignShopSystem.GetPermissionCatalog(context, definition, Current) : Array.Empty<DevicePermissionSnapshot>();

        internal bool TryBuyDevicePermission(long version, uint deviceId, out string error)
        {
            if (Current.Production.UsesTrainingStock)
            { error = "实训期间暂停采购。"; return false; }
            if (!UsesPermissionCatalog || !CanEditLoadout(version))
            { error = "请在晨间终端打开装置目录后购买。"; return false; }
            if (!CampaignShopSystem.TryPlanPermissionPurchase(context, definition, Current, deviceId,
                progress.companyScripBalance, out var unlock, out error)) return false;

            var updated = progress.WithPurchase(deviceId, unlock.CompanyScripPrice);
            if (!TryCommitProgress(updated, out error)) return false;
            DailyLoadoutSystem.ApplyChapterPermissions(context, progress, definition.DeviceUnlocks);
            CampaignWalletSystem.Set(context, GameCurrency.CompanyScrip, progress.companyScripBalance);
            return true;
        }

        internal bool IsProductionToolUnlocked(string toolId) =>
            progress != null && Array.IndexOf(progress.unlockedProductionToolIds, toolId) >= 0;

        internal bool TryBuyProductionTool(long version, string toolId, out string error)
        {
            if (!UsesPermissionCatalog || !CanEditLoadout(version))
            { error = "请在晨间终端购买生产工具。"; return false; }
            var tool = ProductionTools.FirstOrDefault(item => item.ToolId == toolId);
            if (tool == null) { error = "该工具不在目录中。"; return false; }
            if (IsProductionToolUnlocked(toolId)) { error = "该工具已解锁。"; return false; }
            if (progress.companyScripBalance < tool.UnlockCost) { error = "工票不足。"; return false; }

            var updated = progress.WithProductionToolPurchase(toolId, tool.UnlockCost);
            if (!TryCommitProgress(updated, out error)) return false;
            CampaignWalletSystem.Set(context, GameCurrency.CompanyScrip, progress.companyScripBalance);
            return true;
        }

        private bool TryCommitProgress(ChapterSaveData updated, out string error)
        {
            if (saveStore != null && !saveStore.TryCommit(progress, updated, out error)) return false;
            progress = updated;
            error = null;
            return true;
        }

        internal bool TryTogglePeg(long version, uint id) =>
            CanEditLoadout(version) && !Current.Production.UsesTrainingStock &&
            DailyLoadoutSystem.Toggle(context, Current.DailyLoadout, id);

        internal bool TryConfirmLoadout(long version) =>
            CanEditLoadout(version) && DailyLoadoutSystem.Confirm(context, Current.DailyLoadout);

        private bool CanEditLoadout(long version) => AllowsShopping && Current.DailyLoadout != null && State.Version == version;

        internal bool TryCloseShop(long version)
        {
            var state = State;
            if (state.Version != version || !state.ShopOpen) return false;
            state.ShopOpen = false;
            State = state;
            return true;
        }

        internal void ObserveRound(RoundData before, RoundData after, long previousTotalScore, bool stepped, bool cashout = false)
        {
            processing = true;
            try { RecordRound(before, after, previousTotalScore, stepped, cashout); }
            catch { faulted = true; throw; }
            finally { processing = false; }
            if (after.SettlementComplete || flow.Events.IsBusy) machine.Pump();
        }

        private void RecordRound(RoundData before, RoundData after, long previousTotalScore, bool stepped, bool cashout)
        {
            var state = State;
            if (state.Phase != DayPhase.Production || state.Result != DayResult.InProgress) return;
            if (stepped)
            {
                state.ProductionTicks = checked(state.ProductionTicks + 1);
                State = state;
                flow.Rules.Expire(state.ProductionTicks);
            }

            var phase = (RoundPhase)after.Phase;
            if (before.Phase == (byte)RoundPhase.Playing && (cashout ||
                phase == RoundPhase.Draining || (stepped && after.SettlementComplete)))
                flow.Publish(DayTrigger.DrainingEntered, RoundPhase.Draining);

            if (after.SettlementComplete && (!before.SettlementComplete || before.RoundId != after.RoundId))
            {
                if (phase == RoundPhase.Won && UsesPermissionCatalog && !TryCommitClear())
                {
                    // The board has drained. Keep its final score and RNG, and defer publication of the win.
                    pendingTotalScore = context.Campaign.TotalScore;
                    SetRoundSettlement(false, previousTotalScore);
                    return;
                }
                ReportRoundSettlement(phase);
            }
            else if (before.Phase != after.Phase)
            {
                if (phase == RoundPhase.Build) flow.Publish(DayTrigger.BuildEntered);
                if (phase == RoundPhase.Playing) flow.Publish(DayTrigger.PlayingEntered);
            }
        }

        private bool TryCommitClear()
        {
            var day = Current;
            long previousBalance = progress.companyScripBalance;

            var state = State;
            var nextDay = definition.Days.Skip(state.DayIndex + 1)
                .FirstOrDefault(candidate => !progress.clears.Any(clear => clear.dayId == candidate.DayId));
            var fixedUnlocks = definition.DeviceUnlocks.Entries
                .Where(unlock => unlock.Method == DeviceUnlockMethod.DayClear && unlock.DayId == day.DayId)
                .Select(unlock => unlock.DeviceId);
            var updated = progress.WithClear(day, nextDay, context.Round.RandomState, fixedUnlocks);
            if (!TryCommitProgress(updated, out progressSaveError)) return false;

            DailyLoadoutSystem.ApplyChapterPermissions(context, progress, definition.DeviceUnlocks);
            CampaignWalletSystem.ApplyClearScrip(context, progress.companyScripBalance,
                progress.companyScripBalance - previousBalance);
            state.CompletedDays = progress.clears.Length;
            State = state;
            return true;
        }

        internal bool TryRetryProgressSave(long version, out string error)
        {
            if (progressSaveError == null || State.Version != version || processing || faulted)
            { error = "没有可重试的章节进度保存。"; return false; }

            processing = true;
            try
            {
                if (!TryCommitClear()) { error = progressSaveError; return false; }
                SetRoundSettlement(true, pendingTotalScore);
                ReportRoundSettlement(RoundPhase.Won);
            }
            catch { faulted = true; throw; }
            finally { processing = false; }
            machine.Pump();
            error = null;
            return true;
        }

        private void SetRoundSettlement(bool complete, long totalScore)
        {
            context.RoundFlow.SetProgressSaved(complete);
            var campaign = context.Campaign;
            campaign.TotalScore = totalScore;
            context.Campaign = campaign;
        }

        private void ReportRoundSettlement(RoundPhase phase)
        {
            var state = State;
            state.SettledRounds++;
            State = state;
            flow.Publish(DayTrigger.RoundSettled);
            if (phase == RoundPhase.Build) flow.Publish(DayTrigger.BuildEntered);
            else ReportProductionResult(phase);
        }

        private void ReportProductionResult(RoundPhase phase)
        {
            if (phase != RoundPhase.Won && phase != RoundPhase.Lost)
                throw new InvalidOperationException($"Unexpected terminal production phase {phase}.");
            var state = State;
            bool succeeded = phase == RoundPhase.Won;
            state.Result = succeeded ? DayResult.Succeeded : DayResult.Failed;
            State = state;
            flow.Publish(succeeded ? DayTrigger.ProductionSucceeded : DayTrigger.ProductionFailed);
        }

        internal void Pump()
        {
            if (!processing && !faulted && machine.Busy) machine.Pump();
        }

        internal void StartProduction()
        {
            var state = State;
            state.Result = DayResult.InProgress;
            if (Current.DailyLoadout != null) state.AttemptStartRandomState = context.Round.RandomState;
            State = state;
        }

        internal void SettleDay()
        {
            if (!UsesPermissionCatalog)
                CampaignWalletSystem.AwardClearScrip(context, State.DayId, Current.ClearCompanyScripReward);
            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, 0);
            if (Current.DailyLoadout != null) DailyLoadoutSystem.ClearRunPermissions(context);
            if (context.Campaign.Production.ClearDevicesOnDaySettlement) simulation.ClearDailyProduction();
        }

        internal bool IsLastDay => UsesPermissionCatalog ? progress.recoveryEntry == ChapterSaveData.Completed :
            State.DayIndex + 1 == definition.Days.Count;

        internal void EndDay(ref DayRuntimeData state, bool completed)
        {
            flow.Rules.ClearAttempt(Snapshot);
            if (!context.Campaign.Production.ClearDevicesOnDaySettlement)
                DevicePlacementSystem.ReturnAllToInventory(context);
            if (!UsesPermissionCatalog) state.CompletedDays++;
            if (completed)
            {
                flow.Rules.RemoveSource(definition.SequenceId, DayRuleScope.Campaign);
                flow.Events.ClearAttempt();
                checkpoint = null;
            }
            else
            {
                state.DayIndex = UsesPermissionCatalog ? definition.IndexOfDay(progress.dayId) : state.DayIndex + 1;
                // Board reset observers still see the previous day until preparation succeeds.
                simulation.BeforeDayBoardRestore();
                simulation.PrepareDayProduction(definition.Days[state.DayIndex], false);
            }
        }

        internal void BeginAttempt(DayTransitionReason reason)
        {
            var state = State;
            bool first = reason == DayTransitionReason.CampaignStarted;
            bool retry = reason is DayTransitionReason.ProductionFailed or DayTransitionReason.DayRestarted;
            var day = definition.Days[state.DayIndex];
            if (first) simulation.PrepareDayProduction(day, true);
            if (!retry) state.DayId = new FixedString128Bytes(day.DayId);

            bool keepStock = retry && day.DailyLoadout != null && state.ShopStockReady;
            state.Attempt = retry ? checked(state.Attempt + 1) : 1;
            InitializeWakeUp(ref state, day);
            state.ShopStockReady = keepStock;
            State = state;

            if (retry) flow.Rules.Restore(checkpoint.Rules, definition.CampaignRules, Snapshot);
            else
            {
                flow.Events.SetDay(day);
                if (first || reason == DayTransitionReason.DaySelected)
                    flow.Rules.Install(definition.CampaignRules, DayRuleScope.Campaign, Snapshot);
                checkpoint = new DayCheckpoint(context, flow.Rules.Capture(), preserveMorningProgress: day.DailyLoadout != null);
            }
            simulation.AfterDayBoardRestore();
            flow.Rules.Install(day.Rules, DayRuleScope.Day, Snapshot);
        }

        internal void RestoreCheckpoint()
        {
            var state = State;
            bool dailyLoadout = Current.DailyLoadout != null;
            uint baselineRandom = dailyLoadout ? state.AttemptStartRandomState : checkpoint.RandomState;
            uint random = baselineRandom;
            try
            {
                if (retryRandom != null) random = retryRandom(new DayRetryRandomContext(Snapshot, baselineRandom));
            }
            catch (Exception error)
            {
                Debug.LogError($"Day '{state.DayId}' retry random policy failed. Restoring checkpoint RNG: {error}");
            }
            checkpoint.Restore(context, random, () =>
            {
                flow.Rules.ClearAttempt(Snapshot);
                flow.Rules.RemoveSource(definition.SequenceId, DayRuleScope.Campaign);
                flow.Events.ClearAttempt();
                simulation.BeforeDayBoardRestore();
            });
        }

        private void InitializeWakeUp(ref DayRuntimeData state, DayDefinition day)
        {
            state.Result = DayResult.Pending;
            state.SettlementCommitted = false;
            state.ShopOpen = state.ShopStockReady = false;
            state.SettledRounds = 0;
            state.ProductionTicks = 0;
            state.AttemptStartRandomState = context.Round.RandomState;
            var objectives = context.Manager.GetBuffer<MorningPrepProgress>(context.RoundEntity);
            objectives.Clear();
            state.MorningPrepRemaining = 0;
            if (day.SkipMorningPrep)
            {
                if (day.DailyLoadout != null && !DailyLoadoutSystem.State(context).Confirmed)
                    DailyLoadoutSystem.Confirm(context, day.DailyLoadout);
                return;
            }

            foreach (var objective in day.MorningPrep)
            {
                bool completed = state.Attempt > 1 && objective.Interaction == MorningPrepInteraction.ReadNote;
                objectives.Add(new MorningPrepProgress
                {
                    ObjectiveId = new FixedString128Bytes(objective.ObjectiveId),
                    Completed = completed
                });
                if (!completed) state.MorningPrepRemaining++;
            }
        }

        public void Dispose()
        {
            flow.Events.Dispose();
            flow.Rules.Dispose();
            checkpoint = null;
        }
    }
}
