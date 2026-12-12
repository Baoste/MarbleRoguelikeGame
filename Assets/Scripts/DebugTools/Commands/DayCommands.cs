using System;
using System.Linq;
using UnityEngine;

namespace MarblesECS.DebugTools
{
    internal static class DayCommands
    {
        internal static void Register()
        {
            DebugBootstrap.Add("day.set", "按配置中的 dayId 切换日期并保存进度", (Action<string>)Set);
            DebugBootstrap.Add("day.restart", "恢复当天检查点并回到晨间", (Action)Restart);
            DebugBootstrap.Add("day.info", "查看当天配置和通关条件", (Action)Info);
        }

        private static void Set(string dayId)
        {
            if (string.IsNullOrWhiteSpace(dayId)) { Debug.LogWarning("请输入 dayId。"); return; }
            Enter(dayId);
        }

        private static void Restart() => Enter(null);

        private static void Enter(string dayId)
        {
            long? version = null;
            string target = dayId;
            DebugBootstrap.Submit(dayId == null ? "day.restart" : "day.set", game =>
            {
                if (!version.HasValue)
                {
                    var before = game.Day;
                    target ??= before.DayId;
                    version = before.Version;
                    string error;
                    bool accepted = dayId == null ? game.TryRestartDay(before.Version, out error) :
                        game.TryEnterDay(before.Version, dayId, out error);
                    if (!accepted) throw new InvalidOperationException(error);
                }
                var day = game.Day;
                if (day.LifecyclePending) return null;
                if (day.Version <= version.Value || day.DayId != target || day.Status != DayCampaignStatus.Active)
                    throw new InvalidOperationException("日期请求已被替换。");
                return $"{day.DayId}，{day.Phase}，第 {day.Attempt} 次尝试。";
            });
        }

        private static void Info()
        {
            var game = DebugBootstrap.Current();
            if (!game) return;
            var day = game.CurrentDayDefinition;
            if (day == null) { Debug.LogWarning("未进入日期流程。"); return; }
            var supply = string.Join(" → ", day.MarbleSupply.Select(m => $"{m.TypeId} ×{m.Count} (基值 {m.BaseValue?.ToString() ?? "默认"})"));
            var requirements = string.Join("，", day.SuccessRequirements.Select(r => $"{r.DeviceId} {r.Benefit} ×{r.MinimumCount}"));
            Debug.Log($"{day.DayId}，顺序 {day.Order}，盘面 {day.BoardLayoutFile}，目标 {day.TargetScore}，奖励工票 {day.ClearCompanyScripReward}\n" +
                $"初始血量 {day.BloodProgression?.InitialBlood ?? game.Snapshot.BloodCapacity}，残料 {day.InitialBiomassScrap}，装置供给 {day.Production.Supply}，背包上限 {day.DailyLoadout?.MaxLoadoutTypeCount}\n" +
                $"原珠 {day.MarbleSupplyCount}  {supply}\n额外通关条件 {requirements}");
        }
    }
}
