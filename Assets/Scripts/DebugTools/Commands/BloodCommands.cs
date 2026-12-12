using System;
using UnityEngine;

namespace MarblesECS.DebugTools
{
    internal static class BloodCommands
    {
        internal static void Register()
        {
            DebugBootstrap.Add("blood.set", "设置生产血量，不超过当前容量", (Action<float>)Set);
            DebugBootstrap.Add("blood.infinite", "免除发射血耗，保留原珠配额", (Action<bool>)Infinite);
        }

        private static void Set(float value)
        {
            if (!MarbleRules.IsFinite(value) || value < 0) { Debug.LogWarning("血量需为非负有限数值。"); return; }
            DebugBootstrap.Submit("blood.set", game =>
            {
                if (!game.TrySetBlood(value))
                    throw new InvalidOperationException($"请在未结算的生产回合设置 0 到 {game.Snapshot.BloodCapacity} 的血量。");
                return $"当前血量 {game.Snapshot.Blood:g}。";
            });
        }

        private static void Infinite(bool enabled) => DebugBootstrap.Submit("blood.infinite", game =>
        {
            if (!game.TrySetFreeShots(enabled)) throw new InvalidOperationException("请等待当前日期阶段处理结束。");
            if (enabled) DebugBootstrap.TrackOptions(game);
            return $"免血耗 {enabled}。原珠配额保持不变。";
        });
    }
}
