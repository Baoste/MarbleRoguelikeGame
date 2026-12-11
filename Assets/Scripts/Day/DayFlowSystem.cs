using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;

namespace MarblesECS
{
    // Explicitly scheduled like the other Simulation systems. Mutable flow authority lives on RoundEntity.
    internal sealed class DayFlowSystem : IDisposable
    {
        private readonly MarbleSimulation simulation;
        private readonly SimulationContext context;
        private readonly DayCampaignDefinition definition;
        private readonly DayRetryRandomPolicy retryRandom;
        private readonly DayRuleSystem rules;
        private readonly DayEventSystem events;
        private readonly ChapterSaveStore saveStore;
        private ChapterSaveData progress;
        private string progressSaveError;
        private long pendingTotalScore;
        private DayCheckpoint checkpoint;
        private DayTransitionReason transition, outcome;
        private long occurrence;
        private bool processing, faulted;

        private DayRuntimeData State
        {
            get => context.Manager.GetComponentData<DayRuntimeData>(context.RoundEntity);
            set => context.Manager.SetComponentData(context.RoundEntity, value);
        }

        internal DayDefinition Current => definition.Days[State.DayIndex];
        private bool Busy => processing || faulted || events.IsBusy || progressSaveError != null ||
            transition != DayTransitionReason.None || outcome != DayTransitionReason.None;
        internal bool AllowsProduction
        {
            get
            {
                if (Busy) return false;
                var state = State;
                return state.Phase == DayPhase.Production && state.Result == DayResult.InProgress;
            }
        }
        internal DayProgressSnapshot Snapshot => new DayProgressSnapshot(State, definition.Days.Count, context.Round.RandomState, Busy, progress);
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
                    SequenceId = new FixedString128Bytes(definition.SequenceId), RunSeed = runSeed,
                    DayIndex = dayIndex, CompletedDays = progress?.clears.Length ?? 0
                });
            context.Manager.AddBuffer<MorningPrepProgress>(context.RoundEntity);
            context.Manager.AddBuffer<DayScripReward>(context.RoundEntity);
            context.Manager.AddBuffer<TrainingStockData>(context.RoundEntity);
            if (definition.Days.Any(day => day.DailyLoadout != null)) DailyLoadoutSystem.Initialize(context);
            if (progress != null) DailyLoadoutSystem.ApplyChapterPermissions(context, progress, definition.DeviceUnlocks);
            rules = new DayRuleSystem(context);
            events = new DayEventSystem(context, rules);
        }

        internal void Start()
        {
            if (progress?.recoveryEntry == ChapterSaveData.Completed)
            {
                RestoreCompletedChapter();
                return;
            }
            transition = DayTransitionReason.CampaignStarted;
            Pump();
        }

        private void RestoreCompletedChapter()
        {
            var state = State;
            simulation.PrepareDayProduction(Current, true);
            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, 0);
            context.Manager.GetBuffer<TrainingStockData>(context.RoundEntity).Clear();
            var round = context.Round;
            round.Phase = (byte)RoundPhase.Won;
            round.SettlementComplete = true;
            context.Round = round;
            state.Status = DayCampaignStatus.Completed;
            state.DayId = new FixedString128Bytes(Current.DayId);
            state.Phase = DayPhase.Rest;
            state.Result = DayResult.Succeeded;
            state.SettlementCommitted = true;
            state.LastTransition = DayTransitionReason.CampaignCompleted;
            state.Version = 1;
            State = state;
            simulation.AfterDayBoardRestore();
        }

        internal bool TryComplete(DayTransitionReason reason, long version, out string error)
        {
            var state = State;
            if (state.Version != version) { error = "The Day phase version is stale."; return false; }
            if (Busy) { error = "The Day lifecycle is still processing."; return false; }
            if (reason == DayTransitionReason.WakeUpCompleted && state.ShopOpen)
            { error = "Close the shop before using the marble machine."; return false; }
            if (reason == DayTransitionReason.WakeUpCompleted && state.Phase == DayPhase.WakeUp && state.MorningPrepRemaining != 0)
            { error = "Finish Morning Prep before using the marble machine."; return false; }
            if (reason == DayTransitionReason.WakeUpCompleted && !LoadoutConfirmed)
            { error = "Confirm today's device loadout before using the marble machine."; return false; }
            if (!DayStateMachine.CanTransition(state, reason))
            {
                error = $"Day '{state.DayId}' attempt {state.Attempt}: {reason} is invalid in {state.Status}/{state.Phase}.";
                return false;
            }
            QueueTransition(reason);
            Pump();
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
            Publish(DayTrigger.ShopEntered);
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
            Pump();
        }

        private void RecordRound(RoundData before, RoundData after, long previousTotalScore, bool stepped, bool cashout)
        {
            var state = State;
            if (state.Phase != DayPhase.Production || state.Result != DayResult.InProgress) return;
            if (stepped)
            {
                state.ProductionTicks = checked(state.ProductionTicks + 1);
                State = state;
                rules.Expire(state.ProductionTicks);
            }

            var phase = (RoundPhase)after.Phase;
            if (before.Phase == (byte)RoundPhase.Playing && (cashout ||
                phase == RoundPhase.Draining || (stepped && after.SettlementComplete)))
                Publish(DayTrigger.DrainingEntered, RoundPhase.Draining);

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
                if (phase == RoundPhase.Build) Publish(DayTrigger.BuildEntered);
                if (phase == RoundPhase.Playing) Publish(DayTrigger.PlayingEntered);
            }
        }

        private bool TryCommitClear()
        {
            var day = Current;
            if (progress.clears.Any(clear => clear.dayId == day.DayId)) return true;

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
                progress.clears[progress.clears.Length - 1].companyScripAwarded);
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
            Pump();
            error = null;
            return true;
        }

        private void SetRoundSettlement(bool complete, long totalScore)
        {
            var round = context.Round;
            round.SettlementComplete = complete;
            round.Phase = (byte)(complete ? RoundPhase.Won : RoundPhase.Draining);
            context.Round = round;
            var campaign = context.Campaign;
            campaign.TotalScore = totalScore;
            context.Campaign = campaign;
        }

        private void ReportRoundSettlement(RoundPhase phase)
        {
            var state = State;
            state.SettledRounds++;
            State = state;
            Publish(DayTrigger.RoundSettled);
            if (phase == RoundPhase.Build) Publish(DayTrigger.BuildEntered);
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
            outcome = succeeded ? DayTransitionReason.ProductionSucceeded : DayTransitionReason.ProductionFailed;
            Publish(succeeded ? DayTrigger.ProductionSucceeded : DayTrigger.ProductionFailed);
        }

        internal void Pump()
        {
            if (processing || faulted ||
                (!events.IsBusy && transition == DayTransitionReason.None && outcome == DayTransitionReason.None)) return;
            processing = true;
            try
            {
                while (true)
                {
                    if (!events.Drain()) return;
                    if (transition != DayTransitionReason.None)
                    {
                        var reason = transition;
                        transition = DayTransitionReason.None;
                        Commit(reason);
                    }
                    else if (outcome != DayTransitionReason.None)
                    {
                        var reason = outcome;
                        outcome = DayTransitionReason.None;
                        QueueTransition(reason);
                    }
                    else if (State.Phase == DayPhase.WakeUp && Current.SkipMorningPrep && LoadoutConfirmed)
                        QueueTransition(DayTransitionReason.WakeUpCompleted);
                    else return;
                }
            }
            catch { faulted = true; throw; }
            finally { processing = false; }
        }

        private void QueueTransition(DayTransitionReason reason)
        {
            transition = reason;
            Publish(DayStateMachine.Exited(State.Phase));
            if (reason == DayTransitionReason.RestCompleted) Publish(DayTrigger.DayCompleted);
        }

        private void Commit(DayTransitionReason reason)
        {
            var state = State;
            if (!DayStateMachine.CanTransition(state, reason))
                throw new InvalidOperationException($"Invalid Day transition {reason} from {state.Status}/{state.Phase}.");

            state.PreviousPhase = state.Phase;
            state.LastTransition = reason;
            state.Version = checked(state.Version + 1);
            if (reason != DayTransitionReason.CampaignStarted && reason != DayTransitionReason.ProductionFailed)
            {
                rules.RemoveSource(Current.DayId, DayRuleScope.Phase);
                if (state.Phase == DayPhase.Production) rules.RemoveSource(Current.DayId, DayRuleScope.Temporary);
            }

            switch (reason)
            {
                case DayTransitionReason.CampaignStarted:
                    state.Status = DayCampaignStatus.Active;
                    EnterNewDay(state, true);
                    break;
                case DayTransitionReason.WakeUpCompleted:
                    state.Phase = DayPhase.Production;
                    state.Result = DayResult.InProgress;
                    if (Current.DailyLoadout != null) state.AttemptStartRandomState = context.Round.RandomState;
                    State = state;
                    rules.Install(Current.Rules, DayRuleScope.Temporary, Snapshot);
                    EnterPhase();
                    Publish(DayTrigger.BuildEntered);
                    break;
                case DayTransitionReason.ProductionSucceeded:
                    state.Phase = DayPhase.DaySettlement;
                    State = state;
                    if (!UsesPermissionCatalog)
                        CampaignWalletSystem.AwardClearScrip(context, state.DayId, Current.ClearCompanyScripReward);
                    CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, 0);
                    if (Current.DailyLoadout != null) DailyLoadoutSystem.ClearRunPermissions(context);
                    if (context.Campaign.Production.ClearDevicesOnDaySettlement)
                        simulation.ClearDailyProduction();
                    EnterPhase();
                    break;
                case DayTransitionReason.ProductionFailed:
                    RetryCurrentDay(state);
                    break;
                case DayTransitionReason.DaySettlementCompleted:
                    state.SettlementCommitted = true;
                    state.Phase = DayPhase.Rest;
                    State = state;
                    EnterPhase();
                    break;
                case DayTransitionReason.RestCompleted:
                    rules.ClearAttempt(Snapshot);
                    if (!context.Campaign.Production.ClearDevicesOnDaySettlement)
                        DevicePlacementSystem.ReturnAllToInventory(context);
                    if (!UsesPermissionCatalog) state.CompletedDays++;
                    if (UsesPermissionCatalog ? progress.recoveryEntry == ChapterSaveData.Completed : state.CompletedDays == definition.Days.Count)
                    {
                        rules.RemoveSource(definition.SequenceId, DayRuleScope.Campaign);
                        events.ClearAttempt();
                        checkpoint = null;
                        state.Status = DayCampaignStatus.Completed;
                        state.LastTransition = DayTransitionReason.CampaignCompleted;
                        State = state;
                    }
                    else
                    {
                        state.DayIndex = UsesPermissionCatalog ? definition.IndexOfDay(progress.dayId) : state.DayIndex + 1;
                        EnterNewDay(state, false);
                    }
                    break;
            }
        }

        private void EnterNewDay(DayRuntimeData state, bool first)
        {
            var day = definition.Days[state.DayIndex];
            if (!first) simulation.BeforeDayBoardRestore();
            simulation.PrepareDayProduction(day, first);
            state.DayId = new FixedString128Bytes(day.DayId);
            state.Attempt = 1;
            InitializeWakeUp(ref state, day);
            State = state;
            events.SetDay(day);
            if (first) rules.Install(definition.CampaignRules, DayRuleScope.Campaign, Snapshot);
            checkpoint = new DayCheckpoint(context, rules.Capture(), preserveMorningProgress: day.DailyLoadout != null);
            simulation.AfterDayBoardRestore();
            rules.Install(day.Rules, DayRuleScope.Day, Snapshot);
            EnterPhase();
        }

        private void RetryCurrentDay(DayRuntimeData state)
        {
            bool dailyLoadout = Current.DailyLoadout != null;
            bool keepStock = dailyLoadout && state.ShopStockReady;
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
                rules.ClearAttempt(Snapshot);
                rules.RemoveSource(definition.SequenceId, DayRuleScope.Campaign);
                events.ClearAttempt();
                simulation.BeforeDayBoardRestore();
            });
            state.Attempt = checked(state.Attempt + 1);
            InitializeWakeUp(ref state, Current);
            state.ShopStockReady = keepStock;
            State = state;
            rules.Restore(checkpoint.Rules, definition.CampaignRules, Snapshot);
            simulation.AfterDayBoardRestore();
            rules.Install(Current.Rules, DayRuleScope.Day, Snapshot);
            rules.Install(Current.Rules, DayRuleScope.Phase, Snapshot);
            Publish(DayTrigger.DayRetried);
            Publish(DayTrigger.WakeUpEntered);
        }

        private void InitializeWakeUp(ref DayRuntimeData state, DayDefinition day)
        {
            state.Phase = DayPhase.WakeUp;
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

        private void EnterPhase()
        {
            rules.Install(Current.Rules, DayRuleScope.Phase, Snapshot);
            Publish(DayStateMachine.Entered(State.Phase));
        }

        private void Publish(DayTrigger trigger, RoundPhase? phase = null)
        {
            var round = context.Round;
            events.Publish(new DayLifecycleNotice(Snapshot, trigger, checked(++occurrence), phase ?? (RoundPhase)round.Phase, round.RoundId));
        }

        public void Dispose()
        {
            events.Dispose();
            rules.Dispose();
            checkpoint = null;
        }
    }
}
