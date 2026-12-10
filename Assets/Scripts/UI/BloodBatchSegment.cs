using UnityEngine;

/// <summary>One metered length of the sight glass. The liquid mesh is a closed Y-axis cylinder.</summary>
internal sealed class BloodBatchSegment : MonoBehaviour
{
    [SerializeField] private MeshRenderer liquid;
    [SerializeField] private Transform collar;
    private static readonly int LiquidLength = Shader.PropertyToID("_Length");
    private static readonly int WarningLevel = Shader.PropertyToID("_WarningLevel");
    private static readonly int Current = Shader.PropertyToID("_Current");
    private MaterialPropertyBlock properties;
    private float span;

    internal void Configure(float offset, float length, Material material)
    {
        transform.localPosition = Vector3.right * offset;
        span = length;
        liquid.sharedMaterial = material;
        var scale = collar.localScale;
        scale.y = Mathf.Min(.017f, length * .065f);
        collar.localScale = scale;
    }

    internal void SetReading(float spent, int warning, bool current)
    {
        // Empty from the inlet. Moving the capped mesh keeps a real meniscus at the boundary.
        SetColumn(liquid, span * spent, span * (1 - spent), warning, current, ref properties);
    }

    internal static void SetColumn(MeshRenderer column, float start, float length, int warning,
        bool current, ref MaterialPropertyBlock block)
    {
        column.enabled = length > 0;
        var tube = column.transform;
        var scale = tube.localScale;
        scale.y = length * .5f;
        tube.localScale = scale;
        tube.localPosition = tube.localRotation * Vector3.up * (start + length * .5f);
        if (block == null) block = new MaterialPropertyBlock();
        block.SetFloat(LiquidLength, length);
        block.SetFloat(WarningLevel, warning);
        block.SetFloat(Current, current ? 1 : 0);
        column.SetPropertyBlock(block);
    }
}
