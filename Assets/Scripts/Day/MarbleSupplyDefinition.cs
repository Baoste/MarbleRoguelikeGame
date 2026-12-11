using System;

namespace MarblesECS
{
    public readonly struct MarbleSupplyEntry
    {
        public string TypeId { get; }
        public int Count { get; }
        public int InitialShell { get; }
        public float PassiveBounceScale { get; }
        public int ExtraDeviceDurabilityCost { get; }
        public double? BaseValue { get; }

        internal MarbleSupplyEntry(string typeId, int count, int shell, float passiveBounceScale, double? baseValue,
            int extraDeviceDurabilityCost = 0)
        {
            TypeId = typeId;
            Count = count;
            InitialShell = shell;
            PassiveBounceScale = passiveBounceScale;
            ExtraDeviceDurabilityCost = extraDeviceDurabilityCost;
            BaseValue = baseValue;
        }
    }

    internal readonly struct OriginalMarble
    {
        internal readonly MarbleShell Shell;
        internal readonly double? BaseValue;

        internal OriginalMarble(MarbleShell shell, double? baseValue = null)
        {
            Shell = shell;
            BaseValue = baseValue;
        }
    }

    internal static class MarbleSupplyDefinition
    {
        internal static OriginalMarble[] Prepare(DayDefinition day)
        {
            if (day.MarbleSupplyCount == 0) return Array.Empty<OriginalMarble>();
            var sequence = new OriginalMarble[day.MarbleSupplyCount];
            int index = 0;
            foreach (var entry in day.MarbleSupply)
            {
                var shell = new MarbleShell(entry.TypeId, entry.InitialShell, entry.PassiveBounceScale, entry.ExtraDeviceDurabilityCost);
                var marble = new OriginalMarble(shell, entry.BaseValue);
                for (int i = 0; i < entry.Count; i++) sequence[index++] = marble;
            }
            return sequence;
        }
    }
}
