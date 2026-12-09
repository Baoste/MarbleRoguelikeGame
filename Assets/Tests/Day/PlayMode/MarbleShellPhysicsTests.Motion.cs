using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MarblesECS.PhysX;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MarblesECS.Tests
{
    public sealed partial class MarbleShellPhysicsTests
    {
        private const uint PowerBumper = 9037, Decelerator = 9038;
        private const string Slipstream = "slipstream";

        [Test]
        public void SlipstreamScalesPassiveBounceOnFixedPinsAndInstalledDevices()
        {
            using var rig = Open(new[] { "normal", Slipstream });
            int peg = rig.Place(Value, 2);
            Vector3 pin = AddCollisionPin(rig);
            rig.Begin();
            Vector3 gravity = Physics.gravity;
            var normal = rig.Fire();
            float normalPin = BounceAtPin(rig, normal, pin);
            float normalDevice = Collide(rig, normal, peg, Vector3.right * .8f, Vector3.left * 9).physX.LinearVelocity.x;
            rig.Exit(normal);
            var slip = rig.Fire();
            float scale = rig.State(slip).PassiveBounceScale;
            float slipPin = BounceAtPin(rig, slip, pin);
            float slipDevice = Collide(rig, slip, peg, Vector3.right * .8f, Vector3.left * 9).physX.LinearVelocity.x;

            Assert.That(normalPin, Is.EqualTo(9 * .8f).Within(.1f));
            Assert.That(normalDevice, Is.EqualTo(9 * .8f).Within(.1f));
            Assert.That(slipPin, Is.EqualTo(normalPin * scale).Within(.05f));
            Assert.That(slipDevice, Is.EqualTo(normalDevice * scale).Within(.05f));
            Assert.That(rig.State(slip).RemainingShell, Is.Zero);
            Assert.That(rig.State(slip).BaseScore, Is.EqualTo(4));
            Assert.That(Physics.gravity, Is.EqualTo(gravity));
            var context = rig.Simulation.Context;
            Assert.That(context.TryGetFlying(slip, out var entity), Is.True);
            AttributeRuntime.SetBase(context, entity, GameAttribute.BALL_BOUNCE, 1.1);
            rig.Step();
            Assert.That(BounceAtPin(rig, slip, pin), Is.EqualTo(9 * 1.1f * scale).Within(.08f));
            TestContext.WriteLine($"Outgoing normal/slipstream m/s: fixed pin {normalPin:F3}/{slipPin:F3}, value peg {normalDevice:F3}/{slipDevice:F3}.");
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

        [Test]
        public void DeceleratorSpendsOnlyOnDownhillChangeAndKeepsShell()
        {
            using var rig = Open(new[] { "hardened" });
            rig.DuplicateDeviceReports = true;
            int slow = rig.Place(Decelerator, 0, wear: 2);
            rig.Begin();
            var ball = rig.Fire();
            Collide(rig, ball, slow, Vector3.right * .8f, Vector3.left * 9);
            Assert.That(rig.Wear(slow), Is.EqualTo(2));
            Slow(rig, ball, slow);
            Assert.That(rig.Wear(slow), Is.EqualTo(1));
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(6));
            Assert.That(rig.State(ball).PassiveBounceScale, Is.EqualTo(1));
        }

        [Test]
        public void DeceleratorLastUseRestoresPartOfTheActualPinBounceThroughExpiry()
        {
            using var rig = Open(new[] { Slipstream });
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

        [TestCase(9018u, 1, false)]
        [TestCase(9015u, 3, true)]
        public void SlipstreamEarnsBenefitsAndPassesItsMotionStateToDerivedMarbles(uint source, int count, bool replaces)
        {
            using var rig = Open(new[] { Slipstream }, visuals: true);
            int economy = rig.Place(Economy, -4);
            int value = rig.Place(Value, -2);
            int multiplier = rig.Place(Multiplier, 0);
            int slow = rig.Place(Decelerator, 2);
            int derive = rig.Place(source, 4);
            rig.Begin();
            var ball = rig.Fire();
            long scrap = rig.Simulation.Session.BiomassScrapBalance;
            rig.Hit(ball, economy);
            rig.Hit(ball, value);
            rig.Hit(ball, multiplier);
            Assert.That(rig.Simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap + 1));
            Assert.That(rig.State(ball).BaseScore, Is.GreaterThan(3));
            Assert.That(rig.State(ball).ScoreMultiplier, Is.EqualTo(1.5));
            Slow(rig, ball, slow);
            float scale = rig.State(ball).PassiveBounceScale;
            rig.Hit(ball, derive, parentSurvives: !replaces);

            var children = rig.Simulation.Context.Marbles.Keys.Where(key => !key.Equals(ball)).ToArray();
            Assert.That(children.Length, Is.EqualTo(count));
            foreach (var child in children)
            {
                var state = rig.State(child);
                Assert.That((state.TypeId, state.RemainingShell), Is.EqualTo((Slipstream, 0)));
                Assert.That(state.PassiveBounceScale, Is.EqualTo(scale));
                Assert.That(rig.Bridge.TryGetState(child, out var physics), Is.True);
                var childBody = rig.Body(physics.BodyHandle);
                Assert.That(childBody.Settings.PassiveBounceScale, Is.EqualTo(scale));
                var childTrail = childBody.GetComponentInChildren<TrailRenderer>();
                Assert.That(childTrail, Is.Not.Null);
                Assert.That(childTrail.time, Is.EqualTo(.052f).Within(.001f));
                Assert.That(childTrail.positionCount, Is.Zero);
                Assert.That(physics.LinearVelocity.magnitude, Is.Positive);
            }
            Assert.That(rig.Simulation.Session.OriginalMarblesLaunched, Is.EqualTo(1));
        }

        [Test]
        public void RemovalRecyclingAndRoundEndClearTheCorrectionAndItsTrail()
        {
            using var rig = Open(new[] { Slipstream, Slipstream, Slipstream, "normal" }, visuals: true);
            int slow = rig.Place(Decelerator, 0);
            rig.Begin();
            var first = rig.Fire();
            float baseScale = rig.State(first).PassiveBounceScale;
            var state = Slow(rig, first, slow);
            var pooled = rig.Body(state.BodyHandle);
            var trail = pooled.GetComponentInChildren<TrailRenderer>();
            Assert.That(trail, Is.Not.Null);
            Assert.That(trail.time, Is.EqualTo(.052f).Within(.001f));
            var c = rig.Simulation.Context;
            Assert.That(DevicePlacementSystem.ReturnToInventory(c, slow), Is.True);
            Assert.That(rig.State(first).PassiveBounceScale, Is.EqualTo(baseScale));
            Assert.That(trail.time, Is.EqualTo(.095f).Within(.001f));
            Assert.That(rig.Bridge.TryMove(first, new Vector3(-4, .24f, 2), Vector3.zero), Is.True);
            Assert.That(DevicePlacementSystem.Place(c, slow, 0, 0, .15f), Is.True);
            Slow(rig, first, slow);
            trail.AddPosition(pooled.transform.position);
            rig.Exit(first);
            Assert.That(trail.emitting, Is.False);
            Assert.That(trail.positionCount, Is.Zero);
            Assert.That(pooled.HasSettings, Is.False);
            Assert.That(pooled.Settings.PassiveBounceScale, Is.EqualTo(1));

            var second = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(second, out var reused), Is.True);
            Assert.That(reused.BodyHandle, Is.EqualTo(state.BodyHandle));
            Assert.That(rig.State(second).PassiveBounceScale, Is.EqualTo(baseScale));
            Assert.That(trail.time, Is.EqualTo(.095f).Within(.001f));
            Slow(rig, second, slow);
            Assert.That(c.TryGetFlying(second, out var entity), Is.True);
            rig.Exit(second);
            Assert.That(c.Manager.Exists(entity), Is.False);

            var waiting = rig.Fire();
            Slow(rig, waiting, slow);
            Assert.That(rig.Bridge.TryMove(waiting, new Vector3(-4, .24f, 2), Vector3.zero), Is.True);
            var final = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(final, out var finalState), Is.True);
            Assert.That(rig.Body(finalState.BodyHandle).GetComponentsInChildren<TrailRenderer>(), Is.Empty);
            rig.Exit(final);
            Assert.That(rig.Simulation.Session.Phase, Is.EqualTo(RoundPhase.Draining));
            Assert.That(rig.State(waiting).PassiveBounceScale, Is.GreaterThan(baseScale));
            rig.Exit(waiting);
            Assert.That(rig.Simulation.Session.Phase, Is.EqualTo(RoundPhase.Won).Or.EqualTo(RoundPhase.Lost));
            Assert.That(rig.Bridge.ActiveBodyCount, Is.Zero);
            Assert.That(trail.positionCount, Is.Zero);
        }

        [Test]
        public void MotionAndScoringAreIdenticalWithoutTheSlipstreamPresentation()
        {
            var reference = Run("full");
            foreach (string mode in new[] { "disabled", "missing", "error" })
                Assert.That(Run(mode), Is.EqualTo(reference), mode);

            (Vector3 position, Vector3 velocity, float bounce, long score, int wear, uint rng) Run(string mode)
            {
                using var rig = Open(new[] { Slipstream }, visuals: mode != "disabled");
                if (mode == "missing") rig.Bridge.LoadTypeAppearance = _ => null;
                if (mode == "error")
                {
                    rig.Bridge.LoadTypeAppearance = id =>
                    {
                        var resource = MarbleAppearanceResource.Load(id);
                        return new MarbleAppearanceResource(resource.Prefab, resource.LuaSource +
                            "\nfunction OnPassiveBounceChanged() error('fixture') end");
                    };
                    LogAssert.Expect(LogType.Warning, new Regex("slipstream: OnPassiveBounceChanged failed"));
                }
                int slow = rig.Place(Decelerator, 0);
                int value = rig.Place(Value, 3);
                rig.Begin();
                var ball = rig.Fire();
                var state = Slow(rig, ball, slow);
                float scale = rig.State(ball).PassiveBounceScale;
                rig.Hit(ball, value);
                rig.Exit(ball);
                return (state.Position, state.LinearVelocity, scale, rig.Simulation.Session.RoundScore,
                    rig.Wear(slow), rig.Simulation.Context.Round.RandomState);
            }
        }

        [Test]
        public void MatchedLaunchesMeasureSlipstreamAndBothMovementDevices()
        {
            uint seed = 37491;
            const int samples = 32;
            var offsets = new float[samples];
            for (int i = 0; i < offsets.Length; i++) offsets[i] = .257f + .068f * (float)MarbleRules.NextRandom(ref seed);
            var normal = Measure("normal", Light);
            var slip = Measure(Slipstream, Light);
            var boosted = Measure(Slipstream, PowerBumper);
            var slowed = Measure(Slipstream, Decelerator);
            Assert.That(slip.hits / normal.hits, Is.InRange(.4, .6), "downstream uses with matched input");
            Assert.That(slip.seconds, Is.LessThan(normal.seconds));
            Assert.That(boosted.hits, Is.GreaterThan(slip.hits));
            Assert.That(slowed.hits, Is.GreaterThan(slip.hits));
            Assert.That(boosted.score, Is.GreaterThan(slip.score));
            Assert.That(slowed.score, Is.GreaterThan(slip.score));

            (double hits, double seconds, double score) Measure(string type, uint motionDevice)
            {
                using var rig = Open(Enumerable.Repeat(type, samples).ToArray());
                var plane = rig.Node("Motion comparison plane", Vector3.zero).transform;
                plane.rotation = Quaternion.Euler(-90, 0, 0);
                rig.Bridge.ConfigureDevicePlacement(plane);
                int motion = rig.Place(motionDevice, 0, wear: 160);
                int first = rig.Place(Value, 1.5f, wear: 160, z: -.65f);
                int second = rig.Place(Value, 2.95f, wear: 160, z: -.65f);
                AddExit(new Vector3(0, .24f, -4), new Vector3(12, 30, .3f));
                AddExit(new Vector3(0, .24f, 4), new Vector3(12, 30, .3f));
                AddExit(new Vector3(5.5f, .24f, 0), new Vector3(.3f, 30, 9));
                AddExit(new Vector3(-5.5f, .24f, 0), new Vector3(.3f, 30, 9));
                rig.Begin();
                rig.Simulation.ApplyGlobalAttribute(1, GameAttribute.BALL_GRAVITY_MOD, AttributeOperation.Set, .3);
                rig.Simulation.ApplyGlobalAttribute(2, GameAttribute.BALL_LIFETIME, AttributeOperation.Set, 8);
                double time = 0;
                int exits = 0;
                foreach (float offset in offsets)
                {
                    var ball = rig.Fire();
                    Assert.That(rig.Bridge.TryMove(ball, plane.TransformPoint(offset, .24f, 1.7f),
                        plane.TransformDirection(Vector3.back * 7)), Is.True);
                    int steps = 0;
                    while (rig.Bridge.ActiveBodyCount > 0 && steps < 900) { rig.Step(); steps++; }
                    Assert.That(rig.Bridge.ActiveBodyCount, Is.Zero, $"No recycle for {type}/{motionDevice} at {offset:F4}");
                    if (rig.Simulation.TryDequeueScore(out _)) exits++;
                    time += steps * rig.Simulation.Context.StepSeconds;
                }
                int hits = 320 - rig.Wear(first) - rig.Wear(second);
                double score = rig.Simulation.Session.RoundScore / (double)samples;
                TestContext.WriteLine($"{type}, device {motionDevice}: n={samples}, downstream uses {hits}, mean {hits / (double)samples:F4}, " +
                    $"motion uses {160 - rig.Wear(motion)}, time {time / samples:F4}s, mean score {score:F4}, " +
                    $"total {rig.Simulation.Session.RoundScore}, scored exits {exits}/{samples}.");
                Assert.That(exits, Is.EqualTo(samples));
                return (hits / (double)samples, time / samples, score);

                void AddExit(Vector3 position, Vector3 extents)
                {
                    var exit = rig.Node("Comparison scoring boundary", plane.TransformPoint(position));
                    exit.transform.rotation = plane.rotation;
                    var zone = exit.AddComponent<MarbleZone>();
                    zone.RushEnabled = zone.ScoreStackEnabled = false;
                    var trigger = exit.AddComponent<BoxCollider>();
                    trigger.isTrigger = true;
                    trigger.size = extents;
                }
            }
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator SlipstreamHighlightAndShortenedTrailRenderAtBoardScale()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device.");
            const int width = 220, height = 160, layer = 30;
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Marble.prefab");
            using var rig = Open(new[] { "normal", Slipstream, Slipstream, Slipstream }, visuals: true, prefab: prefab);
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var sample = new Texture2D(width, height, TextureFormat.RGB24, false);
            var strip = new Texture2D(4 * width, height, TextureFormat.RGB24, false);
            var previousTarget = RenderTexture.active;
            float previousCapture = Time.captureDeltaTime;
            try
            {
                var camera = rig.Node("Board-scale slipstream preview", Vector3.zero).AddComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = .4f;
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
                Time.captureDeltaTime = 1f / 60;
                int slow = rig.Place(Decelerator, 0);
                rig.Begin();

                var normal = rig.Fire();
                Assert.That(rig.Bridge.TryMove(normal, start, Vector3.zero), Is.True);
                yield return null;
                var normalPixels = Capture(normal, 0);
                rig.Exit(normal);

                var idle = rig.Fire();
                Assert.That(rig.Bridge.TryMove(idle, start, Vector3.zero), Is.True);
                yield return null;
                var idlePixels = Capture(idle, 1);
                Assert.That(View(idle).GetComponentInChildren<TrailRenderer>().emitting, Is.False);
                rig.Exit(idle);

                var moving = rig.Fire();
                Assert.That(rig.Bridge.TryMove(moving, start, Vector3.right * 4), Is.True);
                for (int frame = 0; frame < 9; frame++) { rig.Step(); yield return null; }
                var movingPixels = Capture(moving, 2);
                var trail = View(moving).GetComponentInChildren<TrailRenderer>();
                int longPoints = trail.positionCount;
                Assert.That(trail.emitting, Is.True);
                rig.Exit(moving);

                var slowed = rig.Fire();
                Slow(rig, slowed, slow);
                Assert.That(rig.Bridge.TryMove(slowed, start, Vector3.right * 4), Is.True);
                for (int frame = 0; frame < 9; frame++) { rig.Step(); yield return null; }
                var slowedPixels = Capture(slowed, 3);
                int shortPoints = View(slowed).GetComponentInChildren<TrailRenderer>().positionCount;

                int highlight = CyanPixels(idlePixels, outsideCore: false) - CyanPixels(normalPixels, outsideCore: false);
                int longTail = CyanPixels(movingPixels, outsideCore: true);
                int shortTail = CyanPixels(slowedPixels, outsideCore: true);
                string directory = Environment.GetEnvironmentVariable("MARBLES_PHASE4_REPORTS");
                if (!string.IsNullOrEmpty(directory))
                {
                    strip.Apply();
                    File.WriteAllBytes(Path.Combine(directory, "Slipstream-at-board-scale.png"), strip.EncodeToPNG());
                }
                TestContext.WriteLine($"Cyan pixels: stationary band {highlight}, moving trail {longTail}, slowed trail {shortTail}. " +
                    $"Trail samples {longPoints} → {shortPoints}.");
                Assert.That(highlight, Is.GreaterThan(30));
                Assert.That(longPoints, Is.GreaterThan(shortPoints));
                Assert.That(longTail, Is.GreaterThan(shortTail + 10));
                rig.Exit(slowed);

                MarbleBody View(MarbleKey key)
                {
                    Assert.That(rig.Bridge.TryGetState(key, out var state), Is.True);
                    return rig.Body(state.BodyHandle);
                }

                Color32[] Capture(MarbleKey key, int column)
                {
                    var body = View(key);
                    foreach (var item in body.GetComponentsInChildren<Transform>(true)) item.gameObject.layer = layer;
                    camera.transform.position = body.transform.position + new Vector3(0, 3, -1.8f);
                    camera.transform.LookAt(body.transform.position);
                    camera.Render();
                    RenderTexture.active = target;
                    sample.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    var image = sample.GetPixels32();
                    strip.SetPixels32(column * width, 0, width, height, image);
                    return image;
                }

                int CyanPixels(Color32[] pixels, bool outsideCore)
                {
                    int cyan = 0;
                    for (int y = 0; y < height; y++)
                        for (int x = 0; x < width; x++)
                        {
                            int dx = x - width / 2, dy = y - height / 2;
                            if ((dx * dx + dy * dy > 22 * 22) != outsideCore) continue;
                            var pixel = pixels[y * width + x];
                            if (pixel.g > pixel.r + 14 && pixel.b > pixel.r + 14 && pixel.b > 75) cyan++;
                        }
                    return cyan;
                }
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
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
