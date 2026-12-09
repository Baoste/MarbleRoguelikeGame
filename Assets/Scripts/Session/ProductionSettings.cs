namespace MarblesECS
{
    public enum DeviceSupply : byte { OwnedInventory, SelectedTypes, TrainingStock }

    /// <summary>Rules captured at the start of production, independently of the entry point.</summary>
    public readonly struct ProductionSettings
    {
        public DeviceSupply Supply { get; }
        public bool InstallDuringProduction { get; }
        public bool DestroyExhaustedDevices { get; }
        public bool AllowDeviceReturn { get; }
        public bool AllowDeviceSale { get; }
        public bool ClearDevicesOnDaySettlement { get; }
        public int OriginalMarbleQuota { get; }
        public bool RequiresFullSupply => OriginalMarbleQuota > 0;
        public bool UsesTrainingStock => Supply == DeviceSupply.TrainingStock;
        public bool InstallsByType => Supply != DeviceSupply.OwnedInventory;

        public ProductionSettings(DeviceSupply supply, bool installDuringProduction,
            bool destroyExhaustedDevices, bool allowDeviceReturn, bool allowDeviceSale, bool clearDevicesOnDaySettlement,
            int originalMarbleQuota = 0)
        {
            if (originalMarbleQuota < 0) throw new System.ArgumentOutOfRangeException(nameof(originalMarbleQuota));
            Supply = supply;
            InstallDuringProduction = installDuringProduction;
            bool training = supply == DeviceSupply.TrainingStock;
            DestroyExhaustedDevices = training || destroyExhaustedDevices;
            AllowDeviceReturn = !training && allowDeviceReturn;
            AllowDeviceSale = !training && allowDeviceSale;
            ClearDevicesOnDaySettlement = training || clearDevicesOnDaySettlement;
            OriginalMarbleQuota = originalMarbleQuota;
        }

        public ProductionSettings WithSupply(DeviceSupply supply) =>
            new ProductionSettings(supply, InstallDuringProduction, DestroyExhaustedDevices,
                AllowDeviceReturn, AllowDeviceSale, ClearDevicesOnDaySettlement, OriginalMarbleQuota);

        internal static ProductionSettings Inventory =>
            new ProductionSettings(DeviceSupply.OwnedInventory, false, false, true, true, false);
        internal static ProductionSettings Daily =>
            new ProductionSettings(DeviceSupply.SelectedTypes, true, true, false, false, true);
    }
}
