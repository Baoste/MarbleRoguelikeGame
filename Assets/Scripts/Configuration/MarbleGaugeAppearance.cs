using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarblesECS
{
    /// <summary>Read-only assets shared by the machine instruments for one marble type.</summary>
    internal sealed class MarbleGaugeAppearance
    {
        internal readonly string Name;
        internal readonly Material SegmentMaterial;
        internal readonly Texture2D Icon;

        private static readonly Dictionary<string, MarbleGaugeAppearance> cache =
            new Dictionary<string, MarbleGaugeAppearance>(StringComparer.Ordinal);

        private MarbleGaugeAppearance(string name, Material material, Texture2D icon)
        {
            Name = name;
            SegmentMaterial = material;
            Icon = icon;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearCache() => cache.Clear();

        internal static MarbleGaugeAppearance For(string typeId)
        {
            if (cache.TryGetValue(typeId, out var appearance)) return appearance;
            string folder = "Marbles/" + typeId;
            string name = typeId;
            Material material = null;
            Texture2D icon = null;
            try
            {
                var metadata = MarbleAppearanceResource.ReadMetadata(folder, MarbleAppearanceResource.ReadManifest(folder));
                string label = metadata.String("shortName", metadata.String("name"), optional: true);
                if (!string.IsNullOrWhiteSpace(label)) name = label;
                var candidate = DeviceResourceCatalog.ReadEntry<Material>(folder, metadata, "gaugeMaterial", ".mat");
                if (!candidate.HasProperty("_Hatch")) throw metadata.Error("gaugeMaterial (expected a blood batch UI material)");
                material = candidate;
                if (metadata.Has("gaugeIcon"))
                    icon = DeviceResourceCatalog.ReadEntry<Texture2D>(folder, metadata, "gaugeIcon", ".png");
            }
            catch (ArgumentException error)
            {
                Debug.LogWarning($"Blood gauge [{typeId}] at Resources/{folder}: {error.Message}");
            }
            if (!material) material = Resources.Load<Material>("BloodGauge/Default");
            return cache[typeId] = new MarbleGaugeAppearance(name, material, icon);
        }
    }
}
