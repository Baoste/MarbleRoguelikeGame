using System;
using System.Collections.Generic;

namespace MarblesECS
{
    public readonly struct MarbleSupplyEntry
    {
        public string TypeId { get; }
        public int Count { get; }
        public int InitialShell { get; }

        internal MarbleSupplyEntry(string typeId, int count, int shell)
        {
            TypeId = typeId;
            Count = count;
            InitialShell = shell;
        }
    }

    internal static class MarbleSupplyDefinition
    {
        internal static MarbleShell[] Prepare(IReadOnlyList<MarbleSupplyEntry> supply, int quota, uint seed)
        {
            if (supply.Count == 0) return Array.Empty<MarbleShell>();
            var sequence = new MarbleShell[quota];
            int index = 0;
            foreach (var entry in supply)
            {
                var type = new MarbleShell(entry.TypeId, entry.InitialShell);
                for (int i = 0; i < entry.Count; i++) sequence[index++] = type;
            }
            // A local shuffle keeps the morning order stable even if a retry changes the gameplay RNG.
            for (int i = sequence.Length - 1; i > 0; i--)
            {
                int j = (int)(MarbleRules.NextRandom(ref seed) * (i + 1));
                (sequence[i], sequence[j]) = (sequence[j], sequence[i]);
            }
            return sequence;
        }
    }
}
