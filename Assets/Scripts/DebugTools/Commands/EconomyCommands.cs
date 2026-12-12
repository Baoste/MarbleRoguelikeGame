using System;
using UnityEngine;

namespace MarblesECS.DebugTools
{
    internal static class EconomyCommands
    {
        internal static void Register()
        {
            DebugBootstrap.Add("economy.residue.add", "增加局内血肉残料", (Action<long>)Add);
            DebugBootstrap.Add("economy.score.set", "设置当前生产回合分数", (Action<long>)Set);
        }

        private static void Add(long amount)
        {
            if (amount <= 0) { Debug.LogWarning("残料数量必须为正整数。"); return; }
            DebugBootstrap.Submit("economy.residue.add", game =>
                game.TryCreditScrap(amount, out long credited) ? $"实际增加 {credited}，余额 {game.Session.BiomassScrapBalance}。" :
                throw new InvalidOperationException("请在生产阶段使用。"));
        }

        private static void Set(long score)
        {
            if (score < 0) { Debug.LogWarning("分数不能为负数。"); return; }
            DebugBootstrap.Submit("economy.score.set", game =>
                game.TrySetRoundScore(score) ? $"当前回合分数 {game.Snapshot.Score}。" :
                throw new InvalidOperationException($"请在发射或排空阶段设置 0 到 {game.Tuning.MaxRoundScore} 的分数。"));
        }
    }
}
