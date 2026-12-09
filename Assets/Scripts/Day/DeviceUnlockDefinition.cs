using System;
using System.Collections.Generic;
using System.Linq;

namespace MarblesECS
{
    public enum DeviceUnlockMethod : byte { Initial, DayClear, CompanyScrip }

    public sealed class DeviceUnlockDefinition
    {
        public uint DeviceId { get; }
        public DeviceUnlockMethod Method { get; }
        public long CompanyScripPrice { get; }
        /// <summary>The required clear or the earliest purchase morning, depending on Method.</summary>
        public string DayId { get; }

        internal DeviceUnlockDefinition(uint deviceId, DeviceUnlockMethod method, long price, string dayId)
        {
            DeviceId = deviceId;
            Method = method;
            CompanyScripPrice = price;
            DayId = dayId;
        }
    }

    public sealed class DeviceUnlockCatalog
    {
        public IReadOnlyList<DeviceUnlockDefinition> Entries { get; }
        private readonly Dictionary<uint, DeviceUnlockDefinition> entriesById;

        internal DeviceUnlockCatalog(DeviceUnlockDefinition[] entries)
        {
            Entries = Array.AsReadOnly(entries);
            entriesById = entries.ToDictionary(entry => entry.DeviceId);
        }

        internal bool TryGet(uint id, out DeviceUnlockDefinition entry) => entriesById.TryGetValue(id, out entry);
    }

    public enum DevicePermissionStatus : byte { Unlocked, CompanyScrip, DayClear }

    public readonly struct DevicePermissionSnapshot
    {
        public uint DeviceId { get; }
        public string Name { get; }
        public string Description { get; }
        public DevicePermissionStatus Status { get; }
        public long CompanyScripPrice { get; }
        public string ConditionDayId { get; }
        public int? ConditionDayOrder { get; }
        public bool PurchaseDayReached { get; }
        public bool EligibleForLoadout { get; }

        internal DevicePermissionSnapshot(DeviceDefinition device, DeviceUnlockDefinition unlock,
            bool unlocked, int? conditionDayOrder, bool purchaseDayReached, bool eligible)
        {
            DeviceId = device.Id;
            Name = device.Name;
            Description = device.Description;
            Status = unlocked ? DevicePermissionStatus.Unlocked : unlock.Method == DeviceUnlockMethod.DayClear
                ? DevicePermissionStatus.DayClear : DevicePermissionStatus.CompanyScrip;
            CompanyScripPrice = unlock.CompanyScripPrice;
            ConditionDayId = unlock.DayId;
            ConditionDayOrder = conditionDayOrder;
            PurchaseDayReached = purchaseDayReached;
            EligibleForLoadout = eligible;
        }
    }
}
