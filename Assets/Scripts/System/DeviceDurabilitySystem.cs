using Unity.Entities;
using Unity.Collections;
using System.Collections.Generic;

namespace MarblesECS
{
    internal struct DeviceUseKey : IBufferElementData
    {
        internal FixedString128Bytes Key;
        internal int Round, ExtraCost;
    }
    internal struct DeviceEffectContinuation : IComponentData { internal int Round; internal double Until; }
    internal static class DeviceDurabilitySystem
    {
        internal static int Limit(SimulationContext c, OwnedDeviceData device)
        {
            int limit = BaseLimit(c, device);
            return c.UnlimitedDeviceDurability && limit > 0 ? -1 : limit;
        }

        private static int BaseLimit(SimulationContext c, OwnedDeviceData device) => device.HasDurabilityLimit
            ? device.DurabilityLimit : CampaignStateUtility.Device(c, device.DefinitionId).Durability;

        internal static int RestoreAll(SimulationContext c)
        {
            int restored = 0;
            using var devices = c.SnapshotDevices();
            foreach (var entity in devices.Items)
            {
                var device = c.Manager.GetComponentData<OwnedDeviceData>(entity);
                if (BaseLimit(c, device) <= 0 || device.DurabilityRound != c.Round.RoundId || device.UsesThisRound == 0) continue;
                Write(c, entity, Restored(c, device));
                restored++;
            }
            if (restored > 0) Refresh(c);
            return restored;
        }

        internal static void SetUnlimited(SimulationContext c, bool enabled)
        {
            if (c.UnlimitedDeviceDurability == enabled) return;
            c.UnlimitedDeviceDurability = enabled;
            using var devices = c.SnapshotDevices();
            foreach (var entity in devices.Items)
            {
                var device = c.Manager.GetComponentData<OwnedDeviceData>(entity);
                if (device.Placed) c.ChangedDeviceDurability?.Add(device.InstanceId);
            }
            Refresh(c);
        }
        internal static OwnedDeviceData WithLimit(OwnedDeviceData device, int maximum)
        {
            if (maximum < -1 || maximum > 10000) throw new System.ArgumentOutOfRangeException(nameof(maximum));
            device.HasDurabilityLimit = true; device.DurabilityLimit = maximum; return device;
        }
        internal static OwnedDeviceData Restored(SimulationContext c, OwnedDeviceData device)
        { device.DurabilityRound = c.Round.RoundId; device.UsesThisRound = 0; return device; }
        internal static void Refresh(SimulationContext c)
        { if (c.Physics is IMarbleDeviceUsageSink sink) sink.RefreshDeviceAvailability(); }
        internal static void SetLimit(SimulationContext c, Entity entity, int maximum)
        { Write(c, entity, WithLimit(c.Manager.GetComponentData<OwnedDeviceData>(entity), maximum)); Refresh(c); }
        internal static void Restore(SimulationContext c, Entity entity)
        { Write(c, entity, Restored(c, c.Manager.GetComponentData<OwnedDeviceData>(entity))); Refresh(c); }
        internal static void Write(SimulationContext c, Entity entity, OwnedDeviceData device)
        {
            c.Manager.SetComponentData(entity, device);
            if (device.Placed) c.ChangedDeviceDurability?.Add(device.InstanceId);
        }
        internal static int Remaining(SimulationContext c, OwnedDeviceData device)
        {
            int limit = Limit(c, device);
            if (limit == -1) return -1;
            return System.Math.Max(0, limit - (device.DurabilityRound == c.Round.RoundId ? device.UsesThisRound : 0));
        }
        internal static bool Available(SimulationContext c, int instanceId) =>
            c.TryGetDevice(instanceId, out _, out var device) && Available(c, device);
        internal static bool Available(SimulationContext c, OwnedDeviceData device) => device.Placed && Remaining(c, device) != 0;
        internal static bool Continuing(SimulationContext c, Entity entity) => c.Manager.HasComponent<DeviceEffectContinuation>(entity) &&
            c.Manager.GetComponentData<DeviceEffectContinuation>(entity).Round == c.Round.RoundId &&
            c.Round.Time <= c.Manager.GetComponentData<DeviceEffectContinuation>(entity).Until + 1e-7;
        internal static bool HasPendingEffect(SimulationContext context, Entity entity, int instanceId) =>
            context.IsRunning && (Continuing(context, entity) || HeldMotionSystem.Count(context, instanceId) != 0);
        internal static bool CanRun(SimulationContext c, int id) =>
            c.TryGetDevice(id, out var entity, out var device) && CanRun(c, entity, device);
        internal static bool CanRun(SimulationContext c, Entity entity) =>
            c.IsDeviceEntity(entity) && CanRun(c, entity, c.Manager.GetComponentData<OwnedDeviceData>(entity));
        internal static bool CanRun(SimulationContext c, Entity entity, OwnedDeviceData device) =>
            device.Placed && c.HasProductionFeature(ProductionFeature.DevicePlacement) &&
            (Remaining(c, device) != 0 || Continuing(c, entity));
        internal static bool KeepActive(SimulationContext c, Entity entity, float seconds)
        {
            if (!BallInteractionSystem.Finite(seconds) || seconds <= 0 || seconds > 60 || !c.Manager.Exists(entity) ||
                !c.Manager.GetComponentData<OwnedDeviceData>(entity).Placed) return false;
            var state = new DeviceEffectContinuation { Round = c.Round.RoundId, Until = c.Round.Time + seconds };
            if (c.Manager.HasComponent<DeviceEffectContinuation>(entity)) c.Manager.SetComponentData(entity, state);
            else c.Manager.AddComponentData(entity, state);
            if (c.Physics is IMarbleDeviceUsageSink sink) sink.RefreshDeviceAvailability();
            return true;
        }
        private static bool ValidKey(string key) => !string.IsNullOrEmpty(key) && System.Text.Encoding.UTF8.GetByteCount(key) <= 120;
        private static int FindUse(SimulationContext c, Entity entity, string key)
        {
            if (!c.Manager.HasBuffer<DeviceUseKey>(entity)) return -1;
            var keys = c.Manager.GetBuffer<DeviceUseKey>(entity);
            var value = new FixedString128Bytes(key);
            for (int i = 0; i < keys.Length; i++)
                if (keys[i].Round == c.Round.RoundId && keys[i].Key.Equals(value)) return i;
            return -1;
        }
        internal static bool CanUseOnce(SimulationContext c, Entity entity, string key) =>
            c.IsDeviceEntity(entity) && ValidKey(key) && (FindUse(c, entity, key) >= 0 || Available(c, c.Manager.GetComponentData<OwnedDeviceData>(entity)));
        internal static bool TryUseOnce(SimulationContext c, Entity entity, string key, Entity ball = default)
        {
            if (!c.IsDeviceEntity(entity) || !ValidKey(key)) return false;
            var device = c.Manager.GetComponentData<OwnedDeviceData>(entity);
            int extraCost = ExtraCost(c, ball);
            int index = FindUse(c, entity, key);
            if (index >= 0)
            {
                var paid = c.Manager.GetBuffer<DeviceUseKey>(entity);
                var entry = paid[index];
                if (extraCost <= entry.ExtraCost) return true;
                // The first member may be clean. Charge only the difference for a more costly successful member.
                Spend(c, entity, device, Remaining(c, device), extraCost - entry.ExtraCost);
                entry.ExtraCost = extraCost;
                paid[index] = entry;
                return true;
            }
            if (!TryUse(c, entity, device, extraCost)) return false;
            var keys = c.Manager.HasBuffer<DeviceUseKey>(entity) ? c.Manager.GetBuffer<DeviceUseKey>(entity) : c.Manager.AddBuffer<DeviceUseKey>(entity);
            for (int i = keys.Length - 1; i >= 0; i--) if (keys[i].Round != c.Round.RoundId) keys.RemoveAt(i);
            keys.Add(new DeviceUseKey { Round = c.Round.RoundId, Key = new FixedString128Bytes(key), ExtraCost = c.Rush.IsActive ? int.MaxValue : extraCost });
            return true;
        }
        internal static bool TryUse(SimulationContext c, int instanceId) =>
            c.TryGetDevice(instanceId, out var entity, out var device) && TryUse(c, entity, device, 0);
        internal static bool TryUse(SimulationContext c, int instanceId, MarbleKey key) =>
            c.TryGetFlying(key, out var ball) && c.TryGetDevice(instanceId, out var entity, out var device) &&
            TryUse(c, entity, device, ExtraCost(c, ball));
        internal static bool TryUse(SimulationContext c, Entity entity, Entity ball = default) =>
            c.IsDeviceEntity(entity) && TryUse(c, entity, c.Manager.GetComponentData<OwnedDeviceData>(entity), ExtraCost(c, ball));

        internal static int ExtraCost(SimulationContext c, Entity ball) =>
            ball == Entity.Null ? 0 : c.Manager.GetComponentData<MarbleShell>(ball).ExtraDeviceDurabilityCost;

        private static bool TryUse(SimulationContext c, Entity entity, OwnedDeviceData device, int extraCost)
        {
            int remaining = Remaining(c, device);
            if (!device.Placed || remaining == 0) return false;
            Spend(c, entity, device, remaining, 1 + extraCost);
            return true; // The final accepted operation still finishes if the full cost exceeds the budget.
        }

        private static void Spend(SimulationContext c, Entity entity, OwnedDeviceData device, int remaining, int amount)
        {
            // Reject broken devices in TryUse as usual. Waive the whole accepted cost,
            // including contamination and any later adjustment to a shared use key.
            if (remaining <= 0 || c.Rush.IsActive) return;
            if (device.DurabilityRound != c.Round.RoundId) { device.DurabilityRound = c.Round.RoundId; device.UsesThisRound = 0; }
            device.UsesThisRound += System.Math.Min(remaining, amount);
            Write(c, entity, device);
            if (amount >= remaining && c.Physics is IMarbleDeviceUsageSink sink) sink.RefreshDeviceAvailability();
        }

        internal static void RemoveExhausted(SimulationContext context, List<DeviceBrokenEvent> broken)
        {
            if (!context.Campaign.Production.DestroyExhaustedDevices) return;
            using var entities = context.SnapshotDevices();
            foreach (var entity in entities.Items)
            {
                if (!context.IsDeviceEntity(entity)) continue;
                var device = context.Manager.GetComponentData<OwnedDeviceData>(entity);
                if (!device.Placed || Remaining(context, device) != 0 ||
                    HasPendingEffect(context, entity, device.InstanceId) ||
                    (device.PairId != 0 && PairHasPendingEffect(context, device.PairId, entities.Items))) continue;
                CampaignStateUtility.DestroyDevice(context, entity, exhausted: true);
                broken.Add(new DeviceBrokenEvent(context.Round.RoundId, device.InstanceId, device.DefinitionId));
            }
            if (broken.Count > 1) broken.Sort((a, b) => a.InstanceId.CompareTo(b.InstanceId));
        }

        private static bool PairHasPendingEffect(SimulationContext context, int pairId, List<Entity> devices)
        {
            foreach (var entity in devices)
            {
                if (!context.IsDeviceEntity(entity)) continue;
                var device = context.Manager.GetComponentData<OwnedDeviceData>(entity);
                if (device.PairId == pairId && HasPendingEffect(context, entity, device.InstanceId)) return true;
            }
            return false;
        }
    }
}
