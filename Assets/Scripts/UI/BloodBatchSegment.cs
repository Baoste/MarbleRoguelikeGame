using UnityEngine;
using UnityEngine.UI;

/// <summary>A single uGUI quad. The material holds the type's artwork, UV1 holds this batch's state.</summary>
internal sealed class BloodBatchSegment : MaskableGraphic
{
    private float spent;
    private int warning;
    private bool current;

    internal void SetReading(float spentFraction, int warningLevel, bool isCurrent)
    {
        if (spent == spentFraction && warning == warningLevel && current == isCurrent) return;
        spent = spentFraction;
        warning = warningLevel;
        current = isCurrent;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vertices)
    {
        vertices.Clear();
        Rect rect = rectTransform.rect;
        var vertex = UIVertex.simpleVert;
        vertex.color = color;
        vertex.uv1 = new Vector4(spent, warning, rect.width / Mathf.Max(.001f, rect.height), current ? 1 : 0);
        for (int i = 0; i < 4; i++)
        {
            float x = i >= 2 ? 1 : 0;
            float y = i == 1 || i == 2 ? 1 : 0;
            vertex.position = new Vector3(rect.xMin + x * rect.width, rect.yMin + y * rect.height);
            vertex.uv0 = new Vector2(x, y);
            vertices.AddVert(vertex);
        }
        vertices.AddTriangle(0, 1, 2);
        vertices.AddTriangle(2, 3, 0);
    }
}
