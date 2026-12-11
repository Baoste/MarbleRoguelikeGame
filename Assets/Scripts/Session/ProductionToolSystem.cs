using System;
using Unity.Entities;

namespace MarblesECS
{
    internal enum ProductionToolStatus
    {
        Unavailable, InvalidTarget, Remove, Repair, Exhausted, UnlimitedDurability, FullDurability, InsufficientScrap
    }

    internal readonly struct ProductionToolPreview
    {
        internal ProductionToolStatus Status { get; }
        internal string TargetName { get; }
        internal int RemainingDurability { get; }
        internal int MaxDurability { get; }
        internal long ScrapCost { get; }
        internal bool RemovesPack { get; }
        internal bool CanApply => Status == ProductionToolStatus.Remove || Status == ProductionToolStatus.Repair;

        internal ProductionToolPreview(ProductionToolStatus status, string targetName = null,
            int remaining = 0, int maximum = 0, long scrapCost = 0, bool removesPack = false)
        {
            Status = status;
            TargetName = targetName;
            RemainingDurability = remaining;
            MaxDurability = maximum;
            ScrapCost = scrapCost;
            RemovesPack = removesPack;
        }
    }

    internal static class ProductionToolSystem
    {
        internal static ProductionToolPreview Preview(SimulationContext context, ProductionToolDefinition tool, int instanceId) =>
            Plan(context, tool, instanceId, out _, out _);

        internal static bool TryApply(SimulationContext context, ProductionToolDefinition tool, int instanceId,
            out ProductionToolPreview preview)
        {
            // Read the live target and wallet again at commit time, after any intervening collisions.
            preview = Plan(context, tool, instanceId, out var entity, out var device);
            if (!preview.CanApply) return false;
            if (preview.Status == ProductionToolStatus.Remove)
            {
                CampaignStateUtility.DestroyDevice(context, entity);
                return true;
            }

            long cost = preview.ScrapCost;
            if (!CampaignWalletSystem.TrySpend(context, GameCurrency.BiomassScrap, cost)) return false;
            try { DeviceDurabilitySystem.Restore(context, entity); }
            catch
            {
                CampaignWalletSystem.Credit(context, GameCurrency.BiomassScrap, cost);
                DeviceDurabilitySystem.Write(context, entity, device);
                throw;
            }
            return true;
        }

        private static ProductionToolPreview Plan(SimulationContext context, ProductionToolDefinition tool, int instanceId,
            out Entity entity, out OwnedDeviceData device)
        {
            // Fixed pins and other board structures have no owned device instance.
            if (!context.TryGetDevice(instanceId, out entity, out device, pruneStale: false) || !device.Placed)
                return new ProductionToolPreview(ProductionToolStatus.InvalidTarget);

            var definition = CampaignStateUtility.Device(context, device.DefinitionId);
            if (tool.Behavior == ProductionToolBehavior.RemoveDevice)
                return new ProductionToolPreview(ProductionToolStatus.Remove, definition.Name, removesPack: device.PairId != 0);

            int maximum = DeviceDurabilitySystem.Limit(context, device);
            int remaining = DeviceDurabilitySystem.Remaining(context, device);
            if (remaining < 0) return new ProductionToolPreview(ProductionToolStatus.UnlimitedDurability, definition.Name);
            if (remaining == 0 || PairWillBreak(context, device.PairId))
                return new ProductionToolPreview(ProductionToolStatus.Exhausted, definition.Name);
            if (remaining >= maximum)
                return new ProductionToolPreview(ProductionToolStatus.FullDurability, definition.Name, remaining, maximum);

            // InstallPrice covers the whole pack. Each member uses its share of the price.
            decimal cost = definition.InstallPrice * (decimal)(maximum - remaining) * tool.RepairCostMultiplier /
                (maximum * definition.PurchaseQuantity);
            long roundedCost = (long)Math.Min(long.MaxValue, Math.Ceiling(cost));
            var status = CampaignWalletSystem.CanSpend(context, GameCurrency.BiomassScrap, roundedCost)
                ? ProductionToolStatus.Repair : ProductionToolStatus.InsufficientScrap;
            return new ProductionToolPreview(status, definition.Name, remaining, maximum, roundedCost);
        }

        private static bool PairWillBreak(SimulationContext context, int pairId)
        {
            if (pairId == 0 || !context.Campaign.Production.DestroyExhaustedDevices) return false;
            using var devices = context.SnapshotDevices();
            foreach (var entity in devices.Items)
            {
                var member = context.Manager.GetComponentData<OwnedDeviceData>(entity);
                if (member.PairId == pairId && member.Placed && DeviceDurabilitySystem.Remaining(context, member) == 0)
                    return true;
            }
            return false;
        }
    }
}
