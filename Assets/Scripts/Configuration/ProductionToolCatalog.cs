using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarblesECS
{
    internal enum ProductionToolBehavior { RemoveDevice, RepairDevice }

    internal sealed class ProductionToolDefinition
    {
        internal string ToolId { get; }
        internal string Name { get; }
        internal string Description { get; }
        internal Texture2D Icon { get; }
        internal int UnlockCost { get; }
        internal ProductionToolBehavior Behavior { get; }
        internal decimal RepairCostMultiplier { get; }

        internal ProductionToolDefinition(string toolId, string name, string description, Texture2D icon,
            int unlockCost, ProductionToolBehavior behavior, decimal repairCostMultiplier)
        {
            ToolId = toolId;
            Name = name;
            Description = description;
            Icon = icon;
            UnlockCost = unlockCost;
            Behavior = behavior;
            RepairCostMultiplier = repairCostMultiplier;
        }
    }

    internal static class ProductionToolCatalog
    {
        private const string ResourcePath = "ProductionTools/catalog";
        private static IReadOnlyList<ProductionToolDefinition> entries;
        internal static IReadOnlyList<ProductionToolDefinition> Entries => entries ??= Load();

        private static IReadOnlyList<ProductionToolDefinition> Load()
        {
            var source = Resources.Load<TextAsset>(ResourcePath);
            if (!source) throw new ArgumentException($"Resources/{ResourcePath}.json is missing.");
            var fields = ConfigJson.Read(source.text, ResourcePath);
            var records = fields.Array("tools");
            var tools = new List<ProductionToolDefinition>(records.Count);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < records.Count; index++)
            {
                var entry = ConfigFields.From(records[index], $"{ResourcePath}/tools[{index}]");
                string id = RequiredText(entry, "toolId");
                if (!ids.Add(id)) throw entry.Error("duplicate toolId");
                int price = entry.Int("unlockCost");
                if (price <= 0) throw entry.Error("unlockCost");
                var behavior = entry.String("behaviorType") switch
                {
                    "RemoveDevice" => ProductionToolBehavior.RemoveDevice,
                    "RepairDevice" => ProductionToolBehavior.RepairDevice,
                    _ => throw entry.Error("behaviorType")
                };
                double multiplier = 1;
                if (behavior == ProductionToolBehavior.RepairDevice && entry.Has("behaviorParams"))
                    multiplier = entry.Object("behaviorParams").Number("repairCostMultiplier", 1, optional: true);
                // Keep the scaled cost representable before rounding to a whole amount of scrap.
                if (multiplier < 0 || multiplier > 1_000_000) throw entry.Error("repairCostMultiplier");
                var icon = Resources.Load<Texture2D>(RequiredText(entry, "icon"));
                if (!icon) throw entry.Error("icon (expected a Texture2D resource)");
                tools.Add(new ProductionToolDefinition(id, RequiredText(entry, "name"),
                    RequiredText(entry, "description"), icon, price, behavior, (decimal)multiplier));
            }
            return tools.AsReadOnly();
        }

        private static string RequiredText(ConfigFields fields, string key)
        {
            string value = fields.String(key);
            if (string.IsNullOrWhiteSpace(value)) throw fields.Error(key);
            return value;
        }
    }
}
