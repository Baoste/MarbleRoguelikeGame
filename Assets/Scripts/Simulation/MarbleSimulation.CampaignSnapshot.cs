using System;
using Unity.Collections;
using Unity.Entities;

namespace MarblesECS
{
    public sealed partial class MarbleSimulation
    {
        public SessionSnapshot Session
        {
            get
            {
                ThrowIfDisposed();
                var round = context.Round;
                var campaign = context.Campaign;
                return new SessionSnapshot
                {
                    IsCampaign = context.Balance != null, Phase = (RoundPhase)round.Phase,
                    TotalScore = campaign.TotalScore, ConfirmedScore = round.Score,
                    RoundScore = round.Score, TargetScore = round.TargetScore,
                    OriginalMarblesLaunched = round.OriginalMarblesLaunched,
                    MarbleBatch = MarbleBatchProgress.For(CurrentDayDefinition, round.OriginalMarblesLaunched,
                        campaign.Production.OriginalMarbleQuota),
                    ShellMarblesExited = round.ShellMarblesExited,
                    UnbrokenShellMarblesExited = round.UnbrokenShellMarblesExited,
                    Production = campaign.Production, CompanyScripBalance = campaign.CompanyScripBalance,
                    BiomassScrapBalance = context.Player.BiomassScrapBalance, LastCompanyScripReward = campaign.LastCompanyScripReward,
                    ShopRefreshCount = campaign.ShopRefreshCount,
                    LayoutRevision = campaign.LayoutRevision,
                    CanCashOut = ProductionCommandsAvailable && CampaignStateUtility.CanCashOut(context)
                };
            }
        }

        public OwnedDeviceSnapshot[] GetOwnedDevices()
        {
            ThrowIfDisposed();
            if (context.Balance == null) return Array.Empty<OwnedDeviceSnapshot>();
            using (var entities = context.DeviceQuery.ToEntityArray(Allocator.Temp))
            {
                var result = new OwnedDeviceSnapshot[entities.Length];
                for (int i = 0; i < entities.Length; i++)
                    result[i] = SnapshotDevice(entities[i], context.Manager.GetComponentData<OwnedDeviceData>(entities[i]));
                Array.Sort(result, (a, b) => a.InstanceId.CompareTo(b.InstanceId));
                return result;
            }
        }

        internal bool TryGetOwnedDevice(int instanceId, out OwnedDeviceSnapshot snapshot)
        {
            snapshot = default;
            if (!IsAlive || context.Balance == null ||
                !context.TryGetDevice(instanceId, out var entity, out var item, pruneStale: false)) return false;
            snapshot = SnapshotDevice(entity, item);
            return true;
        }

        private OwnedDeviceSnapshot SnapshotDevice(Entity entity, OwnedDeviceData item)
        {
            var definition = CampaignStateUtility.Device(context, item.DefinitionId);
            int remaining = DeviceDurabilitySystem.Remaining(context, item);
            definition.PlacementCenter(item.X, item.Z, item.Angle, out float centerX, out float centerZ);
            return new OwnedDeviceSnapshot
            {
                InstanceId = item.InstanceId, DefinitionId = item.DefinitionId, Name = definition.Name,
                Placed = item.Placed, X = item.X, Z = item.Z, Radius = definition.PlacementRadius,
                PlacementX = centerX, PlacementZ = centerZ,
                PlacementOffsetX = definition.PlacementOffsetX, PlacementOffsetY = definition.PlacementOffsetY,
                PlacementOffsetZ = definition.PlacementOffsetZ,
                PurchasePrice = item.PurchasePrice,
                SellPrice = CampaignStateUtility.SalePrice(context, item),
                Rarity = definition.Rarity, Durability = DeviceDurabilitySystem.Limit(context, item),
                RemainingDurability = remaining,
                CompletingEffect = remaining == 0 && item.Placed &&
                    DeviceDurabilitySystem.HasPendingEffect(context, entity, item.InstanceId),
                ScoreMultiplier = definition.ScoreMultiplier, RushChanceAdd = definition.RushChanceAdd,
                Kind = definition.Kind, Description = definition.Description, RotationLocked = definition.RotationLocked,
                Angle = definition.ResolvePlacementAngle(item.Angle),
                PairId = item.PairId, Range = definition.Range * (context.Content?.CentimetersToUnits ?? .01f) / .01f, Strength = definition.Strength
            };
        }
    }
}
