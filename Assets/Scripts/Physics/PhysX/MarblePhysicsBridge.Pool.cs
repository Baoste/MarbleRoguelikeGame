using UnityEngine;

namespace MarblesECS.PhysX
{
    public sealed partial class MarblePhysicsBridge
    {
        private MarbleBody TakeFromPool()
        {
            while (pool.Count > 0)
            {
                var view = pool.Pop();
                if (view != null) return view;
            }
            return null;
        }

        private void ReturnToPool(MarbleBody view)
        {
            RestoreHeldVisibility(view);
            view.SetSurfaceMaterial(null);
            view.GetComponent<MarbleAppearanceView>()?.ResetAppearance();
            if (view.Suspended && view.Body != null) view.Body.isKinematic = false;
            view.Suspended = false;
            foreach (var pin in view.IgnoredPins)
                if (pin != null) Physics.IgnoreCollision(view.GetComponent<SphereCollider>(), pin, false);
            view.IgnoredPins.Clear(); view.PierceAttempts.Clear(); view.InsideDevices.Clear(); view.StepDevices.Clear();
            view.ActiveFields.Clear(); view.StepFields.Clear();
            view.Settings = default;
            view.HasSettings = false;
            view.Bridge = null;
            view.Key = default;

            var collider = view.GetComponent<SphereCollider>();
            if (collider != null) collider.enabled = false;

            var body = view.Body;
            if (body != null)
            {
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                body.detectCollisions = false;
                body.isKinematic = true;
            }

            view.gameObject.SetActive(false);
            view.gameObject.name = "Marble (Pooled)";
            pool.Push(view);
        }

    }
}
