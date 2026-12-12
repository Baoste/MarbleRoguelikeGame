using System;
using MarblesECS.PhysX;
using UnityEngine;
using UnityEngine.Rendering;

namespace MarblesECS.Presentation
{
    internal sealed class BloodStainSystem : IDisposable
    {
        private MarblePhysicsBridge bridge;
        private BoardPlacementSurface board;
        private MeshCollider floor;
        private BloodStainProfile profile;
        private BloodStainRenderer renderer;
        private BoardLayoutProjection area;
        private Matrix4x4 worldToBoard;
        private bool failed;

        internal void BeginFrame(MarblePhysicsBridge physics, BoardPlacementSurface surface, BloodStainProfile settings)
        {
            if (settings == null || !settings.Enabled || !surface || !settings.BoardRenderer ||
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Dispose();
                return;
            }
            if (failed) return;
            try
            {
                if (renderer == null || board != surface || bridge != physics || !renderer.Matches(settings))
                {
                    Dispose();
                    board = surface;
                    floor = board.GetComponent<MeshCollider>();
                    renderer = new BloodStainRenderer(settings);
                    bridge = physics;
                    bridge.MarbleSwept += OnSweep;
                }

                // TestScene's shorter placement length reserves the launcher and exit. Rolling
                // contact continues to the edges of the actual, centered trapezoidal floor.
                float length = floor && floor.sharedMesh ? floor.sharedMesh.bounds.size.x : board.Length;
                area = new BoardLayoutProjection(length, board.TopWidth, board.BottomWidth);
                worldToBoard = board.transform.worldToLocalMatrix;
                profile = settings;
                renderer.Prepare(area, worldToBoard, settings);
            }
            catch (Exception error) { Stop(error); }
        }

        private void OnSweep(MarbleKey key, Vector3 previous, Vector3 current, float radius)
        {
            // CaptureBeforeStep, TryMove, spawn and suspension already reset PreviousPosition.
            // Never link two callbacks, even when a pooled body keeps its Rigidbody instance.
            var a = worldToBoard.MultiplyPoint3x4(previous);
            var b = worldToBoard.MultiplyPoint3x4(current);
            if (!ClipSweep(area, radius, ref a, ref b)) return;
            var from = new Vector2(a.z, a.x);
            var to = new Vector2(b.z, b.x);
            if ((to - from).sqrMagnitude < 1e-8f) return;

            // Stable per marble without touching either gameplay or Unity random state.
            uint seed = unchecked((uint)key.Sequence * 2654435761u + (uint)key.RoundId);
            renderer.Add(from, to, radius * profile.BrushWidth, (seed >> 16) * (1f / 1024f));
        }

        internal static bool ClipSweep(BoardLayoutProjection area, float radius, ref Vector3 a, ref Vector3 b)
        {
            if (!(radius > 0) || !SimulationContext.IsFinite(a) || !SimulationContext.IsFinite(b)) return false;
            // A small projection band keeps contact during solver jitter and short hops.
            // Clip the segment itself, including takeoff and landing, never clamp its endpoints.
            float ceiling = radius * 1.6f + .01f;
            float halfLength = area.Length * .5f;
            float slope = (area.TopWidth - area.BottomWidth) / (2 * area.Length);
            float middle = (area.TopWidth + area.BottomWidth) * .25f;
            float wa = middle + slope * a.x, wb = middle + slope * b.x;
            float start = 0, end = 1;
            if (!Clip(a.y, b.y, ref start, ref end) ||
                !Clip(ceiling - a.y, ceiling - b.y, ref start, ref end) ||
                !Clip(halfLength - a.x, halfLength - b.x, ref start, ref end) ||
                !Clip(halfLength + a.x, halfLength + b.x, ref start, ref end) ||
                !Clip(wa - a.z, wb - b.z, ref start, ref end) ||
                !Clip(wa + a.z, wb + b.z, ref start, ref end)) return false;
            var delta = b - a;
            b = a + delta * end;
            a += delta * start;
            return true;
        }

        private static bool Clip(float first, float last, ref float start, ref float end)
        {
            if (first < 0 && last < 0) return false;
            if (first < 0) start = Mathf.Max(start, first / (first - last));
            else if (last < 0) end = Mathf.Min(end, first / (first - last));
            return start < end;
        }

        internal void Flush()
        {
            try { renderer?.Flush(); }
            catch (Exception error) { Stop(error); }
        }

        internal void ClearStains()
        {
            try { renderer?.ClearStains(); }
            catch (Exception error) { Stop(error); }
        }

        private void Stop(Exception error)
        {
            Dispose();
            failed = true;
            Debug.LogException(error);
        }

        public void Dispose()
        {
            if (bridge != null) bridge.MarbleSwept -= OnSweep;
            bridge = null;
            renderer?.Dispose();
            renderer = null;
            floor = null;
            board = null;
            profile = null;
            failed = false;
        }
    }
}
