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
        private MarbleAppearanceResource resource;
        private GameObject typeView;
        private MarbleShellView shellView;
        private MarbleTrailView trailView;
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
            ClearType();
        }

        internal void ClearType()
        {
            if (shellView != null) shellView.Clear();
            if (trailView != null) trailView.Clear();
        }

        internal void ShowType(MarbleAppearanceResource appearance, MarbleShell shell)
        {
            if (typeView == null || resource != appearance)
            {
                if (typeView != null)
                {
                    ClearType();
                    Destroy(typeView);
                }
                typeView = Instantiate(appearance.Prefab, transform, false);
                shellView = typeView.GetComponent<MarbleShellView>();
                trailView = typeView.GetComponent<MarbleTrailView>();
                resource = appearance;
            }
            if (shellView != null) shellView.Show(shell, resource.LuaSource);
            if (trailView != null) trailView.Show(shell.TypeId, resource.LuaSource);
        }

        internal void ChangeShell(MarbleShell shell, int previous)
        {
            if (shellView != null && shellView.isActiveAndEnabled) shellView.Change(shell, previous);
        }
        internal void ChangePassiveBounce(float seconds)
        {
            if (trailView != null && trailView.isActiveAndEnabled) trailView.ChangePassiveBounce(seconds);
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
    public sealed partial class MarblePhysicsBridge : IMarbleAppearanceSink, IMarbleTypeAppearanceSink
    {
        private readonly Dictionary<string, MarbleAppearanceResource> typeAppearances = new Dictionary<string, MarbleAppearanceResource>();
        internal Func<string, MarbleAppearanceResource> LoadTypeAppearance { get; set; } = MarbleAppearanceResource.Load;

        public bool SetAppearance(MarbleKey key, string label, Color color)
        {
            if (!bodies.TryGetValue(key, out var body) || body == null) return false;
            if (!createVisuals) return true;
            var view = body.GetComponent<MarbleAppearanceView>();
            if (view == null) view = body.gameObject.AddComponent<MarbleAppearanceView>();
            view.Apply(label, color); return true;
        }

        void IMarbleTypeAppearanceSink.SetTypeAppearance(MarbleKey key, MarbleShell shell, int? previous)
        {
            if (!createVisuals || !bodies.TryGetValue(key, out var body) || body == null) return;
            var view = body.GetComponent<MarbleAppearanceView>();
            if (previous.HasValue)
            {
                if (view != null) view.ChangeShell(shell, previous.Value);
                return;
            }
            string typeId = shell.TypeId;
            if (!typeAppearances.TryGetValue(typeId, out var resource))
            {
                typeAppearances.Add(typeId, null);
                typeAppearances[typeId] = resource = LoadTypeAppearance(typeId);
            }
            // Surface-only types reuse the pooled body and renderer. No child, script instance
            // or per-marble material is needed for a shader-driven appearance.
            body.SetSurfaceMaterial(resource?.SurfaceMaterial);
            if (resource == null || resource.SurfaceMaterial != null)
            {
                view?.ClearType();
                return;
            }
            if (view == null) view = body.gameObject.AddComponent<MarbleAppearanceView>();
            view.ShowType(resource, shell);
        }

        void IMarbleTypeAppearanceSink.SetPassiveBounceAppearance(MarbleKey key, float seconds)
        {
            if (createVisuals && bodies.TryGetValue(key, out var body) && body != null)
                body.GetComponent<MarbleAppearanceView>()?.ChangePassiveBounce(seconds);
        }
    }
}
