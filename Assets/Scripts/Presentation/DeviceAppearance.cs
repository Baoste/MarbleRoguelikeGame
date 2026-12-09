using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarblesECS.Presentation
{
    [Flags]
    internal enum DeviceOutlineReason { Hover = 1, ValidPlacement = 2, InvalidPlacement = 4 }

    [DisallowMultipleComponent]
    internal sealed class DeviceAppearance : MonoBehaviour
    {
        private static readonly int Durability01 = Shader.PropertyToID("_Durability01");
        private static readonly int DamageMask = Shader.PropertyToID("_DamageMask");
        private static readonly int DamageSettings = Shader.PropertyToID("_DamageSettings");
        private static readonly int DamageColor = Shader.PropertyToID("_DamageColor");
        private static readonly int DamageBrightness = Shader.PropertyToID("_DamageBrightness");
        private static readonly int DamageRoughness = Shader.PropertyToID("_DamageRoughness");
        private static readonly Color ValidOutline = new Color(.2f, 1f, .35f);
        private static readonly Color InvalidOutline = new Color(1f, .15f, .12f);
        private static readonly List<Material> materialScratch = new List<Material>();
        private static MaterialPropertyBlock wearBlock;

        private MeshRenderer[] sources;
        private readonly List<MeshRenderer> wearRenderers = new List<MeshRenderer>();
        private DeviceWearProfile profile;
        private Texture2D mask;
        private float tiling;
        private DeviceWearProjection projection;
        private float durability = -1f;
        private DeviceWearProfile.Stage stage;
        private bool hasWearBlock, wearFailed, outlineFailed;
        private DeviceOutlineReason requestedOutline;
        private QuickOutline outline;

        internal void Initialize(DeviceWearOverride settings)
        {
            Release();
            sources = GetComponentsInChildren<MeshRenderer>(true);
            profile = DeviceWearProfile.Default;
            if (!profile) return;
            mask = settings && settings.Mask ? settings.Mask : profile.Mask;
            projection = settings ? settings.Projection(profile) : profile.Projection;
            tiling = settings ? settings.Tiling(profile, projection) : profile.Tiling(projection);
            if (!mask) return;

            foreach (var source in sources)
            {
                source.GetSharedMaterials(materialScratch);
                foreach (var material in materialScratch)
                {
                    if (!material || !material.shader || !material.shader.isSupported ||
                        !material.HasProperty(Durability01) || !material.HasProperty(DamageSettings)) continue;
                    wearRenderers.Add(source);
                    break;
                }
            }
            materialScratch.Clear();
        }

        internal void SetDurability(int limit, int remaining)
        {
            float value = limit < 0 ? 1f : limit == 0 ? 0f : Mathf.Clamp01((float)remaining / limit);
            if (durability == value) return;
            durability = value;
            stage = profile ? profile.Evaluate(value) : default;
            if (!wearFailed && wearRenderers.Count != 0)
            {
                try { ApplyWear(); }
                catch (Exception error)
                {
                    wearFailed = true;
                    Debug.LogException(error, this);
                }
            }
            ApplyOutline();
        }

        private void ApplyWear()
        {
            if (durability >= 1f)
            {
                ClearWear();
                return;
            }
            wearBlock ??= new MaterialPropertyBlock();
            wearBlock.Clear();
            wearBlock.SetFloat(Durability01, durability);
            if (stage.Amount > 0f)
            {
                wearBlock.SetTexture(DamageMask, mask);
                wearBlock.SetVector(DamageSettings, new Vector4(stage.MaskCutoff, stage.Amount, tiling, (float)projection));
                wearBlock.SetColor(DamageColor, stage.Tint);
                wearBlock.SetFloat(DamageBrightness, stage.Brightness);
                wearBlock.SetFloat(DamageRoughness, stage.Roughness);
            }
            hasWearBlock = true;
            foreach (var renderer in wearRenderers)
                if (renderer) renderer.SetPropertyBlock(wearBlock);
        }

        private void ClearWear()
        {
            if (!hasWearBlock) return;
            // DeviceView owns these freshly copied renderers and their property blocks.
            foreach (var renderer in wearRenderers)
                if (renderer) renderer.SetPropertyBlock(null);
            hasWearBlock = false;
        }

        internal void SetOutline(DeviceOutlineReason reason, bool enabled) =>
            SetOutlineRequests(enabled ? requestedOutline | reason : requestedOutline & ~reason);

        internal void SetPlacementOutline(bool valid) =>
            SetOutlineRequests((requestedOutline & ~(DeviceOutlineReason.ValidPlacement | DeviceOutlineReason.InvalidPlacement)) |
                (valid ? DeviceOutlineReason.ValidPlacement : DeviceOutlineReason.InvalidPlacement));

        private void SetOutlineRequests(DeviceOutlineReason requests)
        {
            if (requestedOutline == requests) return;
            requestedOutline = requests;
            ApplyOutline();
        }

        private void ApplyOutline()
        {
            if (sources == null || outlineFailed) return;
            try
            {
                if ((requestedOutline & DeviceOutlineReason.InvalidPlacement) != 0) ShowOutline(InvalidOutline);
                else if ((requestedOutline & DeviceOutlineReason.ValidPlacement) != 0) ShowOutline(ValidOutline);
                else if ((requestedOutline & DeviceOutlineReason.Hover) != 0) ShowOutline(QuickOutline.HoverColor);
                else if (stage.OutlineMax > 0f && stage.OutlineColor.a > 0f)
                    ShowOutline(stage.OutlineColor, Mathf.Min(stage.OutlineMin, stage.OutlineMax), stage.OutlineMax, stage.OutlineFrequency);
                else outline?.SetVisible(false);
            }
            catch (Exception error) { DisableOutline(error); }
        }

        private void ShowOutline(Color color, float minimum = 1f, float maximum = 1f, float frequency = 0f)
        {
            outline ??= new QuickOutline(gameObject, sources);
            outline.Show(color, new Vector4(minimum, maximum, frequency, 0f));
        }

        internal void RefreshOutlineVisibility()
        {
            try { outline?.RefreshVisibility(); }
            catch (Exception error) { DisableOutline(error); }
        }

        private void DisableOutline(Exception error)
        {
            outlineFailed = true;
            outline?.Dispose();
            outline = null;
            Debug.LogException(error, this);
        }

        internal void Release()
        {
            outline?.Dispose();
            outline = null;
            ClearWear();
            wearRenderers.Clear();
            sources = null;
            profile = null;
            mask = null;
            durability = -1f;
            stage = default;
            requestedOutline = default;
            wearFailed = outlineFailed = false;
        }

        private void OnEnable() => RefreshOutlineVisibility();
        private void OnDestroy() => Release();
    }
}
