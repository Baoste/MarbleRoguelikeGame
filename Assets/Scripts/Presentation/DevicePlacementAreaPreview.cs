using System;
using System.Collections.Generic;
using MarblesECS.PhysX;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MarblesECS.Presentation
{
    internal sealed class DevicePlacementAreaPreview : IDisposable
    {
        private const int MaskResolution = 256;
        private const byte Blocked = byte.MaxValue;
        private const float SurfaceLift = .025f;
        private const string ShaderResource = "DevicePlacementArea";
        private static readonly int[] triangles = { 0, 1, 2, 0, 2, 3 };

        private readonly List<DevicePlacementExclusion> exclusions = new List<DevicePlacementExclusion>();
        private readonly List<Collider> colliders = new List<Collider>();
        private readonly List<(Collider Collider, Matrix4x4 Transform, Bounds Bounds)> obstacleState =
            new List<(Collider, Matrix4x4, Bounds)>();
        private readonly List<BoundingSphere> marbles = new List<BoundingSphere>();
        private readonly List<BoundingSphere> previousMarbles = new List<BoundingSphere>();
        private readonly Vector3[] corners = new Vector3[4];
        private readonly Vector2[] meshUv = new Vector2[4];

        private (Matrix4x4 Board, Vector3 Position, Quaternion Rotation, Vector2 Size, Matrix4x4 Surface,
            Vector3 Dimensions, Vector3 Margins)? frameKey;
        private (MarblePhysicsBridge Bridge, int InstanceId, DeviceDefinition Definition, int Revision,
            float Angle, float Clearance, float GridSize)? maskKey;
        private GameObject root;
        private MeshRenderer renderer;
        private Mesh mesh;
        private Material material;
        private Texture2D mask;
        private byte[] staticPixels, pixels;
        private Vector3[] sampleCenters;
        private Rect domain;
        private Vector2 pixelSize, minCenterOffset, maxCenterOffset;
        private float placementRadius;

        internal void Show(MarbleGameController controller, DevicePlacementBounds plane, int instanceId,
            uint definitionId, float angle, float gridSize)
        {
            var bridge = controller.PlacementBridge;
            Transform board = controller.DeviceOrigin;
            if (bridge == null || !TryCreateRenderer(board)) return;

            var definition = controller.PlacementPreviewDefinition(instanceId, definitionId, out bool avoidMarbles);
            var surface = plane.Surface;
            var boardMatrix = board.worldToLocalMatrix;
            var frame = (boardMatrix, plane.Position, plane.Rotation, plane.Size,
                surface != null ? surface.transform.localToWorldMatrix : default,
                surface != null ? new Vector3(surface.Length, surface.TopWidth, surface.BottomWidth) : default,
                surface != null ? new Vector3(surface.EdgeMargin, surface.TopClearance, surface.BottomClearance) : default);
            bool frameChanged = !frameKey.HasValue || !frameKey.Value.Equals(frame);
            if (frameChanged && !SetFrame(plane))
            {
                Hide();
                return;
            }
            frameKey = frame;
            if (root.scene != board.gameObject.scene) SceneManager.MoveGameObjectToScene(root, board.gameObject.scene);
            root.layer = board.gameObject.layer;

            bridge.CollectPlacementObstacles(colliders);
            var key = (bridge, instanceId, definition, controller.Session.LayoutRevision, angle,
                controller.PlacementClearance, gridSize);
            bool rebuild = frameChanged || !maskKey.HasValue || !maskKey.Value.Equals(key) || ObstaclesChanged();
            if (rebuild)
            {
                if (colliders.Count > 0) Physics.SyncTransforms();
                obstacleState.Clear();
                foreach (var collider in colliders)
                    obstacleState.Add((collider, collider.transform.localToWorldMatrix, collider.bounds));
                BakeStaticMask(controller, plane, boardMatrix, definition, instanceId, angle, gridSize);
                maskKey = key;
            }

            if (avoidMarbles && HasSamples) bridge.CollectPlacementMarbles(marbles);
            else marbles.Clear();
            if (rebuild || MarblesChanged()) UploadMask(plane);
            renderer.enabled = true;
        }

        internal void Hide()
        {
            if (renderer != null) renderer.enabled = false;
            maskKey = null;
            colliders.Clear();
            obstacleState.Clear();
            marbles.Clear();
            previousMarbles.Clear();
        }

        private bool TryCreateRenderer(Transform board)
        {
            if (renderer != null) return true;
            if (mesh != null || material != null || mask != null) Dispose();
            var shader = Resources.Load<Shader>(ShaderResource);
            if (shader == null) return false;
            root = new GameObject("Device Placement Area", typeof(MeshFilter), typeof(MeshRenderer))
            {
                hideFlags = HideFlags.DontSave,
                layer = board.gameObject.layer
            };
            mesh = new Mesh { name = "Device Placement Area", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(shader) { hideFlags = HideFlags.DontSave };
            renderer = root.GetComponent<MeshRenderer>();
            renderer.enabled = false;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return true;
        }

        private bool SetFrame(DevicePlacementBounds plane)
        {
            if (plane.Surface != null)
            {
                var surface = plane.Surface;
                if (!MarbleRules.IsFinite(surface.Length) || !MarbleRules.IsFinite(surface.TopWidth) ||
                    !MarbleRules.IsFinite(surface.BottomWidth) || surface.Length <= 0 || surface.TopWidth <= 0 ||
                    surface.BottomWidth <= 0) return false;
                var projection = surface.LayoutProjection;
                SetCorner(0, 1, 1);
                SetCorner(1, 0, 1);
                SetCorner(2, 0, 0);
                SetCorner(3, 1, 0);

                void SetCorner(int index, float x, float y)
                {
                    Vector3 point = plane.ToLocal(surface.transform.TransformPoint(projection.ToSurfaceLocal(x, y, 0)));
                    corners[index] = new Vector3(point.x, 0, point.z);
                }
            }
            else
            {
                Vector2 half = plane.Size * .5f;
                corners[0] = new Vector3(-half.x, 0, -half.y);
                corners[1] = new Vector3(-half.x, 0, half.y);
                corners[2] = new Vector3(half.x, 0, half.y);
                corners[3] = new Vector3(half.x, 0, -half.y);
            }

            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            foreach (Vector3 corner in corners)
            {
                var point = new Vector2(corner.x, corner.z);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            domain = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            if (!MarbleRules.IsFinite(domain.width) || !MarbleRules.IsFinite(domain.height) ||
                domain.width <= 0 || domain.height <= 0) return false;
            for (int i = 0; i < corners.Length; i++)
                meshUv[i] = new Vector2((corners[i].x - min.x) / domain.width, (corners[i].z - min.y) / domain.height);

            mesh.vertices = corners;
            mesh.uv = meshUv;
            mesh.triangles = triangles;
            root.transform.SetPositionAndRotation(plane.ToWorld(Vector3.up * SurfaceLift), plane.Rotation);
            float maxDimension = Mathf.Max(domain.width, domain.height);
            int width = Mathf.Max(1, Mathf.RoundToInt(domain.width * MaskResolution / maxDimension));
            int height = Mathf.Max(1, Mathf.RoundToInt(domain.height * MaskResolution / maxDimension));
            pixelSize = new Vector2(domain.width / width, domain.height / height);
            if (mask != null && mask.width == width && mask.height == height) return true;
            Destroy(mask);
            mask = new Texture2D(width, height, TextureFormat.R8, false, true)
            {
                name = "Device Placement Mask",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            material.mainTexture = mask;
            staticPixels = new byte[width * height];
            pixels = new byte[staticPixels.Length];
            sampleCenters = new Vector3[staticPixels.Length];
            return true;
        }

        private bool ObstaclesChanged()
        {
            if (obstacleState.Count != colliders.Count) return true;
            for (int i = 0; i < colliders.Count; i++)
            {
                var collider = colliders[i];
                var state = obstacleState[i];
                if (state.Collider != collider || !state.Transform.Equals(collider.transform.localToWorldMatrix) ||
                    !state.Bounds.Equals(collider.bounds)) return true;
            }
            return false;
        }

        private bool HasSamples => minCenterOffset.x <= maxCenterOffset.x;

        private void BakeStaticMask(MarbleGameController controller, DevicePlacementBounds plane, Matrix4x4 boardMatrix,
            DeviceDefinition definition, int instanceId, float angle, float gridSize)
        {
            Array.Fill(staticPixels, Blocked);
            minCenterOffset = Vector2.positiveInfinity;
            maxCenterOffset = Vector2.negativeInfinity;
            if (!controller.CollectPlacementExclusions(definition, angle, instanceId, exclusions)) return;

            var bridge = controller.PlacementBridge;
            float resolvedAngle = definition.ResolvePlacementAngle(angle % 360);
            if (!bridge.TryGetPlacementPose(0, 0, resolvedAngle, out var origin, out var rotation) ||
                !bridge.TryGetPlacementPose(1, 0, resolvedAngle, out var xPose, out _) ||
                !bridge.TryGetPlacementPose(0, 1, resolvedAngle, out var zPose, out _)) return;
            // The placement pose is affine in the board coordinates at a fixed angle.
            Vector3 xAxis = xPose - origin, zAxis = zPose - origin;
            var footprint = bridge.GetPlacementSphere(definition, controller.PlacementClearance, origin, rotation);
            Vector3 sphereOffset = footprint.position - origin;
            placementRadius = footprint.radius;
            definition.PlacementCenter(0, 0, angle % 360, out float offsetX, out float offsetZ);
            int width = mask.width, height = mask.height;
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                var local = new Vector3(domain.xMin + (x + .5f) * pixelSize.x, 0, domain.yMin + (z + .5f) * pixelSize.y);
                Vector3 point = plane.ToWorld(local);
                if (!plane.Contains(point)) continue;
                Vector3 boardPoint = boardMatrix.MultiplyPoint3x4(point);
                DevicePlacementBounds.Snap(ref boardPoint, gridSize);
                Vector3 position = origin + boardPoint.x * xAxis + boardPoint.z * zAxis;
                if (!plane.Contains(position) || IsExcluded(boardPoint.x + offsetX, boardPoint.z + offsetZ)) continue;
                Vector3 center = position + sphereOffset;
                if (!bridge.IsWithinPlacementSurface(new BoundingSphere(center, placementRadius))) continue;

                int index = z * width + x;
                staticPixels[index] = 0;
                sampleCenters[index] = center;
                Vector3 offset = plane.ToLocal(center) - local;
                var planarOffset = new Vector2(offset.x, offset.z);
                minCenterOffset = Vector2.Min(minCenterOffset, planarOffset);
                maxCenterOffset = Vector2.Max(maxCenterOffset, planarOffset);
            }
            if (HasSamples && obstacleState.Count > 0) ApplyFixedObstacles(bridge, plane);
        }

        private bool IsExcluded(float x, float z)
        {
            foreach (var exclusion in exclusions)
                if (exclusion.Contains(x, z)) return true;
            return false;
        }

        private void ApplyFixedObstacles(MarblePhysicsBridge bridge, DevicePlacementBounds plane)
        {
            // Restrict PhysX queries to the union of collider bounds expanded by the held footprint.
            Array.Clear(pixels, 0, pixels.Length);
            Vector3 right = Abs(plane.Rotation * Vector3.right), forward = Abs(plane.Rotation * Vector3.forward);
            int width = mask.width;
            foreach (var state in obstacleState)
            {
                Bounds bounds = state.Bounds;
                var extent = new Vector2(Vector3.Dot(right, bounds.extents), Vector3.Dot(forward, bounds.extents));
                RectInt range = SampleRange(plane.ToLocal(bounds.center), extent + Vector2.one * placementRadius);
                for (int z = range.yMin; z < range.yMax; z++)
                    Array.Fill(pixels, Blocked, z * width + range.xMin, range.width);
            }
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i] != 0 && staticPixels[i] == 0 &&
                    !bridge.IsClearOfPlacementObstacles(new BoundingSphere(sampleCenters[i], placementRadius), syncTransforms: false))
                    staticPixels[i] = Blocked;
        }

        private static Vector3 Abs(Vector3 vector) =>
            new Vector3(Mathf.Abs(vector.x), Mathf.Abs(vector.y), Mathf.Abs(vector.z));

        private RectInt SampleRange(Vector3 localCenter, Vector2 extent)
        {
            var center = new Vector2(localCenter.x, localCenter.z) - domain.min;
            Vector2 min = center - extent - maxCenterOffset, max = center + extent - minCenterOffset;
            int xMin = Mathf.Clamp(Mathf.FloorToInt(min.x / pixelSize.x), 0, mask.width);
            int xMax = Mathf.Clamp(Mathf.CeilToInt(max.x / pixelSize.x), 0, mask.width);
            int zMin = Mathf.Clamp(Mathf.FloorToInt(min.y / pixelSize.y), 0, mask.height);
            int zMax = Mathf.Clamp(Mathf.CeilToInt(max.y / pixelSize.y), 0, mask.height);
            return new RectInt(xMin, zMin, xMax - xMin, zMax - zMin);
        }

        private bool MarblesChanged()
        {
            if (marbles.Count != previousMarbles.Count) return true;
            for (int i = 0; i < marbles.Count; i++)
                if (!marbles[i].position.Equals(previousMarbles[i].position) || marbles[i].radius != previousMarbles[i].radius)
                    return true;
            return false;
        }

        private void UploadMask(DevicePlacementBounds plane)
        {
            Array.Copy(staticPixels, pixels, pixels.Length);
            int width = mask.width;
            foreach (var marble in marbles)
            {
                float radius = placementRadius + marble.radius;
                RectInt range = SampleRange(plane.ToLocal(marble.position), Vector2.one * radius);
                for (int z = range.yMin; z < range.yMax; z++)
                for (int x = range.xMin; x < range.xMax; x++)
                {
                    int i = z * width + x;
                    if (pixels[i] == 0 &&
                        MarblePhysicsBridge.PlacementOverlapsMarble(new BoundingSphere(sampleCenters[i], placementRadius), marble))
                        pixels[i] = Blocked;
                }
            }
            mask.SetPixelData(pixels, 0);
            mask.Apply(false);
            previousMarbles.Clear();
            previousMarbles.AddRange(marbles);
        }

        public void Dispose()
        {
            Hide();
            Destroy(root);
            Destroy(mesh);
            Destroy(material);
            Destroy(mask);
            root = null;
            renderer = null;
            mesh = null;
            material = null;
            mask = null;
            frameKey = null;
        }

        private static void Destroy(Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Object.Destroy(target);
            else Object.DestroyImmediate(target);
        }
    }
}
