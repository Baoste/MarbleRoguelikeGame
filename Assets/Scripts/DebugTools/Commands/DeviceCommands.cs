using System;

namespace MarblesECS.DebugTools
{
    internal static class DeviceCommands
    {
        internal static void Register()
        {
            DebugBootstrap.Add("store.unlock_all", "永久授予章节目录内的全部装置权限", (Action)Unlock);
            DebugBootstrap.Add("device.repair_all", "恢复全部现存装置的耐久", (Action)Repair);
            DebugBootstrap.Add("device.infinite", "切换当前模拟的无限耐久", (Action<bool>)Infinite);
        }

        private static void Unlock() => DebugBootstrap.Submit("store.unlock_all", game =>
            game.TryGrantDeviceCatalog(out int count, out string error) ? $"新增 {count} 个装置权限。" :
            throw new InvalidOperationException(error));

        private static void Repair() => DebugBootstrap.Submit("device.repair_all", game =>
            game.TryRepairDevices(out int count) ? $"已修复 {count} 个装置实例。" :
            throw new InvalidOperationException("请在生产阶段使用。"));

        private static void Infinite(bool enabled) => DebugBootstrap.Submit("device.infinite", game =>
        {
            if (!game.TrySetUnlimitedDurability(enabled)) throw new InvalidOperationException("战役未就绪或正在切换日期。");
            if (enabled) DebugBootstrap.TrackOptions(game);
            return $"无限耐久 {enabled}。";
        });
    }
}
