using Unity.Collections;
using Unity.Entities;

namespace MarblesECS
{
    internal struct MarbleShell : IComponentData
    {
        internal const string NormalTypeId = "normal";
        internal FixedString64Bytes Type;
        internal int InitialPoints, RemainingPoints;

        internal MarbleShell(string typeId, int points)
        {
            Type = new FixedString64Bytes(typeId);
            InitialPoints = RemainingPoints = points;
        }

        internal string TypeId => Type.Length == 0 ? NormalTypeId : Type.ToString();
        internal MarbleShell WithoutShell() => new MarbleShell { Type = Type };
    }
}
