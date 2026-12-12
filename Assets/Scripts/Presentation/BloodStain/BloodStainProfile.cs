using System;
using UnityEngine;

namespace MarblesECS.Presentation
{
    [Serializable]
    public sealed class BloodStainProfile
    {
        [Tooltip("关闭后释放血迹和绘制资源。重新开启时从干净盘面开始。")]
        public bool Enabled = true;
        [Tooltip("包含盘面上表面的机台网格，使用其第一个 URP/Lit 材质。")]
        public MeshRenderer BoardRenderer;
        public Shader SurfaceShader;
        public Shader BrushShader;

        [Range(256, 4096)] public int MaskResolution = 1024;
        [Tooltip("笔刷宽度占血珠直径的比例。")]
        [Range(.3f, .5f)] public float BrushWidth = .35f;
        [Range(0, .35f)] public float WidthVariation = .2f;
        [Range(0, .3f)] public float EdgeNoise = .14f;
        [Tooltip("每移动四分之一个笔刷宽度时，中心处沉积的浓度。")]
        [Range(0, 1)] public float DepositStrength = .12f;
        [Tooltip("叠加到最浓时的着色上限，调低可让血珠、数字和盘面纹理更清楚。")]
        [Range(0, 1)] public float MaxOpacity = .58f;
        [Range(0, 1)] public float BrushWetness = 1;
        [ColorUsage(false)] public Color BloodColor = new Color32(120, 21, 29, 255);
        [Range(.5f, 1)] public float WetSmoothness = .9f;
    }
}
