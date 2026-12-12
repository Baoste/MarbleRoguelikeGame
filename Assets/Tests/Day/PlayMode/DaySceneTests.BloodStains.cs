using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace MarblesECS.Tests
{
    public sealed partial class DaySceneTests
    {
        // GPU readback is confined to assertions in these tests.
        private static Color32[] ReadStains(RenderTexture mask)
        {
            var previous = RenderTexture.active;
            var pixels = new Texture2D(mask.width, mask.height, TextureFormat.RGBA32, false, true);
            try
            {
                RenderTexture.active = mask;
                pixels.ReadPixels(new Rect(0, 0, mask.width, mask.height), 0, 0, false);
                return pixels.GetPixels32();
            }
            finally { RenderTexture.active = previous; Object.Destroy(pixels); }
        }

        private static RenderTexture BoardMask(BloodStainProfile profile) =>
            (RenderTexture)profile.BoardRenderer.sharedMaterial.GetTexture("_StainMask");

        [UnityTest]
        public IEnumerator BloodStainBatchIntegratesDistanceAcrossFrameRatesAndSaturates()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Graphics device required.");
            yield return LoadTestScene(c => { c.StartWithDayCampaign = false; c.BloodStains.Enabled = false; });
            var game = InTestScene<MarbleGameController>();
            yield return Until(() => game.IsReady, "board ready");
            localScene = game.PhysicsRoot.gameObject.scene;
            var profile = game.BloodStains;
            var original = profile.BoardRenderer.sharedMaterial;
            var area = new BoardLayoutProjection(4, 5, 8);
            profile.MaskResolution = 512;
            var frame = game.PlacementSurface.transform.worldToLocalMatrix;
            using (var renderer = new BloodStainRenderer(profile))
            {
                renderer.Prepare(area, frame, profile);
                var mask = BoardMask(profile);
                Assert.That(mask.width, Is.EqualTo(512));
                Assert.That(mask.height, Is.EqualTo(256));
                Assert.That(mask.sRGB, Is.False);
                Assert.That(mask.depth, Is.Zero);
                Assert.That(ReadStains(mask).All(p => p.r == 0 && p.g == 0), Is.True);

                Color32[] Line(int frames)
                {
                    renderer.ClearStains();
                    for (int i = 0; i < frames; i++)
                    {
                        renderer.Add(new Vector2(-1 + 2f * i / frames, .5f),
                            new Vector2(-1 + 2f * (i + 1) / frames, .5f), .06f, 11);
                        renderer.Flush();
                    }
                    return ReadStains(mask);
                }

                var baseline = Line(60);
                foreach (int frames in new[] { 30, 120 })
                {
                    var pixels = Line(frames);
                    long density = 0, difference = 0;
                    int covered = 0;
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        density += baseline[i].r;
                        difference += Math.Abs(baseline[i].r - pixels[i].r);
                        if (pixels[i].r > 0) covered++;
                    }
                    TestContext.WriteLine($"{frames} FPS covered {covered} texels. Relative density difference {difference / (double)density:P3}.");
                    Assert.That(covered, Is.EqualTo(baseline.Count(p => p.r > 0)).Within(15));
                    Assert.That(difference, Is.LessThan(.025 * density));
                }

                int center = 160 * mask.width + 256;
                Assert.That(baseline[center].r, Is.InRange(30, 210));
                Assert.That(baseline[center].g, Is.GreaterThan(baseline[center].r));
                Assert.That(baseline[96 * mask.width + 256].r, Is.Zero, "No vertical reflection.");
                for (int x = 193; x < 319; x++) Assert.That(baseline[160 * mask.width + x].r, Is.Positive);
                for (int i = 0; i < 20; i++)
                    renderer.Add(new Vector2(0, 0), Vector2.up, .06f, i);
                renderer.Flush();
                var crossed = ReadStains(mask);
                Assert.That(crossed[center].r, Is.GreaterThan(245));
                Assert.That(crossed[center - 32].r, Is.EqualTo(baseline[center - 32].r).Within(3));

                renderer.Add(Vector2.zero, Vector2.one, .04f, 0);
                renderer.ClearStains();
                renderer.Flush();
                Assert.That(ReadStains(mask).All(p => p.r == 0 && p.g == 0), Is.True);
            }
            Assert.That(profile.BoardRenderer.sharedMaterial, Is.SameAs(original));
        }

        [UnityTest]
        public IEnumerator BloodStainsNeverConnectTeleportsSuspensionOrPooledBodies()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Graphics device required.");
            yield return LoadTestScene(c => c.ConfigureDayCampaign((_, days) => days.WithDays(days.Days[0])));
            var game = InTestScene<MarbleGameController>();
            yield return Until(() => game.IsReady, "board ready");
            localScene = game.PhysicsRoot.gameObject.scene;
            game.SetPaused(true);
            yield return null;
            var bridge = game.PlacementBridge;
            var frame = game.PlacementSurface.transform;
            var mask = BoardMask(game.BloodStains);
            Vector3 At(float z) => frame.TransformPoint(new Vector3(-.5f, .12f, z));
            var data = new MarbleSpawnData
            {
                Key = new MarbleKey(1, 1), Position = At(-2.5f), Rotation = Quaternion.identity,
                LinearVelocity = frame.forward * 6, Quote = new ShotQuote(1, 1, .1f, 1, 1, 1)
            };
            Assert.That(bridge.TrySpawn(data), Is.True);
            bridge.Simulate(.08f);
            Assert.That(bridge.TryGetState(data.Key, out var first), Is.True);
            Assert.That(bridge.TryMove(data.Key, At(2.5f), -frame.forward * 6), Is.True);
            bridge.Simulate(.08f);
            Assert.That(bridge.TrySetSuspended(data.Key, true), Is.True);
            yield return null;
            var before = ReadStains(mask);
            bridge.Simulate(.1f);
            yield return null;
            Assert.That(ReadStains(mask).SequenceEqual(before), Is.True);
            bridge.Remove(data.Key);
            data.Key = new MarbleKey(1, 2);
            data.Position = At(-1.8f);
            Assert.That(bridge.TrySpawn(data), Is.True);
            Assert.That(bridge.TryGetState(data.Key, out var second), Is.True);
            Assert.That(second.BodyHandle, Is.EqualTo(first.BodyHandle));
            bridge.Simulate(.08f);
            bridge.Remove(data.Key);
            yield return null;

            var pixels = ReadStains(mask);
            int left = 0, middle = 0, right = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].r == 0) continue;
                float u = (i % mask.width + .5f) / mask.width;
                if (u < .4f) left++;
                else if (u > .6f) right++;
                else middle++;
            }
            Assert.That(left, Is.GreaterThan(right));
            Assert.That(right, Is.GreaterThan(100));
            Assert.That(middle, Is.Zero);
        }

        [UnityTest]
        public IEnumerator BloodStainsSurviveRecyclingAndRushButResetWithTheBoard()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("Graphics device required.");
            Material original = null;
            yield return LoadTestScene(c =>
            {
                original = c.BloodStains.BoardRenderer.sharedMaterial;
                c.RefreshRandomSeedOnNewRun = false;
                c.ConfigureDayCampaign((_, campaign) =>
                {
                    var ids = new uint[] { 9034 };
                    var day = campaign.Days[1];
                    var loadout = new DailyLoadoutDefinition(ids, ids, Array.Empty<uint>(), 1, 1,
                        LoadoutSelectionMode.AutoSelectAvailable, day.DailyLoadout.Shop);
                    return campaign.WithDays(day.WithSetup(day.BoardLayoutFile, day.BoardLayout,
                        day.InitialBiomassScrap, loadout, skipMorningPrep: true), campaign.Days[2]);
                });
            });
            var game = InTestScene<MarbleGameController>();
            yield return Until(() => game.IsReady, "board ready");
            localScene = game.PhysicsRoot.gameObject.scene;
            var profile = game.BloodStains;
            Assert.That(game.BeginRound(), Is.True);
            game.SetPaused(true);
            yield return null;
            var mask = BoardMask(profile);
            Assert.That(mask.IsCreated(), Is.True);
            var sim = (MarbleSimulation)typeof(MarbleGameController)
                .GetField("simulation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game);
            var bridge = game.PlacementBridge;
            sim.FireOnce();
            for (int i = 0; i < 65; i++) StepMachine(game, sim, bridge);
            Assert.That(sim.TryClearMarbles(out _), Is.True);
            yield return null;
            var single = ReadStains(mask);
            Assert.That(single.Count(p => p.r > 0), Is.GreaterThan(100));
            Assert.That(bridge.ActiveBodyCount, Is.Zero);
            sim.Context.Rush.RecordScore(sim.Rush.ScoreThreshold);
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.True);
            yield return null;
            Assert.That(ReadStains(mask).SequenceEqual(single), Is.True);
            for (int i = 0; i < 120; i++) StepMachine(game, sim, bridge);
            yield return null;
            Assert.That(ReadStains(mask).Count(p => p.r > 0), Is.GreaterThan(single.Count(p => p.r > 0)));

            Assert.That(game.TryRestartDay(game.Day.Version, out var error), Is.True, error);
            yield return null;
            Assert.That(BoardMask(profile), Is.SameAs(mask));
            Assert.That(ReadStains(mask).All(p => p.r == 0 && p.g == 0), Is.True);
            Assert.That(game.BeginRound(), Is.True);
            game.SetPaused(true);
            sim.FireOnce();
            for (int i = 0; i < 60; i++) StepMachine(game, sim, bridge);
            yield return null;
            Assert.That(ReadStains(mask).Any(p => p.r > 0), Is.True);
            Assert.That(game.TryEnterDay(game.Day.Version, "day2", out error), Is.True, error);
            yield return null;
            Assert.That(ReadStains(mask).All(p => p.r == 0 && p.g == 0), Is.True);

            profile.MaskResolution = 512;
            yield return null;
            Assert.That(!mask || !mask.IsCreated(), Is.True);
            mask = BoardMask(profile);
            Assert.That(mask.width, Is.EqualTo(512));
            profile.Enabled = false;
            yield return null;
            Assert.That(profile.BoardRenderer.sharedMaterial, Is.SameAs(original));
            Assert.That(!mask || !mask.IsCreated(), Is.True);
            profile.Enabled = true;
            yield return null;
            Assert.That(ReadStains(BoardMask(profile)).All(p => p.r == 0 && p.g == 0), Is.True);
            game.enabled = false;
            Assert.That(profile.BoardRenderer.sharedMaterial, Is.SameAs(original));
        }
    }
}
