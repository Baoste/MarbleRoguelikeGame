using UnityEngine;

namespace MarblesECS.DebugTools
{
    internal static class GameCommands
    {
        private static float? previousSpeed;

        internal static void Register()
        {
            DebugBootstrap.Add("game.speed", "设置游戏速度，0.1 到 4，1 为正常速度", (System.Action<float>)Speed);
            DebugBootstrap.Add("game.state", "查看日期、回合、最近转换和模拟状态", (System.Action)State);
        }

        private static void Speed(float factor)
        {
            if (!MarbleRules.IsFinite(factor) || factor < .1f || factor > 4)
            { Debug.LogWarning("game.speed 需要 0.1 到 4 的有限数值。"); return; }
            previousSpeed ??= Time.timeScale;
            Time.timeScale = factor;
            Debug.Log($"游戏速度 {Time.timeScale:g}x。");
        }

        internal static void RestoreSpeed()
        {
            if (previousSpeed.HasValue) Time.timeScale = previousSpeed.Value;
            previousSpeed = null;
        }

        private static void State()
        {
            var game = DebugBootstrap.Current();
            if (!game) return;
            var d = game.Day;
            var r = game.Snapshot;
            Debug.Log($"日期 {d.DayId} {d.Status}/{d.Phase} ({d.LastTransition})，尝试 {d.Attempt}，版本 {d.Version}，等待 {d.LifecyclePending}\n" +
                $"回合 {r.RoundId} {r.Phase} ({r.LastTransition})，Tick {r.Tick}，血量 {r.Blood:g}/{r.BloodCapacity:g}，分数 {r.Score}/{r.TargetScore}\n" +
                $"速度 {Time.timeScale:g}x，暂停 {game.Paused}，需要重启 {game.RequiresRestart}。" + game.ChapterProgressSaveError);
        }
    }
}
