// Adapted from QuickOutline by Chris Nolet, copyright © 2018 Chris Nolet.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MarblesECS.Presentation
{
    internal sealed class QuickOutline : IDisposable
    {
        internal const string NodeName = "QuickOutline";
        internal static readonly Color HoverColor = new Color(.22f, .62f, 1f);
        private static readonly int OutlineColor = Shader.PropertyToID("_OutlineColor");
        private static readonly int OutlinePulse = Shader.PropertyToID("_OutlinePulse");
        private static SharedAssets shared;
        private static MaterialPropertyBlock fillBlock;
        private readonly List<(MeshRenderer Source, MeshRenderer Overlay)> parts =
            new List<(MeshRenderer, MeshRenderer)>();
        private SharedAssets assets;
        private Color currentColor;
        private Vector4 currentPulse;
        private bool visible;

        internal QuickOutline(GameObject root, MeshRenderer[] sources)
        {
            if (shared == null)
            {
                var maskShader = Resources.Load<Shader>("QuickOutline/OutlineMask");
                var fillShader = Resources.Load<Shader>("QuickOutline/OutlineFill");
                if (!maskShader || !fillShader || !maskShader.isSupported || !fillShader.isSupported)
                {
                    Debug.LogWarning("QuickOutline shaders are unavailable.", root);
                    return;
                }
                shared = new SharedAssets(maskShader, fillShader);
            }
            assets = shared;
            assets.Users++;
            try
            {
                foreach (var source in sources)
                {
                    if (!source || source.name == NodeName || !source.TryGetComponent<MeshFilter>(out var filter)) continue;
                    var mesh = filter.sharedMesh;
                    if (!mesh || !mesh.isReadable) continue;

                    if (!assets.Meshes.TryGetValue(mesh, out var outlineMesh))
                    {
                        outlineMesh = CreateOutlineMesh(mesh);
                        assets.Meshes.Add(mesh, outlineMesh);
                    }
                    if (!outlineMesh) continue;

                    var child = new GameObject(NodeName, typeof(MeshFilter), typeof(MeshRenderer));
                    child.SetActive(false);
                    var renderer = child.GetComponent<MeshRenderer>();
                    parts.Add((source, renderer));
                    child.layer = source.gameObject.layer;
                    child.transform.SetParent(source.transform, false);
                    child.GetComponent<MeshFilter>().sharedMesh = outlineMesh;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.sharedMaterials = assets.Materials;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Show(Color color, Vector4 pulse)
        {
            if (parts.Count == 0) return;
            if (currentColor != color || currentPulse != pulse)
            {
                currentColor = color;
                currentPulse = pulse;
                fillBlock ??= new MaterialPropertyBlock();
                fillBlock.Clear();
                fillBlock.SetColor(OutlineColor, color);
                fillBlock.SetVector(OutlinePulse, pulse);
                foreach (var part in parts)
                    if (part.Overlay) part.Overlay.SetPropertyBlock(fillBlock, 1);
            }
            SetVisible(true);
        }

        internal void SetVisible(bool visible)
        {
            if (this.visible == visible) return;
            this.visible = visible;
            RefreshVisibility();
        }

        internal void RefreshVisibility()
        {
            foreach (var part in parts)
            {
                if (!part.Overlay) continue;
                bool show = visible && part.Source && part.Source.enabled && !part.Source.forceRenderingOff;
                if (part.Overlay.gameObject.activeSelf != show) part.Overlay.gameObject.SetActive(show);
                if (show && !part.Overlay.enabled) part.Overlay.enabled = true;
            }
        }

        private static Mesh CreateOutlineMesh(Mesh source)
        {
            // Both passes use the full silhouette. The device's mesh and material slots stay intact.
            var triangles = new List<int>();
            for (int i = 0; i < source.subMeshCount; i++)
            {
                var topology = source.GetTopology(i);
                if (topology == MeshTopology.Triangles || topology == MeshTopology.Quads)
                    triangles.AddRange(source.GetTriangles(i));
            }
            if (triangles.Count == 0) return null;

            var vertices = source.vertices;
            var outline = new Mesh { name = source.name + " Outline", indexFormat = source.indexFormat };
            try { PopulateOutlineMesh(outline, source, vertices, triangles); }
            catch { Destroy(outline); throw; }
            return outline;
        }

        private static void PopulateOutlineMesh(Mesh outline, Mesh source, Vector3[] vertices, List<int> triangles)
        {
            outline.vertices = vertices;
            outline.SetTriangles(triangles, 0, false);
            outline.bounds = source.bounds;

            var normals = source.normals;
            if (normals.Length != vertices.Length)
            {
                outline.RecalculateNormals();
                normals = outline.normals;
            }
            // Average normals at matching positions so hard edges and UV seams expand together.
            var sums = new Dictionary<Vector3, Vector3>(vertices.Length);
            for (int i = 0; i < vertices.Length; i++)
            {
                sums.TryGetValue(vertices[i], out var sum);
                sums[vertices[i]] = sum + normals[i];
            }
            for (int i = 0; i < vertices.Length; i++)
            {
                var normal = sums[vertices[i]].normalized;
                if (normal != Vector3.zero) normals[i] = normal;
            }
            outline.SetUVs(3, normals);
        }

        private static void Destroy(Object item)
        {
            if (!item) return;
            if (Application.isPlaying) Object.Destroy(item);
            else Object.DestroyImmediate(item);
        }

        public void Dispose()
        {
            foreach (var part in parts)
            {
                if (!part.Overlay) continue;
                var child = part.Overlay.gameObject;
                child.SetActive(false);
                Destroy(child);
            }
            parts.Clear();
            if (assets == null) return;
            if (--assets.Users == 0)
            {
                foreach (var material in assets.Materials) Destroy(material);
                foreach (var mesh in assets.Meshes.Values) Destroy(mesh);
                shared = null;
            }
            assets = null;
        }

        private sealed class SharedAssets
        {
            internal readonly Material[] Materials;
            internal readonly Dictionary<Mesh, Mesh> Meshes = new Dictionary<Mesh, Mesh>();
            internal int Users;

            internal SharedAssets(Shader mask, Shader fill)
            {
                var maskMaterial = new Material(mask) { name = "QuickOutline Mask (Shared)" };
                try { Materials = new[] { maskMaterial, new Material(fill) { name = "QuickOutline Fill (Shared)" } }; }
                catch { Destroy(maskMaterial); throw; }
            }
        }
    }
}
