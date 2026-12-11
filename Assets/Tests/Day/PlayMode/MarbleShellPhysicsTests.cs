using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MarblesECS.PhysX;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace MarblesECS.Tests
{
    public sealed partial class MarbleShellPhysicsTests
    {
        private const uint Light = 9035, Heavy = 9036, Economy = 9033, Value = 9034, Multiplier = 9040;
        private static readonly Vector3 Parking = new Vector3(0, .24f, 6);
        private readonly List<Scene> scenes = new List<Scene>();

        [UnityTearDown]
        public IEnumerator UnloadScenes()
        {
            foreach (var scene in scenes)
                if (scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
            scenes.Clear();
        }

        [Test]
        public void SixPointShellCanTakeThreeLightHitsOrOneHeavyHitIncludingLastWear()
        {
            using var rig = Open(new[] { "hardened", "normal", "hardened" });
            int first = rig.Place(Light, -4);
            int second = rig.Place(Light, -2);
            int last = rig.Place(Light, 0, wear: 1);
            int heavy = rig.Place(Heavy, 3, wear: 1);
            var pin = rig.Node("Fixed pin", new Vector3(0, .24f, 3));
            pin.AddComponent<SphereCollider>().radius = .22f;
            pin.AddComponent<MarblePin>().ScoreMultiplier = 1;
            rig.Begin();
            int firstWear = rig.Wear(first);
            int secondWear = rig.Wear(second);
            rig.Simulation.ApplyGlobalAttribute(2, GameAttribute.BALL_BOUNCE, AttributeOperation.Set, .5);

            var ball = rig.Fire();
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(6));
            var fixedResult = rig.Hit(ball, pin.transform.position, c => c.IsPin);
            Assert.That(fixedResult.LinearVelocity.x, Is.Positive);
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(6));
            Assert.That(rig.State(ball).ScoreMultiplier, Is.EqualTo(1));
            rig.Hit(ball, first);
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(4));
            rig.Hit(ball, second);
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(2));
            rig.Hit(ball, last);
            Assert.That(rig.State(ball).RemainingShell, Is.Zero);
            Assert.That(rig.Broken, Is.EqualTo(new[] { last }));
            Assert.That(rig.Wear(first), Is.EqualTo(firstWear - 1));
            Assert.That(rig.Wear(second), Is.EqualTo(secondWear - 1));
            rig.Exit(ball);

            ball = rig.Fire();
            Assert.That(rig.State(ball).TypeId, Is.EqualTo("normal"));
            Assert.That(rig.Hit(ball, heavy).LinearVelocity.x, Is.Positive);
            Assert.That(rig.Hit(ball, first).LinearVelocity.x, Is.Positive);
            Assert.That(rig.Wear(heavy), Is.EqualTo(1));
            Assert.That(rig.Wear(first), Is.EqualTo(firstWear - 1));
            rig.Exit(ball);

            ball = rig.Fire();
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(6));
            rig.Hit(ball, heavy);
            Assert.That(rig.State(ball).RemainingShell, Is.Zero);
            Assert.That(rig.Broken, Is.EqualTo(new[] { last, heavy }));
            rig.CoastPast(ball, 3);
            Assert.That(rig.State(ball).RemainingShell, Is.Zero);
            TestContext.WriteLine("PhysX hard shell: fixed pin 6, three light contacts 6→4→2→0, one heavy contact 6→0. Both final uses completed.");
        }

        [Test]
        public void EconomyValueAndMultiplierSpendWearBeforeTheirNormalReward()
        {
            using var rig = Open(new[] { "clotted", "clotted" });
            int economy = rig.Place(Economy, -3);
            int value = rig.Place(Value, 0, wear: 1);
            int multiplier = rig.Place(Multiplier, 3);
            rig.Begin();
            int economyWear = rig.Wear(economy);
            var ball = rig.Fire();
            var original = rig.State(ball);
            Assert.That(original.RemainingShell, Is.EqualTo(2));
            rig.Hit(ball, economy);
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(1));
            Assert.That(rig.State(ball).BaseScore, Is.EqualTo(original.BaseScore));
            Assert.That(rig.Wear(economy), Is.EqualTo(economyWear - 1));
            Assert.That(rig.Simulation.Session.BiomassScrapBalance, Is.Zero);
            rig.Hit(ball, value);
            Assert.That(rig.State(ball).RemainingShell, Is.Zero);
            Assert.That(rig.Broken, Is.EqualTo(new[] { value }));
            Assert.That(rig.State(ball).StableId, Is.EqualTo(original.StableId));
            Assert.That(rig.State(ball).BaseScore, Is.EqualTo(original.BaseScore));
            rig.Hit(ball, economy);
            Assert.That(rig.Simulation.Session.BiomassScrapBalance, Is.EqualTo(1));
            Assert.That(rig.State(ball).BaseScore, Is.EqualTo(original.BaseScore * .5));
            rig.Exit(ball);

            ball = rig.Fire();
            int wear = rig.Wear(multiplier);
            for (int points = 1; points >= 0; points--)
            {
                rig.Hit(ball, multiplier);
                Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(points));
                Assert.That(rig.State(ball).ScoreMultiplier, Is.EqualTo(1));
            }
            rig.Hit(ball, multiplier);
            Assert.That(rig.State(ball).ScoreMultiplier, Is.EqualTo(1.5));
            Assert.That(rig.Wear(multiplier), Is.EqualTo(wear - 3));
            TestContext.WriteLine("PhysX economy and value spent 1 wear per shell hit. Multi Ding granted its once-per-ball reward only on the third visit.");
        }

        [Test]
        public void ContactsInOneStepFollowPhysXSubstepsAndDeduplicateTheBreakingContact()
        {
            using var rig = Open(new[] { "clotted" }, dt: .12f);
            int downstream = rig.Place(Multiplier, 3);
            int middle = rig.Place(Multiplier, 0);
            int upstream = rig.Place(Multiplier, -3);
            MakeSensor(downstream, .45f);
            MakeSensor(middle, 0);
            MakeSensor(upstream, -.45f);
            rig.Begin();
            var ball = rig.Fire();
            rig.DuplicateDeviceReports = true;
            Assert.That(rig.Bridge.TryMove(ball, new Vector3(-.73f, .24f, 0), Vector3.right * 13), Is.True);
            rig.Step();

            var contacts = rig.Contacts.Where(c => c.Kind == MarbleContactKind.Device).ToArray();
            Assert.That(contacts.Select(c => c.DeviceInstanceId), Is.EqualTo(new[] { upstream, middle, downstream }));
            Assert.That(contacts.Select(c => c.PhysicsSubstep).Distinct().Count(), Is.EqualTo(3));
            Assert.That(rig.State(ball).RemainingShell, Is.Zero);
            Assert.That(rig.State(ball).ScoreMultiplier, Is.EqualTo(1.5));
            Assert.That(rig.Simulation.Context.TryGetFlying(ball, out var entity), Is.True);
            Assert.That(rig.Simulation.Context.Manager.GetComponentData<BallFeatures>(entity).FirstTriggeredDeviceId, Is.EqualTo(downstream));
            foreach (int id in new[] { upstream, middle, downstream }) Assert.That(rig.Wear(id), Is.EqualTo(13));
            TestContext.WriteLine("One ECS step, PhysX substeps " + string.Join(", ", contacts.Select(c => c.PhysicsSubstep)) +
                ". Reverse instance IDs and duplicate delivery left only the downstream reward.");

            void MakeSensor(int id, float x)
            {
                var body = rig.Device(id);
                var capsule = body.GetComponentsInChildren<CapsuleCollider>(true).Single();
                capsule.isTrigger = true;
                capsule.radius = .032f;
                body.transform.position = new Vector3(x, 0, 0);
            }
        }

        [TestCase(9018u, 1, false)]
        [TestCase(9015u, 3, true)]
        public void DerivedMarblesWaitForTheNextContactAndInheritTheTypeAndMotion(uint definition, int count, bool replacesParent)
        {
            using var rig = Open(new[] { "clotted" });
            int device = rig.Place(definition, 0);
            rig.Begin();
            rig.Simulation.ApplyGlobalAttribute(2, GameAttribute.BALL_BOUNCE, AttributeOperation.Set, .35);
            var ball = rig.Fire();
            int wear = rig.Wear(device);
            for (int points = 1; points >= 0; points--)
            {
                rig.Hit(ball, device);
                Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(points));
                Assert.That(rig.Bridge.ActiveBodyCount, Is.EqualTo(1));
            }
            rig.Hit(ball, device, parentSurvives: !replacesParent);
            Assert.That(rig.Wear(device), Is.EqualTo(wear - 3));
            Assert.That(rig.Simulation.Session.OriginalMarblesLaunched, Is.EqualTo(1));
            var children = rig.Simulation.Context.Marbles.Keys.Where(key => !key.Equals(ball)).ToArray();
            Assert.That(children.Length, Is.EqualTo(count));
            foreach (var child in children)
            {
                var state = rig.State(child);
                Assert.That((state.TypeId, state.InitialShell, state.RemainingShell), Is.EqualTo(("clotted", 0, 0)));
                Assert.That(state.Restitution, Is.EqualTo(.35f).Within(.0001f));
                Assert.That(rig.Bridge.TryGetState(child, out var physics), Is.True);
                Assert.That(physics.LinearVelocity.magnitude, Is.GreaterThan(0));
                Assert.That(rig.Simulation.Context.TryGetFlying(child, out var entity), Is.True);
                var context = rig.Simulation.Context;
                Assert.That(context.Manager.GetComponentData<BallFeatures>(entity).SpawnSourceId, Is.EqualTo(device));
                Assert.That(context.Manager.GetComponentData<Lifetime>(entity).ExpireTick, Is.GreaterThan(context.Round.Tick));
            }
            Assert.That(rig.Bridge.ActiveBodyCount, Is.EqualTo(replacesParent ? count : count + 1));
            TestContext.WriteLine($"Device {definition}: shell 2→1→0, {count} descendants on the third hit, supply cursor still 1.");
        }

        [Test]
        public void ExitValueAndPoolAreIdenticalWithVisualsDisabledMissingOrThrowing()
        {
            var visible = RunExitFixture("visible");
            foreach (string variant in new[] { "disabled", "missing", "empty-lua", "lua-error" })
            {
                var result = RunExitFixture(variant);
                Assert.That((result.score, result.wear, result.random, result.unbrokenRatio),
                    Is.EqualTo((visible.score, visible.wear, visible.random, visible.unbrokenRatio)));
                Assert.That(Vector3.Distance(result.motion, visible.motion), Is.LessThan(.0001f));
                Assert.That(Vector3.Distance(result.position, visible.position), Is.LessThan(.0001f));
            }
        }

        [UnityTest]
        public IEnumerator MarblePackLuaControlsCrackStageFlashAndBurst()
        {
            using var rig = Open(new[] { "hardened" }, visuals: true);
            rig.Bridge.LoadTypeAppearance = id => new MarbleAppearanceResource(MarbleAppearanceResource.Load(id).Prefab, @"
                function OnSpawn() return 2 end
                function OnShellChanged() return 1, 0.75 end
                function OnShellBroken() return 0.65 end");
            int light = rig.Place(Light, 0);
            int heavy = rig.Place(Heavy, 3);
            rig.Begin();
            var ball = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(ball, out var state), Is.True);
            var view = rig.Body(state.BodyHandle).GetComponentInChildren<MarbleShellView>();
            var surface = view.transform.Find("ShellSurface").GetComponent<Renderer>();
            var shard = view.transform.Find("Shell fragment 1").gameObject;
            var block = new MaterialPropertyBlock();
            surface.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_CrackStage"), Is.EqualTo(2));
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(6));

            rig.Hit(ball, light);
            surface.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_CrackStage"), Is.EqualTo(1));
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(4));

            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = .1f;
                for (int i = 0; i < 3; i++) yield return null;
                surface.GetPropertyBlock(block);
                Assert.That(block.GetFloat("_HitFlash"), Is.GreaterThan(.25f));

                rig.Hit(ball, heavy);
                Assert.That(surface.enabled, Is.False);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.That(shard.activeSelf, Is.True);
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(shard.activeSelf, Is.False);
            }
            finally { Time.captureDeltaTime = previousCapture; }
        }

        [UnityTest]
        public IEnumerator RecontactWithZeroShellDoesNotRestartTheBreakBurst()
        {
            using var rig = Open(new[] { "clotted" }, visuals: true);
            int light = rig.Place(Light, 0);
            rig.Begin();
            int lightWear = rig.Wear(light);
            var ball = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(ball, out var state), Is.True);
            var view = rig.Body(state.BodyHandle).GetComponentInChildren<MarbleShellView>();
            var shard = view.transform.Find("Shell fragment 1");
            rig.Hit(ball, light);
            Assert.That(shard.gameObject.activeSelf, Is.True);
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60;
                yield return null;
                yield return null;
            }
            finally { Time.captureDeltaTime = previousCapture; }

            float distance = shard.localPosition.magnitude;
            Assert.That(distance, Is.GreaterThan(.51f));
            rig.Hit(ball, light);
            Assert.That(shard.localPosition.magnitude, Is.EqualTo(distance));
            Assert.That(rig.Wear(light), Is.EqualTo(lightWear - 1));
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator ShellMaterialsAndCracksRenderAtBoardScale()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device.");
            const int width = 1050, height = 160;
            const int layer = 30;
            var floor = new GameObject("Board-scale shell preview");
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previousTarget = RenderTexture.active;
            try
            {
                var camera = new GameObject("Preview camera").AddComponent<Camera>();
                camera.transform.SetParent(floor.transform, false);
                camera.transform.position = new Vector3(0, 3, -1.8f);
                camera.transform.LookAt(Vector3.zero);
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = .4f;
                camera.cullingMask = 1 << layer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.105f, .095f, .085f);
                camera.allowHDR = false;
                camera.targetTexture = target;

                var light = new GameObject("Preview light").AddComponent<Light>();
                light.transform.SetParent(floor.transform, false);
                light.transform.rotation = Quaternion.Euler(43, -33, 0);
                light.type = LightType.Directional;
                light.intensity = 1.5f;
                light.cullingMask = 1 << layer;

                var core = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Marble.prefab");
                Assert.That(core, Is.Not.Null);
                int[] remainingBySample = { 0, 2, 1, 6, 4, 2, 0 };
                var centers = new Vector2Int[remainingBySample.Length];
                for (int i = 0; i < centers.Length; i++)
                {
                    var ball = Object.Instantiate(core, floor.transform, false);
                    ball.transform.localScale = Vector3.one * .2f;
                    ball.transform.localPosition = Vector3.right * ((i - 3) * .64f);
                    foreach (var collider in ball.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                    if (ball.TryGetComponent<Rigidbody>(out var body)) body.isKinematic = true;
                    if (i != 0)
                    {
                        string type = i <= 2 ? "clotted" : "hardened";
                        int initial = i <= 2 ? 2 : 6;
                        int remaining = remainingBySample[i];
                        var resource = MarbleAppearanceResource.Load(type);
                        var view = Object.Instantiate(resource.Prefab, ball.transform, false).GetComponent<MarbleShellView>();
                        var shell = new MarbleShell(type, initial);
                        if (remaining == 0) view.Show(shell, resource.LuaSource);
                        shell.RemainingPoints = remaining;
                        if (remaining == 0) view.Change(shell, initial);
                        else view.Show(shell, resource.LuaSource);
                    }
                    foreach (var item in ball.GetComponentsInChildren<Transform>(true)) item.gameObject.layer = layer;
                    Vector3 viewport = camera.WorldToViewportPoint(ball.transform.position);
                    centers[i] = new Vector2Int(Mathf.RoundToInt(viewport.x * width), Mathf.RoundToInt(viewport.y * height));
                }
                yield return null;
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                Color32[] image = pixels.GetPixels32();
                int thin = ChangedPixels(0, 1), thinCrack = ChangedPixels(1, 2), thick = ChangedPixels(1, 3);
                int openCracks = ChangedPixels(3, 4), loosePlates = ChangedPixels(4, 5), burst = ChangedPixels(0, 6);
                TestContext.WriteLine($"Changed pixels at board scale: thin {thin}, thin crack {thinCrack}, thick {thick}, " +
                    $"open cracks {openCracks}, loose plates {loosePlates}, burst {burst}.");
                string directory = Environment.GetEnvironmentVariable("MARBLES_PHASE3_REPORTS");
                if (!string.IsNullOrEmpty(directory)) File.WriteAllBytes(Path.Combine(directory, "Shell-stages.png"), pixels.EncodeToPNG());
                Assert.That(new[] { thin, thinCrack, thick, openCracks, loosePlates, burst }, Has.All.GreaterThan(25));

                int ChangedPixels(int first, int second)
                {
                    int changed = 0;
                    for (int y = -27; y <= 27; y++)
                        for (int x = -27; x <= 27; x++)
                        {
                            var a = image[(centers[first].y + y) * width + centers[first].x + x];
                            var b = image[(centers[second].y + y) * width + centers[second].x + x];
                            if (Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 45) changed++;
                        }
                    return changed;
                }
            }
            finally
            {
                RenderTexture.active = previousTarget;
                Object.Destroy(floor);
                Object.Destroy(target);
                Object.Destroy(pixels);
            }
        }
#endif

        private (long score, int wear, uint random, double unbrokenRatio, Vector3 position, Vector3 motion) RunExitFixture(string mode)
        {
            using var rig = Open(new[] { "clotted", "normal", "hardened" }, visuals: mode != "disabled");
            if (mode == "missing") rig.Bridge.LoadTypeAppearance = _ => null;
            if (mode == "empty-lua")
                rig.Bridge.LoadTypeAppearance = id => new MarbleAppearanceResource(MarbleAppearanceResource.Load(id).Prefab, "");
            if (mode == "lua-error")
            {
                rig.Bridge.LoadTypeAppearance = id =>
                {
                    var asset = MarbleAppearanceResource.Load(id);
                    if (id != "clotted") return asset;
                    return new MarbleAppearanceResource(asset.Prefab, asset.LuaSource + @"
                        function OnShellBroken(id, x, y, z, initial, previous, remaining)
                            assert(CS == nil and id == 'clotted' and initial == 2 and previous == 1 and remaining == 0)
                            error('fixture visual error')
                        end");
                };
            }
            int value = rig.Place(Value, -3);
            int light = rig.Place(Light, 0);
            rig.Begin();
            int lightWear = rig.Wear(light);

            var ball = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(ball, out var start), Is.True);
            var body = rig.Body(start.BodyHandle);
            var shell = body.GetComponentInChildren<MarbleShellView>(true);
            if (mode == "visible" || mode == "empty-lua" || mode == "lua-error")
            {
                Assert.That(shell, Is.Not.Null);
                Assert.That(shell.transform.Find("ShellSurface").GetComponent<Renderer>().enabled, Is.True);
                Assert.That(body.GetComponentsInChildren<Collider>(true).Length, Is.EqualTo(1));
            }
            else Assert.That(shell, Is.Null);
            rig.Hit(ball, value);
            if (shell != null)
            {
                var block = new MaterialPropertyBlock();
                shell.transform.Find("ShellSurface").GetComponent<Renderer>().GetPropertyBlock(block);
                Assert.That(block.GetFloat("_CrackStage"), Is.EqualTo(mode == "empty-lua" ? 0 : 1));
            }

            if (mode == "lua-error") LogAssert.Expect(LogType.Warning, "clotted: OnShellBroken failed.");
            var brokenPhysics = rig.Hit(ball, light);
            if (shell != null)
            {
                Assert.That(shell.transform.Find("ShellSurface").GetComponent<Renderer>().enabled, Is.False);
                Assert.That(shell.transform.Find("Shell fragment 1").gameObject.activeInHierarchy, Is.EqualTo(mode == "visible"));
            }
            rig.Hit(ball, light); // An unarmored re-contact leaves the same effect and spends no wear.
            Assert.That(rig.Wear(light), Is.EqualTo(lightWear - 1));
            double naked = rig.Exit(ball).BaseValue;
            if (shell != null)
            {
                Assert.That(shell.gameObject.activeSelf, Is.False);
                Assert.That(shell.transform.Find("Shell fragment 1").gameObject.activeSelf, Is.False);
            }

            ball = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(ball, out var reused), Is.True);
            Assert.That(reused.BodyHandle, Is.EqualTo(start.BodyHandle));
            Assert.That(rig.State(ball).TypeId, Is.EqualTo("normal"));
            Assert.That(body.GetComponentInChildren<MarbleShellView>(), Is.Null);
            Assert.That(rig.Exit(ball).BaseValue, Is.EqualTo(naked));

            ball = rig.Fire();
            Assert.That(rig.Bridge.TryGetState(ball, out reused), Is.True);
            Assert.That(reused.BodyHandle, Is.EqualTo(start.BodyHandle));
            Assert.That(rig.State(ball).RemainingShell, Is.EqualTo(6));
            if (mode == "visible")
            {
                var thick = body.GetComponentInChildren<MarbleShellView>();
                Assert.That(thick.transform.Find("ShellSurface").GetComponent<Renderer>().sharedMaterial.GetFloat("_Heavy"),
                    Is.EqualTo(1));
                Assert.That(thick.transform.Find("Shell fragment 1").gameObject.activeSelf, Is.False);
            }
            Assert.That(rig.Exit(ball).BaseValue, Is.EqualTo(naked));
            var session = rig.Simulation.Session;
            Assert.That((session.ShellMarblesExited, session.UnbrokenShellMarblesExited), Is.EqualTo((2, 1)));
            Assert.That(session.UnbrokenShellExitRatio, Is.EqualTo(.5));
            TestContext.WriteLine($"{mode}: same ball body reused for clotted, normal and hardened. Shell exits 1/2, score {session.RoundScore}.");
            return (session.RoundScore, rig.Wear(light), rig.Simulation.Context.Round.RandomState, session.UnbrokenShellExitRatio,
                brokenPhysics.Position, brokenPhysics.LinearVelocity);
        }

        private Rig Open(string[] supply, bool visuals = false, float dt = 1f / 60, GameObject prefab = null)
        {
            var scene = SceneManager.CreateScene("Marble shells " + scenes.Count, new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            scenes.Add(scene);
            return new Rig(scene, supply, visuals, dt, prefab);
        }

        private sealed class Rig : IDisposable
        {
            private readonly Scene scene;
            private readonly float dt;
            private readonly GameBalance balance = GameBalanceLoader.Load();
            private readonly Dictionary<int, float> locations = new Dictionary<int, float>();
            public readonly MarbleSimulation Simulation;
            public readonly MarblePhysicsBridge Bridge;
            public readonly List<MarbleContact> Contacts = new List<MarbleContact>();
            public readonly List<int> Broken = new List<int>();
            public bool DuplicateDeviceReports;

            internal Rig(Scene scene, string[] supply, bool visuals, float dt, GameObject prefab)
            {
                this.scene = scene;
                this.dt = dt;
                foreach (var device in balance.Devices) device.StartingCount = 0;
                Simulation = new MarbleSimulation(balance);
                Bridge = new MarblePhysicsBridge(scene, prefab, null, contact =>
                    {
                        Contacts.Add(contact);
                        Simulation.EnqueueContact(contact);
                        if (DuplicateDeviceReports && contact.Kind == MarbleContactKind.Device)
                            Simulation.EnqueueContact(contact);
                    }, createVisuals: visuals);
                Simulation.StartSession(Bridge, 37491);
                var context = Simulation.Context;
                var campaign = context.Campaign;
                campaign.Production = new ProductionSettings(DeviceSupply.OwnedInventory, false, true, true, true, false);
                campaign.DisabledFeatures |= ProductionFeature.Rush;
                context.Campaign = campaign;
                var inputs = ConfigJson.Read(Resources.Load<TextAsset>("GameDays").text, "Shell fixture supply");
                var types = inputs.Array("marbleTypes").Select(value => ConfigFields.From(value, "Shell fixture marble type"))
                    .ToDictionary(value => value.String("typeId"), value => new MarbleShell(value.String("typeId"),
                        value.Int("initialShell", 0, optional: true), (float)value.Number("passiveBounceScale", 1, optional: true),
                        value.Int("extraDeviceDurabilityCost", 0, optional: true)));
                types.Add(MarbleShell.NormalTypeId, default);
                types.Add(LowBounceFixture, new MarbleShell(LowBounceFixture, 0, .12f));
                context.OriginalMarbleSupply = supply.Select(id => new OriginalMarble(types[id])).ToArray();
                Simulation.DeviceBroken += item => Broken.Add(item.InstanceId);
                var exit = Node("Score exit", new Vector3(0, .24f, -6));
                var zone = exit.AddComponent<MarbleZone>();
                zone.RushEnabled = zone.ScoreStackEnabled = false;
                exit.AddComponent<BoxCollider>().isTrigger = true;
            }

            public void Begin()
            {
                Assert.That(Simulation.BeginRound(), Is.True);
                Simulation.ApplyGlobalAttribute(1, GameAttribute.BALL_GRAVITY_MOD, AttributeOperation.Set, 0);
            }

            public int Place(uint definitionId, float x, int wear = -1, float z = 0)
            {
                var context = Simulation.Context;
                var definition = CampaignStateUtility.Device(context, definitionId);
                var entity = CampaignStateUtility.CreateDevice(context, definition, definition.InstallPrice);
                int id = context.Campaign.NextDeviceId;
                if (wear >= 0) DeviceDurabilitySystem.SetLimit(context, entity, wear);
                Assert.That(Simulation.PlaceDevice(id, x, z), Is.True);
                locations.Add(id, x);
                return id;
            }

            public DeviceBody Device(int id)
            {
                Assert.That(Bridge.TryGetDeviceBody(id, out var body), Is.True);
                return body;
            }

            public GameObject Node(string name, Vector3 position)
            {
                var go = new GameObject(name);
                SceneManager.MoveGameObjectToScene(go, scene);
                go.transform.position = position;
                return go;
            }

            public MarbleBody Body(int handle) => scene.GetRootGameObjects().Select(go => go.GetComponent<MarbleBody>())
                .Single(body => body != null && body.Body.GetInstanceID() == handle);

            public int Wear(int device) => Simulation.GetOwnedDevices().Single(item => item.InstanceId == device).RemainingDurability;

            public MarbleStateSnapshot State(MarbleKey ball)
            {
                Assert.That(Simulation.TryGetMarble(ball, out var state), Is.True);
                return state;
            }

            public MarbleKey Fire()
            {
                var round = Simulation.Context.Round;
                for (int i = 0; i < 90 && Simulation.Session.OriginalMarblesLaunched == round.OriginalMarblesLaunched; i++)
                {
                    Simulation.FireOnce();
                    Step();
                }
                Assert.That(Simulation.Session.OriginalMarblesLaunched, Is.EqualTo(round.OriginalMarblesLaunched + 1));
                return Simulation.Context.Marbles.Keys.OrderByDescending(key => key.Sequence).First();
            }

            public MarblePhysicsState Hit(MarbleKey ball, int id, bool parentSurvives = true) =>
                Hit(ball, new Vector3(locations[id], .24f, 0),
                    c => c.Kind == MarbleContactKind.Device && c.DeviceInstanceId == id, parentSurvives);

            public MarblePhysicsState Hit(MarbleKey ball, Vector3 location, Func<MarbleContact, bool> match, bool parentSurvives = true)
            {
                Assert.That(Bridge.TryMove(ball, location + Vector3.right * .8f, Vector3.left * 9), Is.True);
                for (int i = 0; i < 14; i++)
                {
                    Step(ball, out var physical);
                    if (!Contacts.Any(match)) continue;
                    if (parentSurvives)
                    {
                        Assert.That(Bridge.TryGetState(ball, out var committed), Is.True);
                        Assert.That(committed.BodyHandle, Is.EqualTo(physical.BodyHandle));
                        Assert.That(committed.Position, Is.EqualTo(physical.Position));
                        Assert.That(committed.LinearVelocity, Is.EqualTo(physical.LinearVelocity));
                    }
                    return physical;
                }
                Assert.Fail("PhysX did not reach the requested contact.");
                return default;
            }

            public void CoastPast(MarbleKey ball, float x)
            {
                Assert.That(Bridge.TryMove(ball, new Vector3(x + .8f, .24f, 0), Vector3.left * 9), Is.True);
                for (int i = 0; i < 12; i++)
                {
                    Step();
                    Assert.That(Contacts, Is.Empty);
                }
            }

            public MarbleScoreEvent Exit(MarbleKey ball)
            {
                Assert.That(Bridge.TryMove(ball, new Vector3(0, .24f, -6), Vector3.zero), Is.True);
                Step();
                Assert.That(Simulation.TryDequeueScore(out var score), Is.True);
                Assert.That(score.Key, Is.EqualTo(ball));
                return score;
            }

            public void Step() => Step(default, out _);

            internal void Step(MarbleKey ball, out MarblePhysicsState physical)
            {
                Contacts.Clear();
                Simulation.BeforePhysics(dt, Bridge, Parking, Quaternion.identity);
                Bridge.Simulate(dt);
                Bridge.TryGetState(ball, out physical);
                Simulation.AfterPhysics(Bridge);
            }

            public void Dispose()
            {
                Simulation.Dispose();
                Bridge.Dispose();
            }
        }
    }
}
