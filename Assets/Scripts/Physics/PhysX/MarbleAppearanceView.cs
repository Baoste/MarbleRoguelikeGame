using TMPro;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarblesECS.PhysX
{
    /// <summary>Reusable numbered/coloured ball presentation, restored when a pooled body is reused.</summary>
    internal sealed class MarbleAppearanceView : MonoBehaviour
    {
        private Renderer surface;
        private MaterialPropertyBlock original, tinted;
        private TextMeshPro label;
        private MarbleShellResource shellResource;
        private MarbleShellView shellView;
        internal void Apply(string text, Color color)
        {
            if (surface == null)
            {
                surface = GetComponent<Renderer>();
                original = new MaterialPropertyBlock(); tinted = new MaterialPropertyBlock();
                if (surface != null) surface.GetPropertyBlock(original);
            }
            if (surface != null)
            { surface.GetPropertyBlock(tinted); tinted.SetColor("_BaseColor", color); tinted.SetColor("_Color", color); surface.SetPropertyBlock(tinted); }
            if (label == null)
            {
                var go = new GameObject("BallLabel"); go.transform.SetParent(transform, false);
                label = go.AddComponent<TextMeshPro>(); label.fontSize = 6; label.alignment = TextAlignmentOptions.Center;
                label.enableWordWrapping = false; label.color = Color.white; label.rectTransform.sizeDelta = Vector2.one;
            }
            label.text = text; label.gameObject.SetActive(text.Length > 0); PositionLabel();
        }
        internal void ResetAppearance()
        {
            if (surface != null && original != null) surface.SetPropertyBlock(original);
            if (label != null) label.gameObject.SetActive(false);
            if (shellView != null) shellView.Clear();
        }

        internal void ShowShell(MarbleShellResource resource, MarbleShell shell)
        {
            if (shellView == null || shellResource != resource)
            {
                if (shellView != null)
                {
                    shellView.Clear();
                    Destroy(shellView.gameObject);
                }
                shellView = Instantiate(resource.Prefab, transform, false).GetComponent<MarbleShellView>();
                shellResource = resource;
            }
            shellView.Show(shell, resource.LuaSource);
        }

        internal void ChangeShell(MarbleShell shell, int previous)
        {
            if (shellView != null && shellView.isActiveAndEnabled) shellView.Change(shell, previous);
        }
        private void LateUpdate() { if (label != null && label.gameObject.activeSelf) PositionLabel(); }
        private void PositionLabel()
        {
            var camera = Camera.main;
            if (camera == null) { label.transform.localPosition = Vector3.up * .55f; return; }
            var toward = (camera.transform.position - transform.position).normalized;
            label.transform.position = transform.position + toward * transform.lossyScale.x * .56f;
            label.transform.rotation = Quaternion.LookRotation(-toward, camera.transform.up);
        }
    }
    public sealed partial class MarblePhysicsBridge : IMarbleAppearanceSink, IMarbleShellAppearanceSink
    {
        private readonly Dictionary<string, MarbleShellResource> shellAppearances = new Dictionary<string, MarbleShellResource>();
        internal Func<string, MarbleShellResource> LoadShellAppearance { get; set; } = MarbleShellResource.Load;

        public bool SetAppearance(MarbleKey key, string label, Color color)
        {
            if (!bodies.TryGetValue(key, out var body) || body == null) return false;
            if (!createVisuals) return true;
            var view = body.GetComponent<MarbleAppearanceView>();
            if (view == null) view = body.gameObject.AddComponent<MarbleAppearanceView>();
            view.Apply(label, color); return true;
        }

        void IMarbleShellAppearanceSink.SetShellAppearance(MarbleKey key, MarbleShell shell, int? previous)
        {
            if (!createVisuals || !bodies.TryGetValue(key, out var body) || body == null) return;
            var view = body.GetComponent<MarbleAppearanceView>();
            if (previous.HasValue)
            {
                if (view != null) view.ChangeShell(shell, previous.Value);
                return;
            }
            string typeId = shell.TypeId;
            if (!shellAppearances.TryGetValue(typeId, out var resource))
            {
                shellAppearances.Add(typeId, null);
                shellAppearances[typeId] = resource = LoadShellAppearance(typeId);
            }
            if (resource == null) return;
            if (view == null) view = body.gameObject.AddComponent<MarbleAppearanceView>();
            view.ShowShell(resource, shell);
        }
    }
}
