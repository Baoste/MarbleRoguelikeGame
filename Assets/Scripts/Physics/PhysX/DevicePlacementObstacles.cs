using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarblesECS.PhysX
{
    /// <summary>Checks the actual colliders under the scene's explicitly selected obstacle roots.</summary>
    internal sealed class DevicePlacementObstacles
    {
        private Collider[] overlaps = new Collider[32];
        private readonly List<Collider> children = new List<Collider>();

        internal bool IsClear(PhysicsScene scene, Transform[] roots, Vector3 position, float radius,
            Transform layoutRoot = null, bool syncTransforms = true)
        {
            if (!scene.IsValid()) return false;
            if (layoutRoot == null && (roots == null || roots.Length == 0)) return true;
            if (syncTransforms) Physics.SyncTransforms();
            int count;
            do
            {
                count = scene.OverlapSphere(position, radius, overlaps, ~0, QueryTriggerInteraction.Ignore);
                if (count < overlaps.Length) break;
                Array.Resize(ref overlaps, checked(overlaps.Length * 2));
            } while (true);
            for (int i = 0; i < count; i++)
            {
                var hit = overlaps[i].transform;
                if (layoutRoot != null && hit.IsChildOf(layoutRoot)) return false;
                if (roots == null) continue;
                foreach (Transform root in roots)
                    if (root != null && hit.IsChildOf(root)) return false;
            }
            return true;
        }

        internal void Collect(Transform[] roots, Transform layoutRoot, List<Collider> result)
        {
            result.Clear();
            CollectRoot(layoutRoot, result);
            if (roots == null) return;
            foreach (var root in roots) CollectRoot(root, result);
        }

        private void CollectRoot(Transform root, List<Collider> result)
        {
            if (root == null || !root.gameObject.activeInHierarchy) return;
            root.GetComponentsInChildren(false, children);
            foreach (var collider in children)
                if (collider.enabled && !collider.isTrigger) result.Add(collider);
            children.Clear();
        }
    }
}
