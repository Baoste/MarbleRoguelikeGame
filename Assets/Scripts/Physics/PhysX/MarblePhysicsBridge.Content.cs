using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarblesECS.PhysX
{
    public sealed partial class MarblePhysicsBridge : IMarblePhysicsCommands, IMarbleDeviceUsageSink, IMarbleDeviceInteractionSink, IMarbleDeviceRotation, IMarbleDeviceEffectSink
    {
        private RaycastHit[] pinHits = new RaycastHit[64];
        private readonly IComparer<RaycastHit> pinHitOrder = Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));
        private readonly HashSet<int> nearbyPiercePins = new HashSet<int>();
        private readonly Collider[] moveOverlaps = new Collider[32];
        private readonly Dictionary<Collider, Renderer[]> brokenPins = new Dictionary<Collider, Renderer[]>();
        private readonly IterationBuffer<KeyValuePair<MarbleKey, MarbleBody>> orderedFieldBodies = new IterationBuffer<KeyValuePair<MarbleKey, MarbleBody>>();
        private readonly IterationBuffer<DeviceBody> fieldDevices = new IterationBuffer<DeviceBody>();
        private Func<int, bool> deviceAvailable;
        private Func<int, MarbleKey, bool> useDevice;
        private Action<MarbleKey, int> recordDeviceEffect;

        private bool IsClearOfMarbles(BoundingSphere placement)
        {
            foreach (var view in bodies.Values)
                if (TryGetPlacementMarble(view, out var marble) && PlacementOverlapsMarble(placement, marble))
                    return false;
            return true;
        }

        internal void CollectPlacementMarbles(List<BoundingSphere> result)
        {
            result.Clear();
            foreach (var view in bodies.Values)
                if (TryGetPlacementMarble(view, out var marble)) result.Add(marble);
        }

        private static bool TryGetPlacementMarble(MarbleBody view, out BoundingSphere marble)
        {
            marble = default;
            if (view == null || view.Suspended || !view.gameObject.activeInHierarchy) return false;
            marble = new BoundingSphere(view.Body.position, view.Radius);
            return true;
        }

        internal static bool PlacementOverlapsMarble(BoundingSphere placement, BoundingSphere marble)
        {
            float distance = placement.radius + marble.radius;
            return (marble.position - placement.position).sqrMagnitude < distance * distance;
        }

        public void BindDeviceEffect(Action<MarbleKey, int> recordEffect) { recordDeviceEffect = recordEffect; }
        private Func<int, bool> canCompleteDevice;
        public void BindDeviceInteraction(Func<int, bool> canComplete) { canCompleteDevice = canComplete; }
        public bool TrySetDeviceYaw(int instanceId, float degrees)
        {
            if (!MarbleRules.IsFinite(degrees)) return false;
            if (!TryGetDeviceBody(instanceId, out var device)) return false;
            device.SetYaw(degrees);
            return true;
        }
        public void BindDeviceUsage(Func<int, bool> available, Func<int, MarbleKey, bool> tryUse)
        { deviceAvailable = available; useDevice = tryUse; RefreshDeviceAvailability(); }
        public void RefreshDeviceAvailability()
        {
            foreach (var device in contentDevices)
                if (device != null)
                    device.SetGameplayEnabled(deviceAvailable?.Invoke(device.InstanceId) ?? true);
        }
        public bool TryGetDevicePose(int instanceId, out DevicePose pose)
        {
            if (TryGetDeviceBody(instanceId, out var device))
            { pose = new DevicePose { Position = device.transform.position, Forward = device.Forward, Up = device.Up, Radius = device.Radius }; return true; }
            pose = default; return false;
        }
        public bool TryMove(MarbleKey key, Vector3 position, Vector3 velocity)
        {
            if (!bodies.TryGetValue(key, out var view) || view == null || view.Suspended || !Finite(position) || !Finite(velocity)) return false;
            // Reject an obstructed exit; never teleport inside solid geometry.
            int count = physicsScene.OverlapSphere(position, view.Radius, moveOverlaps, ~0, QueryTriggerInteraction.Ignore);
            if (count == moveOverlaps.Length) return false;
            for (int i = 0; i < count; i++)
                if (moveOverlaps[i] != null && moveOverlaps[i].attachedRigidbody != view.Body) return false;
            view.Body.position = position;
            view.Body.velocity = Vector3.ClampMagnitude(velocity, view.Settings.MaxSpeed > 0 ? view.Settings.MaxSpeed : 100);
            view.PreviousPosition = position;
            view.InsideDevices.Clear();
            view.Body.WakeUp(); return true;
        }
        public void SetProperties(MarbleKey key, MarblePhysicalSettings settings)
        {
            if (!bodies.TryGetValue(key, out var view) || view == null) return;
            view.HasSettings = true; view.Settings = settings;
            if (view.Radius != settings.Radius)
            { view.Radius = settings.Radius; view.transform.localScale = Vector3.one * (settings.Radius * 2); }
            if (view.Body.mass != settings.Mass) view.Body.mass = settings.Mass;
            if (view.Body.useGravity) view.Body.useGravity = false;
            if (view.RuntimeMaterial != null)
            {
                view.RuntimeMaterial.bounciness = Mathf.Clamp01(settings.Bounce);
                view.RuntimeMaterial.dynamicFriction = settings.Friction;
                view.RuntimeMaterial.staticFriction = settings.Friction;
            }
        }
        public bool TrySetVelocity(MarbleKey key, Vector3 velocity)
        {
            if (!bodies.TryGetValue(key, out var view) || view == null || view.Suspended || !Finite(velocity)) return false;
            view.Body.velocity = Vector3.ClampMagnitude(velocity, view.Settings.MaxSpeed > 0 ? view.Settings.MaxSpeed : 100);
            view.Body.WakeUp(); return true;
        }
        private void BeforeContentSubstep(float dt)
        {
            using var ordered = orderedFieldBodies.Read(bodyMembershipVersion, bodies, static (source, items) =>
            {
                foreach (var pair in source) items.Add(pair);
                if (items.Count > 1) items.Sort((a, b) => a.Key.Sequence.CompareTo(b.Key.Sequence));
            });
            foreach (var member in ordered.Items)
            {
                var view = member.Value;
                if (view == null || view.Suspended || view.Bridge != this || !view.Key.Equals(member.Key)) continue;
                view.StepDevices.Clear();
                view.StepFields.Clear();
                view.BeforeVelocity = view.Body.velocity;
                if (!view.HasSettings) continue;
                Vector3 acceleration = Physics.gravity * view.Settings.Gravity;
                Vector3 fieldForce = Vector3.zero;
                // The current ball keeps its field membership. Later balls see placement changes.
                using var fields = fieldDevices.Read(fieldMembershipVersion, contentDevices, static (source, items) =>
                {
                    foreach (var device in source)
                        if (device != null && device.Script != null && (device.Script.Callbacks & DeviceLuaCallbacks.Field) != 0)
                            items.Add(device);
                });
                foreach (var device in fields.Items)
                {
                    if (device == null || device.Bridge != this || !device.isActiveAndEnabled || !device.GameplayEnabled) continue;
                    var script = device.Script;
                    if (script == null || script.IsDisposed || (script.Callbacks & DeviceLuaCallbacks.Field) == 0) continue;
                    var api = new DeviceFieldContext(device, view, dt, this);
                    using var scope = deviceCallbacks?.BeginCallback();
                    try { script.Invoke("OnField", api); }
                    catch (DeviceLuaException error) { Debug.LogException(error); }
                    finally { api.Close(); }
                    if (api.Force.sqrMagnitude > 0)
                    {
                        if (!view.ActiveFields.Contains(device.InstanceId)) recordDeviceEffect?.Invoke(view.Key, device.InstanceId);
                        view.StepFields.Add(device.InstanceId);
                    }
                    fieldForce += api.Force;
                }
                view.ActiveFields.Clear(); view.ActiveFields.UnionWith(view.StepFields);
                view.Body.AddForce(acceleration * dt, ForceMode.VelocityChange);
                view.Body.AddForce(Vector3.ClampMagnitude(fieldForce, 100) * dt, ForceMode.Impulse);
                PreparePiercing(view, dt);
            }
        }

        internal bool TryUseField(DeviceBody device, MarbleBody view)
        {
            bool accepted = view.ActiveFields.Contains(device.InstanceId) || (useDevice?.Invoke(device.InstanceId, view.Key) ?? true);
            if (accepted) view.StepFields.Add(device.InstanceId);
            return accepted;
        }
        private void AfterContentSubstep()
        {
            foreach (var view in bodies.Values)
            {
                if (view == null || view.Suspended) continue;
                if (view.HasSettings) view.Body.velocity = Vector3.ClampMagnitude(view.Body.velocity, view.Settings.MaxSpeed);
                ReportLinkCrossings(view);
                view.InsideDevices.Clear();
                view.InsideDevices.UnionWith(view.StepDevices);
            }
        }
        private void PreparePiercing(MarbleBody view, float dt)
        {
            var sphere = view.GetComponent<SphereCollider>();
            for (int i = view.IgnoredPins.Count - 1; i >= 0; i--)
            {
                var pin = view.IgnoredPins[i];
                if (pin == null) { view.IgnoredPins.RemoveAt(i); continue; }
                if ((pin.ClosestPoint(view.Body.position) - view.Body.position).sqrMagnitude > (view.Radius + .02f) * (view.Radius + .02f))
                { Physics.IgnoreCollision(sphere, pin, false); view.IgnoredPins.RemoveAt(i); }
            }
            if (view.Settings.PierceCount <= 0 && view.Settings.PierceChance <= 0) return;
            Vector3 velocity = view.Body.velocity;
            int count;
            do
            {
                count = physicsScene.SphereCast(view.Body.position, view.Radius, velocity.normalized, pinHits,
                    velocity.magnitude * dt + .01f, ~0, QueryTriggerInteraction.Ignore);
                if (count < pinHits.Length) break;
                Array.Resize(ref pinHits, pinHits.Length * 2);
            } while (true);
            if (count > 1) Array.Sort(pinHits, 0, count, pinHitOrder);
            nearbyPiercePins.Clear();
            for (int i = 0; i < count; i++)
            {
                var collider = pinHits[i].collider;
                var pin = collider.GetComponentInParent<MarblePin>();
                if (pin == null || !pin.enabled || pin.ScoreMultiplier != 1 || pin.RushChanceAdd != 0 || collider.GetComponentInParent<DeviceBody>() != null) continue;
                int id = collider.GetInstanceID(); nearbyPiercePins.Add(id);
                if (!view.PierceAttempts.Add(id) || view.IgnoredPins.Contains(collider)) continue;
                bool useCount = view.Settings.PierceCount > 0;
                if (!useCount && !MarbleRules.Roll(ref view.PhysicsRandom, view.Settings.PierceChance)) continue;
                Physics.IgnoreCollision(sphere, collider, true); view.IgnoredPins.Add(collider);
                if (useCount)
                {
                    view.Settings.PierceCount--;
                    Report(new MarbleContact { Key = view.Key, TargetId = pin.TargetId, Kind = MarbleContactKind.Pierced, Multiplier = 1, Position = view.Body.position });
                }
                Report(new MarbleContact { Key = view.Key, TargetId = pin.TargetId, Kind = MarbleContactKind.Pin, Multiplier = 1, Position = view.Body.position });
            }
            view.PierceAttempts.IntersectWith(nearbyPiercePins);
        }
        internal void ReportDevice(MarbleBody view, DeviceBody device, ContactPoint? impact = null)
        {
            // Contact-dependent status lifetimes also need devices without an OnContact Lua handler.
            if (view.Suspended || device == null || device.Bridge != this || !device.isActiveAndEnabled || !device.GameplayEnabled) return;
            view.StepDevices.Add(device.InstanceId);
            if (!view.InsideDevices.Add(device.InstanceId)) return;
            var contact = device.Contact(view.Key, view.Body.position, view.Body.velocity.magnitude);
            if (impact.HasValue)
            {
                contact.HasImpact = true;
                contact.Position = impact.Value.point;
                contact.Normal = impact.Value.normal;
                contact.IncomingVelocity = view.BeforeVelocity;
            }
            Report(contact, device);
        }
        private void ReportLinkCrossings(MarbleBody view)
        {
            for (int i = 0; i < contentDevices.Count; i++)
            {
                var a = contentDevices[i];
                if (a == null || !a.isActiveAndEnabled || !a.GameplayEnabled || string.IsNullOrEmpty(a.LinkGroup)) continue;
                for (int j = i + 1; j < contentDevices.Count; j++)
                {
                    var b = contentDevices[j];
                    if (b == null || !b.isActiveAndEnabled || !b.GameplayEnabled || b.LinkGroup != a.LinkGroup) continue;
                    Vector3 line = b.transform.position - a.transform.position;
                    float length = line.magnitude;
                    if (length > a.Range || length < .001f) continue;
                    Vector3 across = Vector3.Cross(a.Up, line / length);
                    float previous = Vector3.Dot(view.PreviousPosition - a.transform.position, across);
                    float current = Vector3.Dot(view.Body.position - a.transform.position, across);
                    if (previous * current >= 0) continue;
                    Vector3 crossing = Vector3.Lerp(view.PreviousPosition, view.Body.position, previous / (previous - current));
                    float along = Vector3.Dot(crossing - a.transform.position, line / length);
                    if (along < 0 || along > length || Math.Abs(Vector3.Dot(crossing - a.transform.position, a.Up)) > view.Radius + .5f) continue;
                    var contact = a.Contact(view.Key, crossing, view.Body.velocity.magnitude);
                    contact.LinkKey = MarbleContact.LinkId(a.InstanceId, b.InstanceId);
                    Report(contact);
                }
            }
        }
        public void BreakPinsOnCross(int instanceId)
        {
            if (!TryGetDevicePose(instanceId, out var pose)) return;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var pin in root.GetComponentsInChildren<MarblePin>())
                {
                    if (pin.ScoreMultiplier != 1 || pin.RushChanceAdd != 0 || pin.GetComponentInParent<DeviceBody>() != null) continue;
                    Vector3 offset = Vector3.ProjectOnPlane(pin.transform.position - pose.Position, pose.Up);
                    float z = Vector3.Dot(offset, pose.Forward), x = Vector3.Dot(offset, Vector3.Cross(pose.Up, pose.Forward));
                    foreach (var collider in pin.GetComponentsInChildren<Collider>())
                    {
                        float tolerance = collider.bounds.extents.magnitude + .025f;
                        if (Math.Abs(Math.Abs(x) - Math.Abs(z)) > tolerance) continue;
                        BreakPin(collider);
                    }
                }
        }
        private void BreakPin(Collider collider)
        {
            if (!collider.enabled || brokenPins.ContainsKey(collider)) return;
            collider.enabled = false;
            var visible = new List<Renderer>();
            foreach (var renderer in collider.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled) continue;
                visible.Add(renderer);
                renderer.enabled = false;
            }
            brokenPins.Add(collider, visible.ToArray());
        }

        public void RestorePins()
        {
            foreach (var item in brokenPins)
            {
                if (item.Key != null) item.Key.enabled = true;
                foreach (var renderer in item.Value)
                    if (renderer != null) renderer.enabled = true;
            }
            brokenPins.Clear();
        }
    }
}
