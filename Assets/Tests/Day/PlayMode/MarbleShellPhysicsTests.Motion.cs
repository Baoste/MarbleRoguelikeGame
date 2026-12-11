using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MarblesECS.Tests
{
    public sealed partial class MarbleShellPhysicsTests
    {
        private const uint PowerBumper = 9037, Decelerator = 9038, Filter = 9041;
        private const string Corrupted = "corrupted", LowBounceFixture = "low_bounce_fixture";

        [Test]
        public void CorruptedMatchesOrdinaryPhysicsAndAddsWearOnlyOnDeviceUse()
        {
            using var rig = Open(new[] { "normal", Corrupted });
            int peg = rig.Place(Value, 2);
            int wear = rig.Wear(peg);
            Vector3 pin = AddCollisionPin(rig);
            rig.Begin();

            var normal = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(normal, out var normalLaunch), Is.True);
            var normalSettings = rig.Body(normalLaunch.BodyHandle).Settings;
            float normalBounce = BounceAtPin(rig, normal, pin);
            Assert.That(rig.Wear(peg), Is.EqualTo(wear));
            var normalCollision = rig.Hit(normal, peg);
            double normalValue = rig.State(normal).BaseScore;
            Assert.That(rig.Wear(peg), Is.EqualTo(wear - 1));
            rig.Exit(normal);

            var corrupted = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(corrupted, out var corruptedLaunch), Is.True);
            Assert.That(rig.Body(corruptedLaunch.BodyHandle).Settings, Is.EqualTo(normalSettings));
            Assert.That(corruptedLaunch.LinearVelocity, Is.EqualTo(normalLaunch.LinearVelocity));
            Assert.That(BounceAtPin(rig, corrupted, pin), Is.EqualTo(normalBounce).Within(.001f));
            Assert.That(rig.Wear(peg), Is.EqualTo(wear - 1));
            Assert.That(Vector3.Distance(rig.Hit(corrupted, peg).LinearVelocity, normalCollision.LinearVelocity), Is.LessThan(.001f));
            Assert.That(rig.State(corrupted).BaseScore, Is.EqualTo(normalValue));
            Assert.That(rig.Wear(peg), Is.EqualTo(wear - 3));
        }

        [Test]
        public void PowerBumperCommitsAProjectedReflectionWithItsLastUseAndKeepsShell()
        {
            using var rig = Open(new[] { "hardened" });
            rig.DuplicateDeviceReports = true;
            int bumper = rig.Place(PowerBumper, 0, wear: 1);
            rig.Begin();
            var ball = rig.Fire();
            var (impact, physX, committed) = Collide(rig, ball, bumper, new Vector3(.8f, 0, .19f), new Vector3(-8, 0, -3));
            Vector3 normal = Vector3.ProjectOnPlane(impact.Normal, Vector3.up).normalized;
            Vector3 incoming = Vector3.ProjectOnPlane(impact.IncomingVelocity, Vector3.up);
            Vector3 expected = Vector3.Reflect(incoming, normal).normalized * 10;
            Assert.That(Vector3.Distance(committed.LinearVelocity, expected), Is.LessThan(.01f));
            Assert.That(committed.LinearVelocity.magnitude, Is.GreaterThan(physX.LinearVelocity.magnitude));
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(6));
            Assert.That(rig.Broken, Is.EqualTo(new[] { bumper }));
            Assert.That(rig.Bridge.TryGetDeviceBody(bumper, out _), Is.False);
            TestContext.WriteLine($"Power bumper: projected incident {incoming.magnitude:F3}, passive {physX.LinearVelocity.magnitude:F3}, active {committed.LinearVelocity.magnitude:F3} m/s.");
        }

        [TestCase("hardened", 6, 1)]
        [TestCase(Corrupted, 0, 2)]
        public void DeceleratorSpendsOnlyOnDownhillChangeAndKeepsShell(string type, int shell, int cost)
        {
            using var rig = Open(new[] { type });
            rig.DuplicateDeviceReports = true;
            int slow = rig.Place(Decelerator, 0, wear: 3);
            rig.Begin();
            var ball = rig.Fire();
            Collide(rig, ball, slow, Vector3.right * .8f, Vector3.left * 9);
            Assert.That(rig.Wear(slow), Is.EqualTo(3));
            Slow(rig, ball, slow);
            Assert.That(rig.Wear(slow), Is.EqualTo(3 - cost));
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(shell));
            Assert.That(rig.State(ball).PassiveBounceScale, Is.EqualTo(1));
        }

        [Test]
        public void DeceleratorLastUseRestoresPartOfTheActualPinBounceThroughExpiry()
        {
            using var rig = Open(new[] { LowBounceFixture });
            rig.DuplicateDeviceReports = true;
            int slow = rig.Place(Decelerator, 0, wear: 1);
            Vector3 pin = AddCollisionPin(rig);
            rig.Begin();
            var ball = rig.Fire();
            float baseScale = rig.State(ball).PassiveBounceScale;
            float baseBounce = BounceAtPin(rig, ball, pin);
            Slow(rig, ball, slow);
            Assert.That(rig.Broken, Is.EqualTo(new[] { slow }));
            float restored = rig.State(ball).PassiveBounceScale;
            Assert.That(restored, Is.InRange(baseScale + .01f, .99f));
            float liftedBounce = BounceAtPin(rig, ball, pin);
            Assert.That(liftedBounce, Is.EqualTo(baseBounce * restored / baseScale).Within(.07f));
            Assert.That(rig.Bridge.TryMove(ball, new Vector3(-4, .24f, 2), Vector3.zero), Is.True);
            var c = rig.Simulation.Context;
            Assert.That(c.TryGetFlying(ball, out var entity), Is.True);
            double endsAt = c.Manager.GetComponentData<TimedPassiveBounce>(entity).EndsAt;
            while (c.Round.Time + c.StepSeconds < endsAt - .00001)
            {
                rig.Step();
                Assert.That(rig.State(ball).PassiveBounceScale, Is.EqualTo(restored));
            }
            rig.Step();
            Assert.That(c.Round.Time, Is.GreaterThanOrEqualTo(endsAt - .00001));
            Assert.That(c.Manager.HasComponent<TimedPassiveBounce>(entity), Is.False);
            Assert.That(BounceAtPin(rig, ball, pin), Is.EqualTo(baseBounce).Within(.03f));
            TestContext.WriteLine($"Decelerator removed at zero wear. Isolated pin rebound {baseBounce:F3} → {liftedBounce:F3} → {baseBounce:F3} m/s.");
        }

        [TestCase(9018u, 1, false, false)]
        [TestCase(9015u, 3, true, false)]
        [TestCase(9015u, 3, true, true)]
        public void CorruptedEarnsBenefitsAndPassesTheCurrentTypeToDerivedMarbles(uint source, int count, bool replaces, bool purify)
        {
            using var rig = Open(new[] { Corrupted }, visuals: true);
            int economy = rig.Place(Economy, -4);
            int value = rig.Place(Value, -2);
            int multiplier = rig.Place(Multiplier, 0);
            int derive = rig.Place(source, 4);
            int filter = rig.Place(Filter, 7);
            var before = new[] { economy, value, multiplier, derive }.Select(rig.Wear).ToArray();
            rig.Begin();
            var ball = rig.Fire();
            long scrap = rig.Simulation.Session.BiomassScrapBalance;
            rig.Hit(ball, economy);
            rig.Hit(ball, value);
            rig.Hit(ball, multiplier);
            Assert.That(rig.Simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap + 1));
            Assert.That(rig.State(ball).BaseScore, Is.GreaterThan(3));
            Assert.That(rig.State(ball).ScoreMultiplier, Is.EqualTo(1.5));
            Assert.That(new[] { economy, value, multiplier }.Select(rig.Wear), Is.EqualTo(before.Take(3).Select(wear => wear - 2)));

            if (purify) rig.Hit(ball, filter);
            rig.Hit(ball, derive, parentSurvives: !replaces);
            Assert.That(rig.Wear(derive), Is.EqualTo(before[3] - (purify ? 1 : 2)));
            var children = rig.Simulation.Context.Marbles.Keys.Where(key => !key.Equals(ball)).ToArray();
            Assert.That(children.Length, Is.EqualTo(count));
            var context = rig.Simulation.Context;
            foreach (var child in children)
            {
                var state = rig.State(child);
                Assert.That((state.TypeId, state.RemainingShell, state.PassiveBounceScale),
                    Is.EqualTo((purify ? "normal" : Corrupted, 0, 1f)));
                Assert.That(context.TryGetFlying(child, out var entity), Is.True);
                Assert.That(context.Manager.GetComponentData<MarbleShell>(entity).ExtraDeviceDurabilityCost, Is.EqualTo(purify ? 0 : 1));
                Assert.That(rig.Bridge.TryGetState(child, out var physics), Is.True);
                Assert.That(physics.LinearVelocity.magnitude, Is.Positive);
            }
            Assert.That(rig.Simulation.Session.OriginalMarblesLaunched, Is.EqualTo(1));
        }

        [Test]
        public void FilterPurifiesInPlacePaysOnceAndFinishesFeedbackOnItsLastUse()
        {
            using var rig = Open(new[] { "normal", Corrupted }, visuals: true);
            rig.DuplicateDeviceReports = true;
            int filter = rig.Place(Filter, 0, wear: 1);
            int value = rig.Place(Value, 2);
            int multiplier = rig.Place(Multiplier, 4);
            var context = rig.Simulation.Context;
            using var presentation = new DevicePresentation(rig.Bridge, context, listenForImpacts: false);
            rig.Begin();
            presentation.Sync();
            long scrap = rig.Simulation.Session.BiomassScrapBalance;

            var normal = rig.Fire();
            rig.Hit(normal, filter);
            presentation.Sync();
            Assert.That(rig.Wear(filter), Is.EqualTo(1));
            Assert.That(context.Transients.Count, Is.Zero);
            Assert.That(rig.Simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap));
            rig.Exit(normal);

            var contaminated = rig.Fire();
            rig.Hit(contaminated, value);
            rig.Hit(contaminated, multiplier);
            Assert.That(context.TryGetFlying(contaminated, out var entity), Is.True);
            MarbleAppearanceSystem.Set(context, entity, "A", .24f, .1f, .1f);
            var before = rig.State(contaminated);
            Assert.That(rig.Bridge.TryGetState(contaminated, out var bodyState), Is.True);
            var body = rig.Body(bodyState.BodyHandle);
            var surface = body.GetComponentInChildren<MarbleShellView>();
            var shellRenderer = surface.transform.Find("ParticleSurface").GetComponent<Renderer>();
            Assert.That(shellRenderer.enabled, Is.True);
            body.Body.angularVelocity = new Vector3(.3f, 1.8f, -.6f);
            int beforeValueWear = rig.Wear(value);

            var physical = rig.Hit(contaminated, filter);
            var washed = rig.State(contaminated);
            Assert.That(physical.BodyHandle, Is.EqualTo(bodyState.BodyHandle));
            Assert.That((washed.Key, washed.StableId, washed.BaseScore, washed.ScoreMultiplier, washed.BloodInvestment),
                Is.EqualTo((before.Key, before.StableId, before.BaseScore, before.ScoreMultiplier, before.BloodInvestment)));
            Assert.That(washed.TypeId, Is.EqualTo("normal"));
            Assert.That(body.GetComponentInChildren<MarbleShellView>(), Is.Null);
            Assert.That(body.GetComponentInChildren<TMPro.TextMeshPro>().text, Is.EqualTo("A"));
            Assert.That(rig.Wear(filter), Is.Zero);
            Assert.That(rig.Simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap + 1));
            Assert.That(context.Transients.Count, Is.EqualTo(1));
            presentation.Sync();
            var pulse = presentation.GetModel(filter).transform.parent.Find($"TransientVisual {context.Transients.Items.Single().Id}");
            Assert.That(pulse, Is.Not.Null);
            Assert.That(pulse.GetComponent<MeshRenderer>().enabled, Is.True);

            rig.Hit(contaminated, value);
            Assert.That(rig.Wear(value), Is.EqualTo(beforeValueWear - 1));
            for (int i = 0; i < 20; i++) rig.Step();
            presentation.Sync();
            Assert.That(rig.Broken, Is.EqualTo(new[] { filter }));
            Assert.That(context.Transients.Count, Is.Zero);
        }

        [Test]
        public void FilterUsesConfiguredCapacityAndRewardOnItsFinalBatch()
        {
            using var rig = Open(new[] { Corrupted, Corrupted, Corrupted });
            var context = rig.Simulation.Context;
            var filter = CampaignStateUtility.Device(context, Filter);
            filter.Strength = 2;
            filter.Value = 3;
            int id = rig.Place(Filter, 0, wear: 1);
            rig.Begin();
            var shots = new[] { rig.Fire(), rig.Fire(), rig.Fire() };
            long scrap = rig.Simulation.Session.BiomassScrapBalance;
            foreach (var shot in shots) rig.Simulation.EnqueueContact(MarbleContact.ForDevice(shot, id, Vector3.zero));
            rig.Step();
            Assert.That(shots.Select(shot => rig.State(shot).TypeId), Is.EqualTo(new[] { "normal", "normal", Corrupted }));
            Assert.That(rig.Wear(id), Is.Zero);
            Assert.That(rig.Simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap + 3));
            Assert.That(context.Transients.Count, Is.EqualTo(1));
        }

        [Test]
        public void FieldSpendsConfiguredWearOncePerEntry()
        {
            using var rig = Open(new[] { Corrupted });
            int field = rig.Place(9004, 0);
            int remaining = rig.Wear(field);
            rig.Begin();
            var ball = rig.Fire();
            var context = rig.Simulation.Context;
            Assert.That(context.TryGetFlying(ball, out var entity), Is.True);
            var type = context.Manager.GetComponentData<MarbleShell>(entity);
            type.ExtraDeviceDurabilityCost = 3;
            context.Manager.SetComponentData(entity, type);

            for (int i = 0; i < 2; i++)
            {
                Assert.That(rig.Bridge.TryMove(ball, new Vector3(0, .14f, 2), Vector3.zero), Is.True);
                rig.Step();
                Assert.That(rig.Wear(field), Is.EqualTo(remaining));
                Assert.That(rig.Bridge.TryMove(ball, new Vector3(0, .14f, 0), Vector3.zero), Is.True);
                rig.Step(ball, out var motion);
                Assert.That(motion.LinearVelocity.magnitude, Is.GreaterThan(.1f));
                remaining -= 4;
                for (int step = 0; step < 3; step++) rig.Step();
                Assert.That(rig.Wear(field), Is.EqualTo(remaining));
            }
        }

        [Test]
        public void PaidBatchAcceptsLaterCorruptedMembersAndOnlyAddsTheSurchargeOnce()
        {
            using var rig = Open(new[] { "normal", Corrupted, Corrupted });
            int id = rig.Place(Value, 0, wear: 3);
            rig.Begin();
            var context = rig.Simulation.Context;
            Assert.That(context.TryGetDevice(id, out var device, out _), Is.True);
            var cleanKey = rig.Fire();
            Assert.That(context.TryGetFlying(cleanKey, out var clean), Is.True);
            Assert.That(DeviceDurabilitySystem.TryUseOnce(context, device, "batch", clean), Is.True);
            rig.Exit(cleanKey);
            Assert.That(context.TryGetFlying(rig.Fire(), out var corrupted), Is.True);
            Assert.That(rig.Wear(id), Is.EqualTo(2));
            Assert.That(DeviceDurabilitySystem.TryUseOnce(context, device, "batch", corrupted), Is.True);
            Assert.That(DeviceDurabilitySystem.TryUseOnce(context, device, "batch", corrupted), Is.True);
            Assert.That(rig.Wear(id), Is.EqualTo(1));
            var other = context.Manager.GetComponentData<MarbleShell>(corrupted);
            other.ExtraDeviceDurabilityCost = 3;
            context.Manager.SetComponentData(corrupted, other);
            Assert.That(DeviceDurabilitySystem.TryUseOnce(context, device, "batch", corrupted), Is.True);
            Assert.That(rig.Wear(id), Is.Zero);
            Assert.That(DeviceDurabilitySystem.TryUseOnce(context, device, "batch", corrupted), Is.True);
            Assert.That(DeviceDurabilitySystem.TryUseOnce(context, device, "next", corrupted), Is.False);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void StickyReservesEnoughForCorruptedReleaseAndOnlyPaysAtCompletion(int wear)
        {
            using var rig = Open(new[] { Corrupted, "normal" });
            int id = rig.Place(9001, 0, wear);
            rig.Begin();
            var context = rig.Simulation.Context;
            var first = rig.Fire();
            Assert.That(context.TryGetFlying(first, out var held), Is.True);
            Assert.That(rig.Bridge.TrySetVelocity(first, Vector3.left * 4), Is.True);
            rig.Simulation.EnqueueContact(MarbleContact.ForDevice(first, id, Vector3.zero, 4));
            rig.Step();
            Assert.That(context.Manager.HasComponent<HeldMotion>(held), Is.True);
            Assert.That(rig.Wear(id), Is.EqualTo(wear));

            var second = rig.Fire();
            Assert.That(context.TryGetFlying(second, out var unheld), Is.True);
            rig.Simulation.EnqueueContact(MarbleContact.ForDevice(second, id, Vector3.zero, 2));
            rig.Step();
            Assert.That(context.Manager.HasComponent<HeldMotion>(unheld), Is.False);
            Assert.That(rig.Wear(id), Is.EqualTo(wear));

            for (int i = 0; i < 75 && context.Manager.HasComponent<HeldMotion>(held); i++) rig.Step();
            Assert.That(context.Manager.HasComponent<HeldMotion>(held), Is.False);
            Assert.That(rig.Broken, Is.EqualTo(new[] { id }));
            Assert.That(rig.Bridge.TryGetState(first, out var released), Is.True);
            Assert.That(released.LinearVelocity.z, Is.EqualTo(-4).Within(.01f));
        }

        [Test]
        public void CorruptedWearAndScoringAreIndependentOfItsAppearance()
        {
            var reference = Run("full");
            foreach (string mode in new[] { "disabled", "missing", "error" })
                Assert.That(Run(mode), Is.EqualTo(reference), mode);

            (Vector3 position, Vector3 velocity, long score, int wear, uint rng) Run(string mode)
            {
                using var rig = Open(new[] { Corrupted }, visuals: mode != "disabled");
                if (mode == "missing") rig.Bridge.LoadTypeAppearance = _ => null;
                if (mode == "error")
                {
                    rig.Bridge.LoadTypeAppearance = id =>
                    {
                        var resource = MarbleAppearanceResource.Load(id);
                        return new MarbleAppearanceResource(resource.Prefab, "function OnSpawn() error('fixture') end");
                    };
                    LogAssert.Expect(LogType.Warning, new Regex("corrupted: OnSpawn failed"));
                }
                int value = rig.Place(Value, 3);
                rig.Begin();
                var ball = rig.Fire();
                var state = rig.Hit(ball, value);
                rig.Exit(ball);
                return (state.Position, state.LinearVelocity, rig.Simulation.Session.RoundScore,
                    rig.Wear(value), rig.Simulation.Context.Round.RandomState);
            }
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator CorruptedParticlesRenderAndPurificationRestoresTheOrdinarySurface()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device.");
            const int width = 180, height = 140, layer = 30;
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Marble.prefab");
            using var rig = Open(new[] { "normal", "clotted", "hardened", Corrupted }, visuals: true, prefab: prefab);
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var sample = new Texture2D(width, height, TextureFormat.RGB24, false);
            var strip = new Texture2D(width * 5, height, TextureFormat.RGB24, false);
            var previousTarget = RenderTexture.active;
            try
            {
                var camera = rig.Node("Board-scale marble preview", Vector3.zero).AddComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = .40f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.105f, .095f, .085f);
                camera.cullingMask = 1 << layer;
                camera.allowHDR = false;
                camera.targetTexture = target;
                var light = rig.Node("Preview light", Vector3.zero).AddComponent<Light>();
                light.transform.rotation = Quaternion.Euler(43, -33, 0);
                light.type = LightType.Directional;
                light.intensity = 1.5f;
                light.cullingMask = 1 << layer;
                Vector3 start = new Vector3(-4, .24f, 2);
                int filter = rig.Place(Filter, 0);
                rig.Begin();

                var normal = rig.Fire();
                var normalPixels = Capture(normal, 0);
                rig.Exit(normal);
                var clotted = rig.Fire();
                Capture(clotted, 1);
                rig.Exit(clotted);
                var hardened = rig.Fire();
                Capture(hardened, 2);
                rig.Exit(hardened);
                var corrupted = rig.Fire();
                yield return null;
                var corruptedPixels = Capture(corrupted, 3);
                rig.Hit(corrupted, filter);
                var purifiedPixels = Capture(corrupted, 4);
                string directory = Environment.GetEnvironmentVariable("MARBLES_CORRUPTED_REPORTS");
                if (!string.IsNullOrEmpty(directory))
                {
                    strip.Apply();
                    File.WriteAllBytes(Path.Combine(directory, "marble-surfaces.png"), strip.EncodeToPNG());
                }
                int visibleSpecks = corruptedPixels.Count(IsOlive) - normalPixels.Count(IsOlive);
                Assert.That(visibleSpecks, Is.GreaterThan(18));
                Assert.That(purifiedPixels, Is.EqualTo(normalPixels));

                static bool IsOlive(Color32 pixel) => pixel.g > 70 && pixel.b < pixel.g * .8 && pixel.r < pixel.g * 1.32;

                Color32[] Capture(MarbleKey key, int column)
                {
                    Assert.That(rig.Bridge.TryMove(key, start, Vector3.zero), Is.True);
                    Assert.That(rig.Bridge.TryGetState(key, out var state), Is.True);
                    var body = rig.Body(state.BodyHandle);
                    body.Body.rotation = Quaternion.identity;
                    rig.Step();
                    foreach (var item in body.GetComponentsInChildren<Transform>(true)) item.gameObject.layer = layer;
                    camera.transform.position = body.transform.position + new Vector3(0, 3, -1.8f);
                    camera.transform.LookAt(body.transform.position);
                    camera.Render();
                    RenderTexture.active = target;
                    sample.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    var pixels = sample.GetPixels32();
                    strip.SetPixels32(column * width, 0, width, height, pixels);
                    return pixels;
                }
            }
            finally
            {
                RenderTexture.active = previousTarget;
                UnityEngine.Object.Destroy(target);
                UnityEngine.Object.Destroy(sample);
                UnityEngine.Object.Destroy(strip);
            }
        }
#endif

        private static Vector3 AddCollisionPin(Rig rig)
        {
            var board = rig.Node("Fixture board", new Vector3(-2, .04f, 0));
            rig.Bridge.ConfigureBoardLayout(board.transform, board.AddComponent<BoardPlacementSurface>());
            rig.Bridge.ApplyBoardLayout(new BoardLayoutDefinition("Motion fixture",
                new[] { new BoardLayoutPin { x = .5f, y = .5f, radius = .1f, collisionOnly = true } },
                Array.Empty<BoardLayoutZone>()));
            return rig.Bridge.GeneratedBoardLayout.GetComponentInChildren<CapsuleCollider>().bounds.center;
        }

        private static float BounceAtPin(Rig rig, MarbleKey ball, Vector3 center)
        {
            Assert.That(rig.Bridge.TryMove(ball, center + Vector3.right * .6f, Vector3.left * 9), Is.True);
            for (int i = 0; i < 12; i++)
            {
                rig.Step(ball, out var state);
                if (state.LinearVelocity.x > 0) return state.LinearVelocity.x;
            }
            Assert.Fail("The marble did not rebound off the fixed pin.");
            return 0;
        }

        private static MarblePhysicsState Slow(Rig rig, MarbleKey ball, int device)
        {
            var (_, before, after) = Collide(rig, ball, device, new Vector3(.8f, 0, .23f), new Vector3(-6, 0, -3));
            Assert.That(before.LinearVelocity.z, Is.LessThan(-.2f));
            Assert.That(after.LinearVelocity.z, Is.EqualTo(before.LinearVelocity.z * .32f).Within(.01f));
            Assert.That(after.LinearVelocity.x, Is.EqualTo(before.LinearVelocity.x).Within(.001f));
            Assert.That(after.LinearVelocity.y, Is.EqualTo(before.LinearVelocity.y).Within(.001f));
            return after;
        }

        private static (MarbleContact impact, MarblePhysicsState physX, MarblePhysicsState committed) Collide(
            Rig rig, MarbleKey ball, int device, Vector3 approach, Vector3 velocity)
        {
            var center = rig.Device(device).transform.position;
            Assert.That(rig.Bridge.TryMove(ball, center + Vector3.up * .24f + approach, velocity), Is.True);
            for (int step = 0; step < 14; step++)
            {
                rig.Step(ball, out var physX);
                var impact = rig.Contacts.Find(contact => contact.DeviceInstanceId == device && contact.HasImpact);
                if (!impact.HasImpact) continue;
                Assert.That(rig.Bridge.TryGetState(ball, out var committed), Is.True);
                return (impact, physX, committed);
            }
            Assert.Fail($"No solid contact with device {device}.");
            return default;
        }
    }
}
