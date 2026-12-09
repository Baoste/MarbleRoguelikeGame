using Unity.Entities;

namespace MarblesECS
{
    public readonly struct TrainingStockEntry
    {
        public uint DeviceId { get; }
        public int Count { get; }
        public bool RequiresPermanentPermission { get; }

        internal TrainingStockEntry(uint deviceId, int count, bool requiresPermanentPermission)
        {
            DeviceId = deviceId;
            Count = count;
            RequiresPermanentPermission = requiresPermanentPermission;
        }
    }

    internal struct TrainingStockData : IBufferElementData
    {
        internal uint DeviceId;
        internal int Remaining;
    }

    internal static class TrainingStockSystem
    {
        internal static void StartDay(SimulationContext context, DayDefinition day)
        {
            var stock = context.Manager.GetBuffer<TrainingStockData>(context.RoundEntity);
            stock.Clear();
            foreach (var entry in day.TrainingStock)
            {
                if (!DailyLoadoutSystem.HasPermission(context, day.DailyLoadout, entry.DeviceId) ||
                    (entry.RequiresPermanentPermission && !DailyLoadoutSystem.HasPermanentPermission(context, entry.DeviceId)))
                    continue;
                stock.Add(new TrainingStockData { DeviceId = entry.DeviceId, Remaining = entry.Count });
            }
        }

        internal static bool TryGet(SimulationContext context, uint id, out TrainingStockData item)
        {
            foreach (var entry in context.Manager.GetBuffer<TrainingStockData>(context.RoundEntity))
            {
                if (entry.DeviceId != id) continue;
                item = entry;
                return true;
            }
            item = default;
            return false;
        }

        internal static bool TryTake(SimulationContext context, uint id)
        {
            var stock = context.Manager.GetBuffer<TrainingStockData>(context.RoundEntity);
            for (int i = 0; i < stock.Length; i++)
            {
                var item = stock[i];
                if (item.DeviceId != id) continue;
                if (item.Remaining == 0) return false;
                item.Remaining--;
                stock[i] = item;
                return true;
            }
            return false;
        }
    }
}
