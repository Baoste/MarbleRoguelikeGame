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

        internal MarbleSupplyEntry(string typeId, int count, int shell, float passiveBounceScale)
        {
            TypeId = typeId;
            Count = count;
            InitialShell = shell;
            PassiveBounceScale = passiveBounceScale;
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

    internal static class MarbleSupplyDefinition
    {
        internal static MarbleShell[] Prepare(DayDefinition day, uint runSeed, uint dayRandomState)
        {
            if (day.MarbleSupply.Count == 0) return Array.Empty<MarbleShell>();
            var sequence = new MarbleShell[day.Production.OriginalMarbleQuota];
            if (day.MaterialBatches.Count == 0)
            {
                ShuffleInto(sequence, 0, sequence.Length, day.MarbleSupply, dayRandomState);
                return sequence;
            }

            // Hash the stable day ID without .NET's process-dependent string hash.
            uint daySeed = 2166136261u ^ runSeed;
            foreach (char character in day.DayId) daySeed = unchecked((daySeed ^ character) * 16777619u);
            int start = 0;
            for (int i = 0; i < day.MaterialBatches.Count; i++)
            {
                var batch = day.MaterialBatches[i];
                uint batchSeed = unchecked((daySeed ^ (uint)(i + 1)) * 16777619u);
                ShuffleInto(sequence, start, batch.Count, batch.Entries, batchSeed);
                start += batch.Count;
            }
            return sequence;
        }

        private static void ShuffleInto(MarbleShell[] sequence, int start, int count,
            IReadOnlyList<MarbleSupplyEntry> supply, uint seed)
        {
            int index = start;
            foreach (var entry in supply)
            {
                var type = new MarbleShell(entry.TypeId, entry.InitialShell, entry.PassiveBounceScale);
                for (int i = 0; i < entry.Count; i++) sequence[index++] = type;
            }
            for (int i = count - 1; i > 0; i--)
            {
                int j = (int)(MarbleRules.NextRandom(ref seed) * (i + 1));
                (sequence[start + i], sequence[start + j]) = (sequence[start + j], sequence[start + i]);
            }
        }
    }
}
