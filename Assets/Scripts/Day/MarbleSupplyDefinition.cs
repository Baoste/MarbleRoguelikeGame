using System;
using System.Collections.Generic;

namespace MarblesECS
{
    public readonly struct MarbleSupplyEntry
    {
        public string TypeId { get; }
        public int Count { get; }
        public int InitialShell { get; }
        public float PassiveBounceScale { get; }
        public double? BaseValue { get; }

        internal MarbleSupplyEntry(string typeId, int count, int shell, float passiveBounceScale, double? baseValue)
        {
            TypeId = typeId;
            Count = count;
            InitialShell = shell;
            PassiveBounceScale = passiveBounceScale;
            BaseValue = baseValue;
        }
    }

    public sealed class MarbleSupplyBatch
    {
        public int Count { get; }
        public IReadOnlyList<MarbleSupplyEntry> Entries { get; }

        internal MarbleSupplyBatch(int count, MarbleSupplyEntry[] entries)
        {
            Count = count;
            Entries = Array.AsReadOnly(entries);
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
            if (day.MarbleSupply.Count == 0) return Array.Empty<OriginalMarble>();
            var sequence = new OriginalMarble[day.Production.OriginalMarbleQuota];
            int index = 0;
            foreach (var entry in day.MarbleSupply)
            {
                var shell = new MarbleShell(entry.TypeId, entry.InitialShell, entry.PassiveBounceScale);
                var marble = new OriginalMarble(shell, entry.BaseValue);
                for (int i = 0; i < entry.Count; i++) sequence[index++] = marble;
            }
            return sequence;
        }
    }
}
