using Unity.Collections;
using Unity.Entities;

namespace MarblesECS
{
    internal struct MarbleShell : IComponentData
    {
        internal const string NormalTypeId = "normal";
        internal FixedString64Bytes Type;
        internal int InitialPoints, RemainingPoints;
        internal int ExtraDeviceDurabilityCost;
        // ECS zero initialization represents the full passive bounce of a normal marble.
        private float passiveBounceReduction;

        internal MarbleShell(string typeId, int points, float passiveBounceScale = 1, int extraDeviceDurabilityCost = 0)
        {
            Type = new FixedString64Bytes(typeId);
            InitialPoints = RemainingPoints = points;
            passiveBounceReduction = 1 - passiveBounceScale;
            ExtraDeviceDurabilityCost = extraDeviceDurabilityCost;
        }

        internal string TypeId => Type.Length == 0 ? NormalTypeId : Type.ToString();
        internal float PassiveBounceScale => 1 - passiveBounceReduction;
        internal MarbleShell WithoutShell()
        {
            var child = this;
            child.InitialPoints = child.RemainingPoints = 0;
            return child;
        }
    }
}
