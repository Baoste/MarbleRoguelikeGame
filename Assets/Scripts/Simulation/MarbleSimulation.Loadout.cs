using System;
using Unity.Entities;

namespace MarblesECS
{
    public sealed partial class MarbleSimulation
    {
        public DailyLoadoutSnapshot DailyLoadout
        {
            get
            {
                var definition = CurrentDayDefinition;
                return definition?.DailyLoadout == null ? default : new DailyLoadoutSnapshot(definition.DayId,
                    definition.DailyLoadout, DailyLoadoutSystem.SelectedCount(context), DailyLoadoutSystem.State(context),
                    DailyLoadoutSystem.CanConfirm(context, definition.DailyLoadout));
            }
        }

        public bool TryToggleLoadoutPeg(long version, uint id) => CanChangeShop && dayFlow.TryTogglePeg(version, id);
        public bool TryConfirmLoadout(long version) => CanChangeShop && dayFlow.TryConfirmLoadout(version);

        public DailyPegSnapshot[] GetDailyPegs()
        {
            var loadout = CurrentDayDefinition?.DailyLoadout;
            if (loadout == null) return Array.Empty<DailyPegSnapshot>();
            if (context.Campaign.Production.UsesTrainingStock) return GetTrainingPegs();
            var pegs = new DailyPegSnapshot[loadout.UnlockedPegIds.Count];
            for (int i = 0; i < pegs.Length; i++)
            {
                uint id = loadout.UnlockedPegIds[i];
                var definition = CampaignStateUtility.Device(context, id);
                bool required = false;
                foreach (uint item in loadout.RequiredPegIds) required |= item == id;
                pegs[i] = new DailyPegSnapshot
                {
                    DefinitionId = id, Name = definition.Name, Description = definition.Description,
                    InstallPrice = UnplacedInstallation(definition) == Entity.Null ? definition.InstallPrice : 0,
                    Durability = definition.Durability, Required = required,
                    Permitted = DailyLoadoutSystem.HasPermission(context, loadout, id),
                    Selected = DailyLoadoutSystem.IsSelected(context, id)
                };
            }
            return pegs;
        }

        private DailyPegSnapshot[] GetTrainingPegs()
        {
            var stock = context.Manager.GetBuffer<TrainingStockData>(context.RoundEntity);
            var pegs = new DailyPegSnapshot[stock.Length];
            for (int i = 0; i < stock.Length; i++)
            {
                var item = stock[i];
                var definition = CampaignStateUtility.Device(context, item.DeviceId);
                pegs[i] = new DailyPegSnapshot
                {
                    DefinitionId = item.DeviceId, Name = definition.Name, Description = definition.Description,
                    Durability = definition.Durability, TrainingRemaining = item.Remaining, Permitted = true
                };
            }
            return pegs;
        }
    }
}
