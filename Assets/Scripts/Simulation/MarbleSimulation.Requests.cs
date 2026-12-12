using System;
using UnityEngine;

namespace MarblesECS
{
    // The request never exposes an ECS handle or a reference to the owning World.
    public sealed class MarbleSpawnRequest
    {
        internal readonly MarbleShell Shell;
        internal readonly int RoundId;
        internal double LastProgress;
        public int Count { get; }
        public int Spawned { get; internal set; }
        public string Error { get; private set; }
        public bool Completed => Error != null || Spawned == Count;

        internal MarbleSpawnRequest(MarbleShell shell, int count, RoundData round)
        {
            Shell = shell;
            Count = count;
            RoundId = round.RoundId;
            LastProgress = round.Time;
        }

        public void Cancel(string reason)
        {
            if (!Completed) Error = reason ?? "请求已取消。";
        }
    }

    public sealed partial class MarbleSimulation
    {
        private MarbleSpawnRequest extraMarbles;
        internal bool AtBoundary => IsAlive && started && !startingDay && !insidePhysicsStep;
        internal bool CanChangeProduction => AtBoundary && ProductionCommandsAvailable && !context.Round.SettlementComplete;

        internal bool TryEnterDay(long version, string dayId, bool restart, out string error)
        {
            if (!AtBoundary || dayFlow == null) { error = "未进入日期流程。"; return false; }
            if (!dayFlow.TryStartAttempt(version, dayId, restart, out error)) return false;
            CancelMarbleRequest("日期已切换。");
            return true;
        }

        internal bool TryGrantDeviceCatalog(out int granted, out string error)
        {
            granted = 0;
            if (!AtBoundary || dayFlow == null) { error = "未进入日期流程。"; return false; }
            return dayFlow.TryGrantDeviceCatalog(out granted, out error);
        }

        internal bool TrySetRoundScore(long value)
        {
            if (!CanChangeProduction || !context.IsRunning || value < 0 || value > context.Tuning.MaxRoundScore) return false;
            var round = context.Round;
            round.Score = value;
            round.FractionalScore = 0;
            context.Round = round;
            return true;
        }

        internal bool TryRequestMarbles(string typeId, int count, out MarbleSpawnRequest request, out string error)
        {
            request = null;
            if (!CanChangeProduction || context.Round.Phase != (byte)RoundPhase.Playing ||
                !AttributeRuntime.Enabled(context) || dayFlow == null)
            { error = "请在配置了血珠类型的生产发射阶段使用。"; return false; }
            var types = dayFlow.Definition.MarbleTypes;
            if (string.IsNullOrEmpty(typeId) || !types.TryGetValue(typeId, out var shell))
            { error = "未知血珠类型。可用类型 " + string.Join(", ", types.Keys); return false; }
            if (count < 1 || count > context.Tuning.MaxActiveMarbles - context.Round.ActiveMarbleCount)
            { error = $"数量必须为正，当前剩余容量 {context.Tuning.MaxActiveMarbles - context.Round.ActiveMarbleCount}。"; return false; }
            if (extraMarbles != null && !extraMarbles.Completed)
            { error = "上一批血珠仍在生成。"; return false; }
            request = extraMarbles = new MarbleSpawnRequest(shell, count, context.Round);
            error = null;
            return true;
        }

        private void ProcessMarbleRequest(Vector3 position, Quaternion rotation)
        {
            var request = extraMarbles;
            if (request == null) return;
            var round = context.Round;
            if (request.Completed || request.RoundId != round.RoundId || round.Phase != (byte)RoundPhase.Playing)
            { CancelMarbleRequest("发射阶段已结束。"); return; }

            // PhysX rejects overlapping spawns. Try once per step, with bounded waiting at a blocked outlet.
            if (ContentSpawnSystem.TryLaunchExtra(context, request.Shell, position, rotation))
            {
                request.Spawned++;
                request.LastProgress = round.Time;
                if (request.Completed) extraMarbles = null;
            }
            else if (round.Time - request.LastProgress >= 2)
                CancelMarbleRequest("发射口被占用或已达盘面容量。");
        }

        internal void CancelMarbleRequest(string reason)
        {
            extraMarbles?.Cancel(reason);
            extraMarbles = null;
        }

        internal bool TryClearMarbles(out int cleared)
        {
            cleared = 0;
            if (!CanChangeProduction || !context.IsRunning) return false;
            CancelMarbleRequest("已清场。");
            // Consume without settlement or revival. Keep unrelated board effects and the supply cursor.
            using (var balls = context.SnapshotMarbles())
                foreach (var ball in balls.Items)
                {
                    if (AttributeRuntime.Enabled(context)) BallInteractionSystem.Consume(context, ball, false);
                    else context.Manager.SetComponentData(ball, new DespawnState
                        { PendingDespawn = true, Reason = MarbleDespawnReason.Drained });
                    cleared++;
                }
            context.Contacts.Clear();
            DespawnSystem.Execute(context, context.Physics);
            return true;
        }
    }
}
