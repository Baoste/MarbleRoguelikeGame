using Unity.Collections;
using Unity.Entities;

namespace MarblesECS
{
    internal struct MarbleShell : IComponentData
    {
        internal const string NormalTypeId = "normal";
        internal FixedString64Bytes Type;
        internal int InitialPoints, RemainingPoints;
        // ECS zero initialization represents the full passive bounce of a normal marble.
        private float passiveBounceReduction;

        internal MarbleShell(string typeId, int points, float passiveBounceScale = 1)
        {
            Type = new FixedString64Bytes(typeId);
            InitialPoints = RemainingPoints = points;
            passiveBounceReduction = 1 - passiveBounceScale;
        }

        internal string TypeId => Type.Length == 0 ? NormalTypeId : Type.ToString();
        internal float PassiveBounceScale => 1 - passiveBounceReduction;
        internal MarbleShell WithoutShell() =>
            new MarbleShell { Type = Type, passiveBounceReduction = passiveBounceReduction };
    }
}
