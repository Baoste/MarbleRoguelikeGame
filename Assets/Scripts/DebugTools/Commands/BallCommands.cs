using System;
using UnityEngine;

namespace MarblesECS.DebugTools
{
    internal static class BallCommands
    {
        internal static void Register()
        {
            DebugBootstrap.Add("ball.spawn", "从发射口生成指定类型和数量的额外血珠", (Action<string, int>)Spawn);
            DebugBootstrap.Add("ball.clear", "取消待生成批次，清除盘面血珠，不结算或返血", (Action)Clear);
        }

        private static void Spawn(string typeId, int count)
        {
            if (count < 1 || string.IsNullOrWhiteSpace(typeId))
            { Debug.LogWarning("请输入血珠类型和正整数数量。"); return; }
            MarbleSpawnRequest request = null;
            DebugBootstrap.Submit("ball.spawn", game =>
            {
                if (request == null && !game.TryRequestMarbles(typeId, count, out request, out string error))
                    throw new InvalidOperationException(error);
                if (!request.Completed && (game.Paused || game.Snapshot.Phase != RoundPhase.Playing ||
                    !game.ProductionCommandsAvailable)) request.Cancel("生产已暂停或发射阶段已结束。");
                if (!request.Completed) return null;
                string report = $"{typeId} 已生成 {request.Spawned}/{count}。";
                if (request.Error != null) throw new InvalidOperationException(report + request.Error);
                return report;
            }, () => request?.Cancel("请求已取消。"));
        }

        private static void Clear() => DebugBootstrap.Submit("ball.clear", game =>
            game.TryClearMarbles(out int cleared) ? $"已清除 {cleared} 颗血珠。" :
            throw new InvalidOperationException("仅在发射或排空阶段可用。"));
    }
}
