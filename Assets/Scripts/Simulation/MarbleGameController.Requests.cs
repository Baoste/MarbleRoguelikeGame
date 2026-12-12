using System;

namespace MarblesECS.PhysX
{
    public sealed partial class MarbleGameController
    {
        /// <summary>After the Day pump and before any fixed steps, including WakeUp and Build.</summary>
        public event Action<MarbleGameController> SimulationUpdating;

        private bool CanChangeSession => IsReady && isActiveAndEnabled && !RequiresRestart && simulation.AtBoundary;

        public bool TryEnterDay(long version, string dayId, out string error)
        {
            if (!DayCommandsReady(out error)) return false;
            return simulation.TryEnterDay(version, dayId, false, out error);
        }

        public bool TryRestartDay(long version, out string error)
        {
            if (!DayCommandsReady(out error)) return false;
            return simulation.TryEnterDay(version, null, true, out error);
        }

        public bool TryGrantDeviceCatalog(out int granted, out string error)
        {
            granted = 0;
            if (!DayCommandsReady(out error)) return false;
            return simulation.TryGrantDeviceCatalog(out granted, out error);
        }

        public bool TryRequestMarbles(string typeId, int count, out MarbleSpawnRequest request, out string error)
        {
            request = null;
            if (!CanChangeSession || Paused) { error = "发射器未就绪或已暂停。"; return false; }
            return simulation.TryRequestMarbles(typeId, count, out request, out error);
        }

        public bool TryClearMarbles(out int cleared)
        {
            cleared = 0;
            return CanChangeSession && simulation.TryClearMarbles(out cleared);
        }

        public bool TrySetBlood(float value) => CanChangeSession && simulation.CanChangeProduction &&
            PlayerBloodSystem.TrySet(simulation.Context, value);

        public bool TrySetFreeShots(bool enabled)
        {
            if (!CanChangeSession || Day.LifecyclePending) return false;
            var context = simulation.Context;
            context.FreeShots = enabled;
            if (enabled && (RoundPhase)context.Round.Phase == RoundPhase.Draining)
                context.RoundFlow.Request(RoundTransitionReason.BloodRestored);
            return true;
        }

        public bool TrySetUnlimitedDurability(bool enabled)
        {
            if (!CanChangeSession || Day.LifecyclePending || !EnableCampaign) return false;
            DeviceDurabilitySystem.SetUnlimited(simulation.Context, enabled);
            return true;
        }

        public bool TryRepairDevices(out int repaired)
        {
            repaired = 0;
            if (!CanChangeSession || !simulation.CanChangeProduction || !EnableCampaign) return false;
            repaired = DeviceDurabilitySystem.RestoreAll(simulation.Context);
            return true;
        }

        public bool TryCreditScrap(long amount, out long credited)
        {
            credited = 0;
            if (!CanChangeSession || !simulation.CanChangeProduction || !EnableCampaign || amount <= 0) return false;
            credited = CampaignWalletSystem.Credit(simulation.Context, GameCurrency.BiomassScrap, amount);
            return true;
        }

        public bool TrySetRoundScore(long value) => CanChangeSession && simulation.TrySetRoundScore(value);

        public (string World, int Entities, int Marbles, int Devices) GetEntityCounts()
        {
            if (!CanChangeSession) throw new InvalidOperationException("模拟尚未就绪。");
            var c = simulation.Context;
            return (c.World.Name, c.Manager.UniversalQuery.CalculateEntityCount(),
                c.MarbleQuery.CalculateEntityCount(), c.DeviceQuery.CalculateEntityCount());
        }
    }
}
