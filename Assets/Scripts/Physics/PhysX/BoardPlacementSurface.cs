using UnityEngine;

namespace MarblesECS.PhysX
{
    /// <summary>Unit-scale board frame: local X points uphill, local Y is the surface normal.</summary>
    public sealed class BoardPlacementSurface : MonoBehaviour
    {
        private const float DefaultLength = 7.979034f, DefaultTopWidth = 5.784827f, DefaultBottomWidth = 8.779388f;
        [Min(.1f)] public float Length = DefaultLength;
        [Min(.1f)] public float TopWidth = DefaultTopWidth;
        [Min(.1f)] public float BottomWidth = DefaultBottomWidth;
        private const float DefaultEdgeMargin = .12f;
        [Min(0)] public float EdgeMargin = DefaultEdgeMargin;
        [Min(0)] public float TopClearance = .65f;
        [Min(0)] public float BottomClearance = .70f;

        internal BoardLayoutProjection LayoutProjection => new BoardLayoutProjection(Length, TopWidth, BottomWidth);
        internal static BoardLayoutProjection DefaultLayoutProjection =>
            new BoardLayoutProjection(DefaultLength, DefaultTopWidth, DefaultBottomWidth);

        internal static bool TryDefaultDrop(float radius, float sample, out Vector3 position) =>
            TryDropLocal(DefaultLayoutProjection, DefaultEdgeMargin, radius, sample, out position);

        internal bool TryGetDropPosition(float radius, float sample, out Vector3 position)
        {
            if (!TryDropLocal(LayoutProjection, EdgeMargin, radius, sample, out position)) return false;
            position = transform.TransformPoint(position);
            return true;
        }

        private static bool TryDropLocal(BoardLayoutProjection board, float margin, float radius, float sample,
            out Vector3 position)
        {
            // Drop inside the top rail, above the floor. Clear the angled sides by the entire radius.
            float inset = radius + margin;
            float y = inset / board.Length;
            float slope = (board.BottomWidth - board.TopWidth) / (2 * board.Length);
            float edge = inset * Mathf.Sqrt(1 + slope * slope) / board.WidthAt(y);
            position = board.ToSurfaceLocal(Mathf.Lerp(edge, 1 - edge, sample), y, radius * 2);
            return y < .5f && edge < .5f;
        }

        public bool ContainsWorldPoint(Vector3 worldPoint, float radius)
        {
            Vector3 p = transform.InverseTransformPoint(worldPoint);
            float r = Mathf.Max(0, radius);
            if (p.x + r > Length * .5f - TopClearance ||
                p.x - r < -Length * .5f + BottomClearance) return false;
            // Distance to the sloping side, not just its horizontal projection.
            float slope = (TopWidth - BottomWidth) / (2 * Length);
            float halfWidth = Mathf.Lerp(BottomWidth, TopWidth, (p.x + Length * .5f) / Length) * .5f;
            return Mathf.Abs(p.z) + (r + EdgeMargin) * Mathf.Sqrt(1 + slope * slope) <= halfWidth;
        }

        private void OnDrawGizmosSelected()
        {
            var matrix = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            var a = new Vector3(-Length * .5f, 0, -BottomWidth * .5f);
            var b = new Vector3(-Length * .5f, 0, BottomWidth * .5f);
            var c = new Vector3(Length * .5f, 0, TopWidth * .5f);
            var d = new Vector3(Length * .5f, 0, -TopWidth * .5f);
            Gizmos.DrawLine(a, b); Gizmos.DrawLine(b, c); Gizmos.DrawLine(c, d); Gizmos.DrawLine(d, a);
            Gizmos.matrix = matrix;
        }
    }
}
