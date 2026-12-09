using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace MarblesECS.Tests
{
    public sealed class DeviceWearPresentationTests
    {
        private const uint DefinitionId = 9033;
        private Scene scene;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        [UnityTearDown]
        public IEnumerator UnloadScene()
        {
            if (scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
        }

        [Test]
        public void DurabilitySyncsAcrossUseRepairRoundCheckpointAndRemoval()
        {
            using var simulation = new MarbleSimulation(Balance(20));
            using var bridge = Start(simulation);
            int id = Place(simulation, 0);
            int otherId = Place(simulation, 3);
            var context = simulation.Context;
            Assert.That(context.TryGetDevice(id, out var entity, out _), Is.True);
            for (int i = 0; i < 5; i++) Assert.That(DeviceDurabilitySystem.TryUse(context, id), Is.True);
            Assert.That(context.ChangedDeviceDurability, Is.Null);

            using var presentation = new DevicePresentation(bridge, context);
            presentation.SyncModels();
            var view = presentation.GetView(id);
            var source = Surface(view);
            var other = Surface(presentation.GetView(otherId));
            Assert.That(source.sharedMaterial, Is.SameAs(other.sharedMaterial));
            AssertWear(source, .75f, 0f);
            AssertWear(other, 1f, 0f);

            var stages = new[]
            {
                (Uses: 1, Remaining: .7f, Cutoff: .8f, Frequency: 0f),
                (Uses: 4, Remaining: .5f, Cutoff: .6f, Frequency: 0f),
                (Uses: 5, Remaining: .25f, Cutoff: .39f, Frequency: .65f),
                (Uses: 3, Remaining: .1f, Cutoff: .19f, Frequency: 1.6f)
            };
            foreach (var stage in stages)
            {
                for (int i = 0; i < stage.Uses; i++) Assert.That(DeviceDurabilitySystem.TryUse(context, id), Is.True);
                Assert.That(context.ChangedDeviceDurability, Is.EquivalentTo(new[] { id }));
                presentation.SyncModels();
                AssertWear(source, stage.Remaining, stage.Cutoff);
                AssertWear(other, 1f, 0f);
                Assert.That(Outline(view.Root).Pulse.z, Is.EqualTo(stage.Frequency));
            }

            var checkpoint = new DayCheckpoint(context, Array.Empty<DayRuleData>(), preserveMorningProgress: false);
            DeviceDurabilitySystem.Restore(context, entity);
            presentation.SyncModels();
            AssertWear(source, 1f, 0f);
            Assert.That(Outline(view.Root).Renderer, Is.Null);
            checkpoint.Restore(context, 42);
            presentation.SyncModels();
            Assert.That(view.Root, Is.Null);
            view = presentation.GetView(id);
            source = Surface(view);
            AssertWear(source, .1f, .19f);

            Assert.That(simulation.RemoveDevicePlacement(id), Is.True);
            presentation.SyncModels();
            Assert.That(view.Root, Is.Null);
            Assert.That(simulation.PlaceDevice(id, 0, 0), Is.True);
            presentation.SyncModels();
            view = presentation.GetView(id);
            source = Surface(view);
            AssertWear(source, .1f, .19f);
            Assert.That(simulation.BeginRound(), Is.True);
            presentation.SyncModels();
            AssertWear(source, 1f, 0f);
            Assert.That(Outline(view.Root).Renderer, Is.Null);

            Assert.That(context.TryGetDevice(id, out entity, out _), Is.True);
            DeviceDurabilitySystem.SetLimit(context, entity, -1);
            Assert.That(DeviceDurabilitySystem.TryUse(context, id), Is.True);
            presentation.SyncModels();
            AssertWear(source, 1f, 0f);
            DeviceDurabilitySystem.SetLimit(context, entity, 0);
            presentation.SyncModels();
            AssertWear(source, 0f, .19f);

            var campaign = context.Campaign;
            campaign.Production = ProductionSettings.Daily;
            context.Campaign = campaign;
            var broken = new List<DeviceBrokenEvent>();
            DeviceDurabilitySystem.RemoveExhausted(context, broken);
            presentation.SyncModels();
            Assert.That(broken.Select(item => item.InstanceId), Is.EquivalentTo(new[] { id }));
            Assert.That(presentation.GetView(id), Is.Null);
            Assert.That(view.Root, Is.Null);
        }

        [Test]
        public void OutlinePrioritiesRestoreCurrentPulseAndRebindingClearsTheView()
        {
            var parent = new GameObject("Wear preview parent");
            try
            {
                using var view = DeviceView.CreatePreview(new OwnedDeviceSnapshot
                {
                    DefinitionId = DefinitionId, Name = "Wear", Durability = 20, RemainingDurability = 5
                }, parent.transform);
                view.Root.SetActive(true);
                var appearance = view.Appearance;
                var slow = Outline(view.Root);
                Assert.That(slow.Pulse.z, Is.EqualTo(.65f));
                appearance.SetOutline(DeviceOutlineReason.Hover, true);
                Assert.That(Vector4.Distance(Outline(view.Root).Color, QuickOutline.HoverColor), Is.LessThan(.002f));
                appearance.SetOutline(DeviceOutlineReason.ValidPlacement, true);
                var green = Outline(view.Root).Color;
                Assert.That(green.g, Is.GreaterThan(green.r));
                appearance.SetOutline(DeviceOutlineReason.InvalidPlacement, true);
                var illegal = Outline(view.Root);
                Assert.That(illegal.Color.r, Is.GreaterThan(illegal.Color.g));
                Assert.That(illegal.Pulse, Is.EqualTo(new Vector4(1f, 1f, 0f, 0f)));

                appearance.SetDurability(20, 2);
                Assert.That(Outline(view.Root).Color, Is.EqualTo(illegal.Color));
                appearance.SetOutline(DeviceOutlineReason.InvalidPlacement, false);
                Assert.That(Outline(view.Root).Color, Is.EqualTo(green));
                appearance.SetOutline(DeviceOutlineReason.ValidPlacement, false);
                Assert.That(Vector4.Distance(Outline(view.Root).Color, QuickOutline.HoverColor), Is.LessThan(.002f));
                appearance.SetOutline(DeviceOutlineReason.Hover, false);
                var fast = Outline(view.Root);
                Assert.That(fast.Renderer, Is.SameAs(slow.Renderer));
                Assert.That(fast.Pulse.z, Is.GreaterThan(slow.Pulse.z));
                Assert.That(fast.Pulse.y, Is.GreaterThan(slow.Pulse.y));

                var node = new DeviceLuaObject(view.Root, null);
                Assert.That(node.TrySetRenderersVisible("", false), Is.True);
                Assert.That(Outline(view.Root).Renderer, Is.Null);
                Assert.That(node.TrySetRenderersVisible("", true), Is.True);
                Assert.That(Outline(view.Root).Renderer, Is.SameAs(slow.Renderer));

                appearance.Initialize(null);
                appearance.SetDurability(20, 20);
                AssertWear(Surface(view), 1f, 0f);
                Assert.That(Outline(view.Root).Renderer, Is.Null);
            }
            finally { Object.Destroy(parent); }
        }

        [Test]
        public void WarmedSyncWithManyDevicesReusesMaterialsAndAllocatesNothing()
        {
            const int count = 128;
            using var simulation = new MarbleSimulation(Balance(10000));
            using var bridge = Start(simulation);
            var context = simulation.Context;
            var ids = new int[count];
            for (int i = 0; i < count; ++i)
            {
                ids[i] = Place(simulation, i * 3);
                if (i == 0) continue;
                Assert.That(DeviceDurabilitySystem.TryUse(context, ids[i]), Is.True);
                Assert.That(context.TryGetDevice(ids[i], out var entity, out _), Is.True);
                DeviceDurabilitySystem.SetLimit(context, entity, 1);
            }

            using var presentation = new DevicePresentation(bridge, context);
            presentation.SyncModels();
            var first = presentation.GetView(ids[0]);
            var sharedSurface = Surface(first).sharedMaterial;
            var sharedOutline = Outline(presentation.GetModel(ids[1])).Renderer;
            int materialsBefore = Resources.FindObjectsOfTypeAll<Material>().Length;
            for (int i = 0; i < 16; i++)
            {
                DeviceDurabilitySystem.TryUse(context, ids[0]);
                presentation.SyncModels();
            }
            const int frames = 600;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < frames; i++)
            {
                DeviceDurabilitySystem.TryUse(context, ids[0]);
                presentation.SyncModels();
                presentation.SyncModels();
            }
            long ticks = Stopwatch.GetTimestamp() - start;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int materialsAfter = Resources.FindObjectsOfTypeAll<Material>().Length;
            Assert.That(allocated, Is.Zero);
            Assert.That(materialsAfter, Is.EqualTo(materialsBefore));
            for (int i = 1; i < count; ++i)
            {
                var view = presentation.GetView(ids[i]);
                Assert.That(Surface(view).sharedMaterial, Is.SameAs(sharedSurface));
                var overlay = Outline(view.Root).Renderer;
                Assert.That(overlay.sharedMaterials[1], Is.SameAs(sharedOutline.sharedMaterials[1]));
                Assert.That(overlay.GetComponent<MeshFilter>().sharedMesh,
                    Is.SameAs(sharedOutline.GetComponent<MeshFilter>().sharedMesh));
            }
            Debug.Log($"DEVICE_WEAR_STRESS {count} devices, {frames} iterations, {allocated} managed B, " +
                $"{ticks * 1000.0 / Stopwatch.Frequency / frames:f4} ms/iteration CPU, {materialsAfter - materialsBefore} new materials.");
        }

        [UnityTest]
        public IEnumerator UrpRendersWearInObjectSpaceAndPulsesOnTheGpu()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Requires a graphics device.");
            using var rig = new RenderRig();
            rig.Appearance.SetDurability(20, 20);
            var clean = rig.Capture();
            int previousCoverage = 0;
            foreach (int remaining in new[] { 14, 10, 5, 2 })
            {
                rig.Appearance.SetDurability(20, remaining);
                var worn = rig.Capture();
                int coverage = RenderRig.ChangedInterior(clean, worn);
                Debug.Log($"DEVICE_WEAR_STAGE {remaining}/20: {coverage} pixels changed.");
                Assert.That(coverage, Is.GreaterThan(previousCoverage + 30), $"wear pixels at durability {remaining}");
                previousCoverage = coverage;
            }

            var reference = rig.Capture();
            rig.Root.transform.SetPositionAndRotation(new Vector3(4, -.3f, 2), Quaternion.Euler(12, 51, 39));
            Assert.That(RenderRig.ChangedInterior(reference, rig.Capture()), Is.LessThan(40));

            int minimum = int.MaxValue, maximum = 0;
            for (int i = 0; i < 9; i++)
            {
                yield return new WaitForSeconds(.08f);
                int signal = RenderRig.RedSignal(rig.Capture());
                minimum = Math.Min(minimum, signal);
                maximum = Math.Max(maximum, signal);
            }
            Debug.Log($"DEVICE_WEAR_RENDER {SystemInfo.graphicsDeviceType}: critical pixels={previousCoverage}, outline red signal {minimum}–{maximum}.");
            Assert.That(minimum, Is.GreaterThan(0));
            Assert.That(maximum, Is.GreaterThan(minimum * 1.12f));
        }

        [Test]
        public void LitSurfaceMatchesStockLightingAtFullDurabilityAndRendersUvOverrides()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Requires a graphics device.");
            using var rig = new RenderRig();
            rig.UseShader("Universal Render Pipeline/Lit");
            var original = rig.Capture();
            int originalPasses = rig.PassCount;
            Assert.That(RenderRig.Center(original).g, Is.GreaterThan(80));
            rig.UseShader("Marbles/Devices/Wear Lit");
            rig.Appearance.SetDurability(20, 20);
            Assert.That(RenderRig.ChangedInterior(original, rig.Capture()), Is.LessThan(10));
            Assert.That(rig.PassCount, Is.EqualTo(originalPasses));
            rig.Appearance.SetDurability(20, 5);
            Assert.That(RenderRig.ChangedInterior(original, rig.Capture()), Is.GreaterThan(200));

#if UNITY_EDITOR
            var settings = rig.Appearance.gameObject.AddComponent<DeviceWearOverride>();
            using var serialized = new UnityEditor.SerializedObject(settings);
            serialized.FindProperty("projection").enumValueIndex = 2;
            serialized.FindProperty("damageMask").objectReferenceValue = Texture2D.whiteTexture;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            rig.Appearance.Initialize(settings);
            rig.Appearance.SetDurability(20, 5);
            rig.Appearance.GetComponent<MeshRenderer>().GetPropertyBlock(block);
            Assert.That(block.GetVector("_DamageSettings").w, Is.EqualTo(1f));
            Assert.That(block.GetTexture("_DamageMask"), Is.SameAs(Texture2D.whiteTexture));
            Assert.That(RenderRig.ChangedInterior(original, rig.Capture()), Is.GreaterThan(10000));
#endif
        }

        private static GameBalance Balance(int durability)
        {
            var balance = GameBalanceLoader.Load();
            foreach (var device in balance.Devices) device.StartingCount = 0;
            balance.Devices.Single(device => device.Id == DefinitionId).Durability = durability;
            return balance;
        }

        private MarblePhysicsBridge Start(MarbleSimulation simulation)
        {
            scene = SceneManager.CreateScene("Device wear tests", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var bridge = new MarblePhysicsBridge(scene, null, null, simulation.EnqueueContact, createVisuals: false);
            simulation.StartSession(bridge, 42);
            return bridge;
        }

        private static int Place(MarbleSimulation simulation, float x)
        {
            var context = simulation.Context;
            var definition = CampaignStateUtility.Device(context, DefinitionId);
            CampaignStateUtility.CreateSingleDevice(context, definition, default);
            int id = context.Campaign.NextDeviceId;
            Assert.That(simulation.PlaceDevice(id, x, 0), Is.True);
            return id;
        }

        private static MeshRenderer Surface(DeviceViewHandle view) =>
            view.Root.GetComponentsInChildren<MeshRenderer>(true).First(renderer => renderer.sharedMaterial.HasProperty("_Durability01"));

        private void AssertWear(MeshRenderer source, float expected, float cutoff)
        {
            source.GetPropertyBlock(block);
            float durability = block.isEmpty ? source.sharedMaterial.GetFloat("_Durability01") : block.GetFloat("_Durability01");
            Assert.That(durability, Is.EqualTo(expected).Within(1e-6f));
            Assert.That(block.GetVector("_DamageSettings").x, Is.EqualTo(cutoff));
        }

        private (MeshRenderer Renderer, Color Color, Vector4 Pulse) Outline(GameObject root)
        {
            var renderer = root.GetComponentsInChildren<MeshRenderer>()
                .FirstOrDefault(item => item.enabled && item.gameObject.name == QuickOutline.NodeName);
            if (!renderer) return default;
            renderer.GetPropertyBlock(block, 1);
            return (renderer, block.GetColor("_OutlineColor"), block.GetVector("_OutlinePulse"));
        }

        private sealed class RenderRig : IDisposable
        {
            private const int Size = 192;
            internal readonly GameObject Root = new GameObject("Object-space wear render test");
            internal readonly DeviceAppearance Appearance;
            private readonly Camera camera;
            private readonly Material material = new Material(Shader.Find("Marbles/Devices/ExampleSurface"));
            private readonly RenderTexture target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32);
            private readonly Texture2D pixels = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            internal int PassCount => material.passCount;

            internal RenderRig()
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.layer = 30;
                cube.transform.SetParent(Root.transform, false);
                cube.GetComponent<MeshRenderer>().sharedMaterial = material;
                Appearance = cube.AddComponent<DeviceAppearance>();
                Appearance.Initialize(null);
                camera = new GameObject("Wear test camera").AddComponent<Camera>();
                camera.enabled = false;
                camera.transform.SetParent(Root.transform, false);
                camera.transform.localPosition = Vector3.back * 4f;
                camera.cullingMask = 1 << 30;
                camera.orthographic = true;
                camera.orthographicSize = .8f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.allowHDR = false;
                camera.targetTexture = target;

                var light = new GameObject("Wear test light").AddComponent<Light>();
                light.transform.SetParent(Root.transform, false);
                light.type = LightType.Directional;
                light.intensity = 1f;
                light.cullingMask = 1 << 30;
            }

            internal void UseShader(string name)
            {
                material.shader = Shader.Find(name);
                Assert.That(material.shader.isSupported, Is.True);
                Appearance.Initialize(null);
            }

            internal Color32[] Capture()
            {
                var previous = RenderTexture.active;
                try
                {
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                    return pixels.GetRawTextureData<Color32>().ToArray();
                }
                finally { RenderTexture.active = previous; }
            }

            internal static int ChangedInterior(Color32[] a, Color32[] b)
            {
                int changed = 0;
                for (int y = 42; y < Size - 42; y++)
                    for (int x = 42; x < Size - 42; x++)
                        if (Math.Abs(a[y * Size + x].g - b[y * Size + x].g) > 12) changed++;
                return changed;
            }

            internal static int RedSignal(Color32[] image) => image.Sum(pixel => Math.Max(0, pixel.r - pixel.g - 15));
            internal static Color32 Center(Color32[] image) => image[(Size / 2) * (Size + 1)];

            public void Dispose()
            {
                camera.targetTexture = null;
                Object.Destroy(Root);
                Object.Destroy(target);
                Object.Destroy(pixels);
                Object.Destroy(material);
            }
        }
    }
}
