using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MarblesECS.PhysX;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MarblesECS.Presentation
{
    internal sealed class BloodStainRenderer : IDisposable
    {
        // Matches Segment in BloodStainBrush.shader. Positions are local (Z, X) in metres.
        [StructLayout(LayoutKind.Sequential)]
        private struct Segment
        {
            public Vector2 From, To;
            public float Radius, Seed;
        }

        private static readonly CustomSampler DrawSampler = CustomSampler.Create("BloodStains.Draw", true);
        private static readonly int MaskId = Shader.PropertyToID("_StainMask");
        private static readonly int BoardId = Shader.PropertyToID("_StainBoard");
        private static readonly int MatrixId = Shader.PropertyToID("_StainWorldToBoard");
        private static readonly int ColorId = Shader.PropertyToID("_StainColor");
        private static readonly int SmoothnessId = Shader.PropertyToID("_StainSmoothness");
        private static readonly int SegmentsId = Shader.PropertyToID("_Segments");
        private static readonly int BrushId = Shader.PropertyToID("_Brush");

        private readonly List<Segment> pending = new List<Segment>(256);
        private readonly MeshRenderer target;
        private readonly Material original, surface, brush;
        private readonly MaterialPropertyBlock originalProperties, boardProperties;
        private readonly CommandBuffer commands;
        private GraphicsBuffer segments;
        private RenderTexture mask;
        private Vector4 dimensions;
        private Matrix4x4 projection;
        private Color tint;
        private float smoothness;
        private Vector4 brushSettings;
        private bool painted;

        internal BloodStainRenderer(BloodStainProfile settings)
        {
            target = settings.BoardRenderer;
            original = target.sharedMaterial;
            if (!original || !settings.BrushShader || !settings.SurfaceShader ||
                !settings.BrushShader.isSupported || !settings.SurfaceShader.isSupported || !SystemInfo.supportsInstancing)
                throw new NotSupportedException("Board blood stains require a Lit material and supported brush and surface shaders.");
            try
            {
                commands = new CommandBuffer { name = "Blood Stains" };
                brush = new Material(settings.BrushShader) { hideFlags = HideFlags.DontSave };
                surface = new Material(original) { hideFlags = HideFlags.DontSave, shader = settings.SurfaceShader };
                boardProperties = new MaterialPropertyBlock();
                if (target.HasPropertyBlock())
                {
                    originalProperties = new MaterialPropertyBlock();
                    target.GetPropertyBlock(originalProperties);
                    target.GetPropertyBlock(boardProperties);
                }
            }
            catch { Dispose(); throw; }
        }

        internal bool Matches(BloodStainProfile settings) => target == settings.BoardRenderer &&
            surface.shader == settings.SurfaceShader && brush.shader == settings.BrushShader;

        internal void Prepare(BoardLayoutProjection area, Matrix4x4 worldToBoard, BloodStainProfile settings)
        {
            var size = new Vector4(area.MaxWidth, area.Length, area.BottomWidth, area.TopWidth);
            float pixelsPerUnit = Mathf.Clamp(settings.MaskResolution, 256, 4096) / Mathf.Max(size.x, size.y);
            int width = Mathf.Max(1, Mathf.RoundToInt(size.x * pixelsPerUnit));
            int height = Mathf.Max(1, Mathf.RoundToInt(size.y * pixelsPerUnit));
            if (!mask || !mask.IsCreated() || mask.width != width || mask.height != height || size != dimensions)
            {
                ReleaseMask();
                dimensions = size;
                mask = new RenderTexture(width, height, 0, MaskFormat())
                {
                    name = "Board Blood Stains", hideFlags = HideFlags.DontSave,
                    useMipMap = false, autoGenerateMips = false,
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                };
                if (!mask.Create()) throw new InvalidOperationException("Could not create board stain mask.");
                ClearMask();
                brush.SetVector(BoardId, size);
                surface.SetVector(BoardId, size);
                surface.SetTexture(MaskId, mask);
                target.sharedMaterial = surface;
            }

            // The board transform is per renderer and outside URP Lit's UnityPerMaterial
            // layout. Bind it explicitly on the very first frame of the material switch.
            if (projection != worldToBoard)
            {
                projection = worldToBoard;
                boardProperties.SetMatrix(MatrixId, projection);
                target.SetPropertyBlock(boardProperties);
            }
            var color = settings.BloodColor;
            color.a = settings.MaxOpacity;
            if (tint != color) surface.SetColor(ColorId, tint = color);
            if (smoothness != settings.WetSmoothness) surface.SetFloat(SmoothnessId, smoothness = settings.WetSmoothness);
            brushSettings = new Vector4(settings.WidthVariation, settings.EdgeNoise,
                Mathf.Log(Mathf.Max(.0001f, 1 - settings.DepositStrength), 2), settings.BrushWetness);
        }

        private static GraphicsFormat MaskFormat()
        {
            const GraphicsFormat rg = GraphicsFormat.R8G8_UNorm;
            return SystemInfo.IsFormatSupported(rg, FormatUsage.Render) &&
                   SystemInfo.IsFormatSupported(rg, FormatUsage.Blend) &&
                   SystemInfo.IsFormatSupported(rg, FormatUsage.Linear)
                ? rg : GraphicsFormat.R8G8B8A8_UNorm;
        }

        internal void Add(Vector2 from, Vector2 to, float radius, float seed) =>
            pending.Add(new Segment { From = from, To = to, Radius = radius, Seed = seed });

        internal void Flush()
        {
            int count = pending.Count;
            if (count == 0) return;
            if (segments == null || segments.count < count)
            {
                segments?.Dispose();
                segments = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(Math.Max(count, 256)),
                    Marshal.SizeOf<Segment>());
                brush.SetBuffer(SegmentsId, segments);
            }
            segments.SetData(pending, 0, 0, count);
            brush.SetVector(BrushId, brushSettings);
            commands.Clear();
            commands.BeginSample(DrawSampler);
            commands.SetRenderTarget(mask, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
            commands.DrawProcedural(Matrix4x4.identity, brush, 0, MeshTopology.Triangles, 6, count);
            commands.EndSample(DrawSampler);
            Graphics.ExecuteCommandBuffer(commands);
            painted = true;
            pending.Clear();
        }

        internal void ClearStains()
        {
            pending.Clear();
            if (painted && mask && mask.IsCreated()) ClearMask();
        }

        private void ClearMask()
        {
            commands.Clear();
            commands.SetRenderTarget(mask, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            commands.ClearRenderTarget(false, true, Color.clear);
            Graphics.ExecuteCommandBuffer(commands);
            painted = false;
        }

        private void ReleaseMask()
        {
            pending.Clear();
            if (!mask) return;
            surface.SetTexture(MaskId, null);
            mask.Release();
            Object.Destroy(mask);
            mask = null;
        }

        public void Dispose()
        {
            if (target && surface && target.sharedMaterial == surface)
            {
                target.SetPropertyBlock(originalProperties);
                target.sharedMaterial = original;
            }
            commands?.Release();
            segments?.Dispose();
            ReleaseMask();
            if (brush) Object.Destroy(brush);
            if (surface) Object.Destroy(surface);
        }
    }
}
