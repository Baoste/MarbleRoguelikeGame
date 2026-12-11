using System;
using UnityEngine;

namespace MarblesECS.Presentation
{
    internal enum DeviceWearProjection { Triplanar, UV }

    [CreateAssetMenu(menuName = "Marbles ECS/Device Wear Profile")]
    public sealed class DeviceWearProfile : ScriptableObject
    {
        [SerializeField] private Texture2D damageMask;
        [SerializeField] private DeviceWearProjection projection;
        [SerializeField, Min(.001f)] private float triplanarTiling = 2f;
        [SerializeField, Min(.001f)] private float uvTiling = 1f;

        [Header("Remaining durability thresholds")]
        [SerializeField, Range(0f, 1f)] private float intactAt = .75f;
        [SerializeField, Range(0f, 1f)] private float mediumAt = .5f;
        [SerializeField, Range(0f, 1f)] private float heavyAt = .25f;
        [SerializeField, Range(0f, 1f)] private float criticalAt = .1f;

        [SerializeField] private Stage light = new Stage(.80f, .65f, new Color(.91f, .88f, .84f), .76f, .66f);
        [SerializeField] private Stage medium = new Stage(.60f, .78f, new Color(.83f, .78f, .72f), .66f, .77f);
        [SerializeField] private Stage heavy = new Stage(.39f, .89f, new Color(.75f, .69f, .66f), .57f, .87f)
        {
            WarningTint = new Color(1f, .09f, .05f, .85f)
        };
        [SerializeField] private Stage critical = new Stage(.19f, .96f, new Color(.65f, .60f, .59f), .48f, .94f)
        {
            WarningTint = new Color(1f, .06f, .035f, .97f)
        };

        private static DeviceWearProfile defaultProfile;
        internal static DeviceWearProfile Default => defaultProfile != null
            ? defaultProfile : (defaultProfile = Resources.Load<DeviceWearProfile>("DeviceWear/Default"));

        internal Texture2D Mask => damageMask;
        internal DeviceWearProjection Projection => projection;
        internal float Tiling(DeviceWearProjection mode) => mode == DeviceWearProjection.UV ? uvTiling : triplanarTiling;

        internal Stage Evaluate(float durability)
        {
            if (durability >= intactAt) return default;
            if (durability <= criticalAt) return critical;
            if (durability <= heavyAt) return heavy;
            return durability <= mediumAt ? medium : light;
        }

        private void OnValidate()
        {
            intactAt = Mathf.Clamp01(intactAt);
            mediumAt = Mathf.Clamp(mediumAt, 0f, intactAt);
            heavyAt = Mathf.Clamp(heavyAt, 0f, mediumAt);
            criticalAt = Mathf.Clamp(criticalAt, 0f, heavyAt);
        }

        [Serializable]
        internal struct Stage
        {
            [SerializeField, Range(0f, 1f)] internal float MaskCutoff;
            [SerializeField, Range(0f, 1f)] internal float Amount;
            [SerializeField, ColorUsage(false)] internal Color Tint;
            [SerializeField, Min(0f)] internal float Brightness;
            [SerializeField, Range(0f, 1f)] internal float Roughness;
            [SerializeField, Tooltip("Alpha controls how strongly the warning color tints the whole surface.")]
            internal Color WarningTint;

            internal Stage(float cutoff, float amount, Color tint, float brightness, float roughness)
            {
                MaskCutoff = cutoff;
                Amount = amount;
                Tint = tint;
                Brightness = brightness;
                Roughness = roughness;
                WarningTint = Color.clear;
            }
        }
    }
}
