using System;
using System.Collections.Generic;
using MarblesECS.PhysX;
using UnityEngine;

namespace MarblesECS.Presentation
{
    internal sealed class DevicePresentation : IDisposable
    {
        private readonly MarblePhysicsBridge bridge;
        private readonly SimulationContext context;
        private readonly Dictionary<int, (DeviceBody Body, DeviceViewHandle Model)> models =
            new Dictionary<int, (DeviceBody, DeviceViewHandle)>();
        private readonly Dictionary<int, DeviceViewHandle> transients = new Dictionary<int, DeviceViewHandle>();
        private readonly List<int> removed = new List<int>();
        private readonly HashSet<int> changedDurability = new HashSet<int>();
        private readonly Dictionary<DeviceBody, MarbleContact> pendingImpacts = new Dictionary<DeviceBody, MarbleContact>();
        private int revision = -1;
        private int round = -1;
        private bool impactFeedbackActive;

        internal DevicePresentation(MarblePhysicsBridge bridge, SimulationContext context, bool listenForImpacts = true)
        {
            this.bridge = bridge;
            this.context = context;
            context.ChangedDeviceDurability = changedDurability;
            SetImpactFeedbackActive(listenForImpacts);
        }

        internal DeviceViewHandle GetView(int id) => models.TryGetValue(id, out var entry) ? entry.Model : null;
        internal GameObject GetModel(int id) => GetView(id)?.Root;

        internal void Sync()
        {
            SyncModels();
            PlayPendingImpacts();
            var active = context.Transients;
            if (transients.Count == 0 && active.Count == 0) return;
            removed.Clear();
            foreach (var pair in transients)
                if (!active.Contains(pair.Key)) removed.Add(pair.Key);
            foreach (int id in removed)
            {
                transients[id]?.Dispose();
                transients.Remove(id);
            }
            double time = context.Round.Time;
            foreach (var item in active.Items)
            {
                if (string.IsNullOrEmpty(item.NodePath)) continue;
                if (!transients.TryGetValue(item.Id, out var visual))
                {
                    visual = CreateTransient(item, time);
                    transients.Add(item.Id, visual);
                }
                if (visual?.Root != null) visual.Root.transform.position = item.PositionAt(time);
            }
        }

        internal void SyncModels()
        {
            if (revision != bridge.DeviceRevision) SyncLayout();
            int currentRound = context.Round.RoundId;
            if (round != currentRound)
            {
                round = currentRound;
                foreach (var entry in models)
                {
                    StopImpact(entry.Value.Model);
                    SyncDurability(entry.Key, entry.Value.Model);
                }
            }
            else
            {
                foreach (int id in changedDurability) SyncDurability(id, GetView(id));
            }
            changedDurability.Clear();
        }

        internal void SetImpactFeedbackActive(bool active)
        {
            if (impactFeedbackActive == active) return;
            impactFeedbackActive = active;
            if (active) bridge.DeviceContacted += QueueImpact;
            else
            {
                bridge.DeviceContacted -= QueueImpact;
                pendingImpacts.Clear();
                foreach (var entry in models.Values) StopImpact(entry.Model);
            }
        }

        // Multiple contacts with the same device in one frame share one visual response.
        private void QueueImpact(DeviceBody body, MarbleContact contact) => pendingImpacts[body] = contact;

        private void PlayPendingImpacts()
        {
            foreach (var pair in pendingImpacts)
            {
                var body = pair.Key;
                if (pair.Value.Key.RoundId != round || body == null || !body.isActiveAndEnabled ||
                    !models.TryGetValue(body.InstanceId, out var entry) || entry.Body != body) continue;
                var feedback = entry.Model?.ImpactFeedback;
                if (feedback != null) feedback.PlayImpact();
            }
            pendingImpacts.Clear();
        }

        private static void StopImpact(DeviceViewHandle view)
        {
            var feedback = view?.ImpactFeedback;
            if (feedback != null) feedback.StopImpact();
        }

        private void SyncLayout()
        {
            removed.Clear();
            foreach (var pair in models)
                if (!bridge.TryGetDeviceBody(pair.Key, out var body) || body != pair.Value.Body)
                    removed.Add(pair.Key);
            foreach (int id in removed)
            {
                ReleaseModel(models[id]);
                models.Remove(id);
            }
            foreach (var body in bridge.PlacedDeviceBodies)
                if (body != null && !models.ContainsKey(body.InstanceId))
                    models.Add(body.InstanceId, (body, CreateModel(body)));
            revision = bridge.DeviceRevision;
        }

        private void SyncDurability(int id, DeviceViewHandle view)
        {
            if (view?.Appearance == null || !context.TryGetDevice(id, out _, out var device, pruneStale: false) || !device.Placed) return;
            view.Appearance.SetDurability(DeviceDurabilitySystem.Limit(context, device), DeviceDurabilitySystem.Remaining(context, device));
        }

        private DeviceViewHandle CreateModel(DeviceBody body)
        {
            DeviceViewHandle view = null;
            try
            {
                view = DeviceView.CreateModel(body.Resource.Prefab.transform, body.transform, "Device Model");
                body.Script?.AttachPresentation(body.gameObject, view.Root.transform);
                if (!string.IsNullOrEmpty(body.LinkGroup))
                    view.Root.AddComponent<DeviceLinkView>().Initialize(body, bridge.PlacedDeviceBodies, GetModel);
                view.InitializeAppearance(body.Resource.Prefab);
                view.InitializeImpactFeedback(body.Resource.Prefab);
                SyncDurability(body.InstanceId, view);
                changedDurability.Remove(body.InstanceId);
                view.Root.SetActive(true);
                return view;
            }
            catch (Exception error)
            {
                view?.Dispose();
                Debug.LogException(error);
                return null;
            }
        }

        private DeviceViewHandle CreateTransient(DeviceTransientSystem.Item item, double time)
        {
            var model = GetModel(item.Source);
            var template = model != null ? model.transform.Find(item.NodePath) : null;
            if (template == null || template.GetComponentInChildren<MeshFilter>(true) == null) return null;
            var scale = model.transform.lossyScale;
            if (Mathf.Abs(scale.x * scale.y * scale.z) < 1e-12f) return null;
            DeviceViewHandle view = null;
            try
            {
                view = DeviceView.CreateModel(template, model.transform.parent, "TransientVisual " + item.Id);
                var worldScale = template.lossyScale;
                var transform = view.Root.transform;
                transform.localScale = new Vector3(worldScale.x / scale.x, worldScale.y / scale.y, worldScale.z / scale.z);
                transform.SetPositionAndRotation(item.PositionAt(time), template.rotation);
                view.Root.SetActive(true);
                return view;
            }
            catch (Exception error)
            {
                view?.Dispose();
                Debug.LogException(error);
                return null;
            }
        }

        private static void ReleaseModel((DeviceBody Body, DeviceViewHandle Model) entry)
        {
            if (entry.Body != null) entry.Body.Script?.AttachPresentation(entry.Body.gameObject, null);
            entry.Model?.Dispose();
        }

        public void Dispose()
        {
            SetImpactFeedbackActive(false);
            if (ReferenceEquals(context.ChangedDeviceDurability, changedDurability)) context.ChangedDeviceDurability = null;
            changedDurability.Clear();
            foreach (var view in transients.Values) view?.Dispose();
            foreach (var entry in models.Values) ReleaseModel(entry);
            transients.Clear();
            models.Clear();
            revision = -1;
        }
    }
}
