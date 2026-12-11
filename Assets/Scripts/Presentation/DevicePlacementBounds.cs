using MarblesECS.PhysX;
using UnityEngine;

namespace MarblesECS.Presentation
{
    internal readonly struct DevicePlacementBounds
    {
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation, InverseRotation;
        internal readonly Vector2 Size;
        internal readonly BoardPlacementSurface Surface;

        internal DevicePlacementBounds(Transform plane, Vector2 size, BoardPlacementSurface surface)
        {
            Position = plane.position;
            Rotation = plane.rotation;
            InverseRotation = Quaternion.Inverse(Rotation);
            Size = size;
            Surface = surface;
        }

        internal Vector3 ToLocal(Vector3 worldPoint) => InverseRotation * (worldPoint - Position);
        internal Vector3 ToWorld(Vector3 localPoint) => Position + Rotation * localPoint;

        internal bool Contains(Vector3 worldPoint)
        {
            if (Surface != null && !Surface.ContainsWorldPoint(worldPoint, 0)) return false;
            Vector3 local = ToLocal(worldPoint);
            return Mathf.Abs(local.x) <= Size.x * .5f && Mathf.Abs(local.z) <= Size.y * .5f;
        }

        internal static void Snap(ref Vector3 point, float gridSize)
        {
            if (gridSize <= 0) return;
            point.x = Mathf.Round(point.x / gridSize) * gridSize;
            point.z = Mathf.Round(point.z / gridSize) * gridSize;
        }
    }
}
