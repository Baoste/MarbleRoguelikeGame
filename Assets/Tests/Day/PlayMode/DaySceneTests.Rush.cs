using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MarblesECS.PhysX;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MarblesECS.Tests
{
    public sealed partial class DaySceneTests
    {
#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator RushSandIsAnimatedAndKeepsTheBloodSurfaceAtBoardScale()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device.");
            var material = MarbleAppearanceResource.Load("rush").SurfaceMaterial;
            var root = new GameObject("RUSH material validation");
            const int width = 480, height = 200, layer = 30;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                var camera = new GameObject("Camera").AddComponent<Camera>();
                camera.transform.SetParent(root.transform, false);
                camera.transform.position = new Vector3(0, 0, -3);
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = .5f;
                camera.cullingMask = 1 << layer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.07f, .06f, .05f);
                camera.allowHDR = false;
                camera.targetTexture = target;
                var light = new GameObject("Key light").AddComponent<Light>();
                light.transform.SetParent(root.transform, false);
                light.transform.rotation = Quaternion.Euler(35, -25, 0);
                light.type = LightType.Directional;
                light.intensity = 1.5f;
                light.cullingMask = 1 << layer;
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Marble.prefab");
                for (int i = 0; i < 4; i++)
                {
                    var ball = UnityEngine.Object.Instantiate(prefab, root.transform, false);
                    ball.layer = layer;
                    ball.GetComponent<Rigidbody>().isKinematic = true;
                    ball.GetComponent<Collider>().enabled = false;
                    ball.transform.localScale = Vector3.one * (i < 2 ? .8f : .2f);
                    ball.transform.localPosition = Vector3.right * (i < 2 ? i * .87f - .76f : (i - 2) * .35f + .65f);
                    if (i % 2 == 1) ball.GetComponent<Renderer>().sharedMaterial = material;
                }
                yield return null;
                Color32[] Capture()
                {
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    return pixels.GetPixels32();
                }
                var first = Capture();
                yield return new WaitForSecondsRealtime(.35f);
                var next = Capture();
                string output = Environment.GetEnvironmentVariable("MARBLES_PHASE3_REPORTS");
                if (!string.IsNullOrEmpty(output))
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(output, "RushSurface.png"), pixels.EncodeToPNG());
                // Capture again in the same frame so the flakes stay in the same places.
                light.intensity = 0;
                var unlit = Capture();
                Assert.That(UnityEditor.ShaderUtil.ShaderHasError(material.shader), Is.False);
                int gold = 0, dimmed = 0, changed = 0, total = 0;
                for (int y = -18; y <= 18; y++)
                    for (int x = -18; x <= 18; x++)
                    {
                        if (x * x + y * y > 18 * 18) continue;
                        int index = (100 + y) * width + 440 + x;
                        var sample = next[index];
                        if (sample.r > 100 && sample.g > sample.b + 30)
                        {
                            gold++;
                            if (sample.g > unlit[index].g + 15) dimmed++;
                        }
                        if (Math.Abs(first[index].g - sample.g) > 25) changed++;
                        total++;
                    }
                TestContext.WriteLine($"Gold pixels {gold}/{total}, {dimmed} dimmed without the key light, animated pixels {changed} at 40 px diameter.");
                Assert.That(gold, Is.InRange(10, total / 3));
                Assert.That(dimmed, Is.GreaterThan(gold / 2), "Gold should reflect the key light.");
                Assert.That(changed, Is.GreaterThan(15));
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(root);
                UnityEngine.Object.Destroy(pixels);
                UnityEngine.Object.Destroy(target);
            }
        }
#endif

        [UnityTest]
        public IEnumerator RushDropsUseTheRealBoardAndOneSharedSurfaceAcrossPoolReuse()
        {
            yield return LoadTestScene(controller => controller.ConfigureDayCampaign((_, days) =>
            {
                var day = days.Days[1];
                var ids = new uint[] { 9034 };
                var loadout = new DailyLoadoutDefinition(ids, ids, Array.Empty<uint>(), 1, 1,
                    LoadoutSelectionMode.AutoSelectAvailable, day.DailyLoadout.Shop);
                return days.WithDays(day.WithSetup(day.BoardLayoutFile, day.BoardLayout,
                    day.InitialBiomassScrap, loadout, skipMorningPrep: true));
            }));
            var game = InTestScene<MarbleGameController>();
            yield return Until(() => game.IsReady, "RUSH machine startup");
            localScene = game.PhysicsRoot.gameObject.scene;
            Assert.That(game.BeginRound(), Is.True);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var sim = (MarbleSimulation)typeof(MarbleGameController).GetField("simulation", fields).GetValue(game);
            var bridge = (MarblePhysicsBridge)typeof(MarbleGameController).GetField("bridge", fields).GetValue(game);
            var c = sim.Context;
            var surface = MarbleAppearanceResource.Load("rush").SurfaceMaterial;
            Assert.That(surface, Is.Not.Null);
            Assert.That(surface.enableInstancing, Is.True);
            var normal = game.MarblePrefab.GetComponent<Renderer>().sharedMaterial;
            Assert.That(surface, Is.Not.SameAs(normal));
            Assert.That(surface.shader.name, Is.EqualTo("MarblesECS/Rush Blood Bead"));
            Assert.That(surface.renderQueue, Is.EqualTo((int)UnityEngine.Rendering.RenderQueue.Geometry));
            Assert.That(surface.GetFloat("_BloodAbsorption"), Is.Positive);
            Assert.That(surface.GetFloat("_GlitterDensity"), Is.Positive);
            Assert.That(surface.GetFloat("_FlowSpeed"), Is.Positive);
            var spawned = new HashSet<MarbleKey>();
            int peak = 0;
            float blood = game.Snapshot.Blood;
            c.Rush.RecordScore(sim.Rush.ScoreThreshold);
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.True);
            game.SetPaused(true);
            yield return null;
            yield return null;
            Assert.That(sim.Rush.RemainingDuration, Is.EqualTo(3));
            Assert.That(game.Snapshot.ActiveMarbles, Is.Zero);
            game.SetPaused(false);
            for (int step = 0; step < 200 && sim.Rush.IsDurabilityFrozen; step++)
            {
                StepMachine(game, sim, bridge);
                peak = Math.Max(peak, bridge.ActiveBodyCount);
                foreach (var pair in c.Marbles)
                {
                    if (!spawned.Add(pair.Key)) continue;
                    Assert.That(sim.TryGetMarble(pair.Key, out var drop) && drop.IsRushSource, Is.True);
                    Assert.That(bridge.TryGetState(pair.Key, out var body), Is.True);
                    var local = game.PlacementSurface.transform.InverseTransformPoint(body.Position);
                    Assert.That(local.x, Is.GreaterThan(game.PlacementSurface.Length * .4f));
                    Assert.That(Mathf.Abs(local.z), Is.LessThan(game.PlacementSurface.TopWidth * .5f));
                }
            }
            Assert.That(spawned.Count, Is.EqualTo(45));
            Assert.That(sim.Rush.CurrentState, Is.EqualTo(RushState.Cooldown));
            Assert.That(game.Snapshot.OriginalMarblesLaunched, Is.Zero);
            Assert.That(game.Snapshot.Blood, Is.EqualTo(blood));
            Assert.That(bridge.ActiveBodyCount, Is.Positive);
            var live = localScene.GetRootGameObjects().Select(go => go.GetComponent<MarbleBody>())
                .Where(body => body && body.isActiveAndEnabled).ToArray();
            Assert.That(live.Length, Is.EqualTo(bridge.ActiveBodyCount));
            foreach (var body in live)
            {
                Assert.That(body.GetComponent<Renderer>().sharedMaterial, Is.SameAs(surface));
                Assert.That(body.transform.childCount, Is.Zero);
                Assert.That(body.GetComponent<MarbleAppearanceView>(), Is.Null);
            }
            TestContext.WriteLine($"RUSH generated {spawned.Count} drops, peak {peak} bodies, {live.Length} still live at expiry.");
            Assert.That(sim.TryClearMarbles(out var cleared), Is.True);
            Assert.That(cleared, Is.EqualTo(live.Length));
            Assert.That(live.All(body => body.GetComponent<Renderer>().sharedMaterial == normal), Is.True);
            sim.FireOnce();
            StepMachine(game, sim, bridge);
            Assert.That(game.Snapshot.OriginalMarblesLaunched, Is.EqualTo(1));
            Assert.That(game.Snapshot.Blood, Is.EqualTo(blood - 1));
            Assert.That(sim.TryGetMarble(c.Marbles.Keys.Single(), out var original) && !original.IsRushSource, Is.True);
        }
    }
}
