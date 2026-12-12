using System;

namespace MarblesECS.DebugTools
{
    internal static class ECSCommands
    {
        internal static void Register() =>
            DebugBootstrap.Add("ecs.info", "统计当前模拟 World 中的实体", (Action)Info);

        private static void Info() => DebugBootstrap.Submit("ecs.info", game =>
        {
            var counts = game.GetEntityCounts();
            return $"{counts.World}，实体总数 {counts.Entities}，血珠 {counts.Marbles}，装置 {counts.Devices}。";
        });
    }
}
