using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace MarblesECS.Tests
{
    public sealed class DeviceImpactFeedbackTests
    {
        private Scene scene;

        [UnityTearDown]
        public IEnumerator UnloadScene()
        {
            if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
            scene = default;
        }

        [Test]
        public void DefaultPulseFollowsTheAuthoredCurveAndRestoresNonUnitScale()
        {
            var root = new GameObject("Impact visual");
            try
            {
                var baseline = new Vector3(.8f, 1.4f, .5f);
                root.transform.localScale = baseline;
                var feedback = root.AddComponent<ImpactScaleFeedback>();
                var profile = ImpactScaleProfile.Default;
                Assert.That(profile, Is.Not.Null);
                Assert.That(profile.Duration, Is.EqualTo(.35f));

                feedback.PlayImpact();
                var tween = ActiveTween(feedback);
                var samples = new[] { (0f, 1f), (.12f, 1.15f), (.32f, 1f), (.44f, .97f), (.62f, 1f), (.76f, 1.006f) };
                foreach (var (time, scale) in samples)
                {
                    tween.Goto(profile.Duration * time, andPlay: true);
                    Assert.That(Vector3.Distance(root.transform.localScale, baseline * scale), Is.LessThan(.00001f));
                }
                tween.ManualUpdate(profile.Duration, profile.Duration);
                Assert.That(root.transform.localScale, Is.EqualTo(baseline));
                Assert.That(ActiveTween(feedback), Is.Null);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void RetriggersPreserveCurrentScaleAndRecoilUnderSustainedHits()
        {
            var root = new GameObject("Impact visual");
            try
            {
                var feedback = root.AddComponent<ImpactScaleFeedback>();
                float duration = ImpactScaleProfile.Default.Duration;
                feedback.PlayImpact();
                var first = ActiveTween(feedback);
                first.Goto(.12f * duration, andPlay: true);
                var beforeHit = root.transform.localScale;

                feedback.PlayImpact();
                var repeated = ActiveTween(feedback);
                Assert.That(first.IsActive(), Is.False);
                Assert.That(root.transform.localScale, Is.EqualTo(beforeHit));
                repeated.Goto(.001f * duration, andPlay: true);
                Assert.That(root.transform.localScale.x, Is.EqualTo(beforeHit.x).Within(.002f));
                repeated.Goto(.12f * duration, andPlay: true);
                Assert.That(root.transform.localScale.x, Is.EqualTo(1.25f).Within(.00001f));

                float minimum = float.PositiveInfinity;
                for (int i = 0; i < 120; i++)
                {
                    var before = root.transform.localScale;
                    feedback.PlayImpact();
                    Assert.That(root.transform.localScale, Is.EqualTo(before));
                    ActiveTween(feedback).ManualUpdate(.01f, .01f);
                    Assert.That(root.transform.localScale.x, Is.LessThanOrEqualTo(1.25f));
                    minimum = Mathf.Min(minimum, root.transform.localScale.x);
                }
                Assert.That(minimum, Is.LessThan(.99f));
                ActiveTween(feedback)?.ManualUpdate(duration, duration);
                Assert.That(root.transform.localScale, Is.EqualTo(Vector3.one));
                Assert.That(ActiveTween(feedback), Is.Null);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void DeactivationRestoresScaleAndReactivationCapturesPooledScale()
        {
            var root = new GameObject("Pooled impact visual");
            try
            {
                var feedback = root.AddComponent<ImpactScaleFeedback>();
                feedback.PlayImpact();
                ActiveTween(feedback).Goto(.042f, andPlay: true);
                root.SetActive(false);
                Assert.That(root.transform.localScale, Is.EqualTo(Vector3.one));
                Assert.That(ActiveTween(feedback), Is.Null);

                var baseline = new Vector3(.9f, 1.6f, .6f);
                root.transform.localScale = baseline;
                root.SetActive(true);
                feedback.PlayImpact();
                ActiveTween(feedback).Goto(.042f, andPlay: true);
                Assert.That(root.transform.localScale.y, Is.GreaterThan(baseline.y));
                feedback.enabled = false;
                Assert.That(root.transform.localScale, Is.EqualTo(baseline));
                Assert.That(ActiveTween(feedback), Is.Null);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator NormalPlayModeUpdateAdvancesAndCompletesTheTween()
        {
            var root = new GameObject("Impact visual");
            int previousCaptureRate = Time.captureFramerate;
            try
            {
                Time.captureFramerate = 100;
                var feedback = root.AddComponent<ImpactScaleFeedback>();
                feedback.PlayImpact();
                float peak = 1f;
                for (int frame = 0; frame < 45; frame++)
                {
                    yield return null;
                    peak = Mathf.Max(peak, root.transform.localScale.x);
                }
                Assert.That(peak, Is.GreaterThan(1.14f));
                Assert.That(root.transform.localScale, Is.EqualTo(Vector3.one));
                Assert.That(ActiveTween(feedback), Is.Null);
            }
            finally
            {
                Time.captureFramerate = previousCaptureRate;
                Object.DestroyImmediate(root);
            }
        }

#if UNITY_EDITOR
        [Test]
        public void PrefabProfileLimitsScaleAndAllowsLateRecoveryUnderRepeatedHits()
        {
            var template = new GameObject("Impact prefab");
            var parent = new GameObject("Impact view parent");
            var profile = ScriptableObject.CreateInstance<ImpactScaleProfile>();
            try
            {
                using var settings = new UnityEditor.SerializedObject(profile);
                settings.FindProperty("maximumScale").floatValue = 1.18f;
                settings.FindProperty("curve").animationCurveValue = new AnimationCurve(
                    new Keyframe(0f, 1f), new Keyframe(.12f, 1.15f), new Keyframe(.85f, 1.15f), new Keyframe(1f, 1f));
                settings.ApplyModifiedPropertiesWithoutUndo();
                var authoring = template.AddComponent<ImpactScaleFeedback>();
                using var prefabSettings = new UnityEditor.SerializedObject(authoring);
                prefabSettings.FindProperty("profile").objectReferenceValue = profile;
                prefabSettings.ApplyModifiedPropertiesWithoutUndo();

                using var view = DeviceView.CreateModel(template.transform, parent.transform, "Device Model");
                view.InitializeImpactFeedback(template);
                view.Root.SetActive(true);
                var feedback = view.ImpactFeedback;
                feedback.PlayImpact();
                ActiveTween(feedback).Goto(.12f * profile.Duration, andPlay: true);
                feedback.PlayImpact();
                var repeat = ActiveTween(feedback);
                repeat.Goto(.75f * profile.Duration, andPlay: true);
                Assert.That(view.Root.transform.localScale.x, Is.EqualTo(1.18f).Within(.00001f));
                feedback.PlayImpact();
                Assert.That(ActiveTween(feedback), Is.SameAs(repeat));
                repeat.ManualUpdate(profile.Duration, profile.Duration);
                Assert.That(view.Root.transform.localScale, Is.EqualTo(Vector3.one));

                settings.FindProperty("feedbackEnabled").boolValue = false;
                settings.ApplyModifiedPropertiesWithoutUndo();
                feedback.PlayImpact();
                Assert.That(ActiveTween(feedback), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(template);
                Object.DestroyImmediate(parent);
                Object.DestroyImmediate(profile);
            }
        }
#endif

        [TestCase(9033u, true)]
        [TestCase(9001u, false)]
        public void PhysXDeviceEntriesAnimateThePlacedModelOnly(uint definitionId, bool solid)
        {
            var balance = GameBalanceLoader.Load();
            foreach (var device in balance.Devices) device.StartingCount = 0;
            using var simulation = new MarbleSimulation(balance);
            scene = SceneManager.CreateScene("Device impact tests", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var reported = new List<MarbleContact>();
            using var bridge = new MarblePhysicsBridge(scene, null, null, contact =>
            {
                reported.Add(contact);
                simulation.EnqueueContact(contact);
            }, createVisuals: false);
            simulation.StartSession(bridge, 42);
            var context = simulation.Context;
            var definition = CampaignStateUtility.Device(context, definitionId);
            CampaignStateUtility.CreateSingleDevice(context, definition, default);
            int id = context.Campaign.NextDeviceId;
            Assert.That(simulation.PlaceDevice(id, 0f, 0f), Is.True);
            Assert.That(bridge.TryGetDeviceBody(id, out var body), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.ApplyGlobalAttribute(1, GameAttribute.BALL_GRAVITY_MOD, AttributeOperation.Set, 0);
            using var presentation = new DevicePresentation(bridge, context);
            Step(simulation, bridge);

            var collider = body.GetComponentsInChildren<Collider>().First(item => item.enabled);
            var colliderBounds = collider.bounds;
            var spawn = AttributeRuntime.Prepare(context, 0);
            var origin = colliderBounds.center - Vector3.right * (colliderBounds.extents.x + spawn.Quote.Radius + .15f);
            Assert.That(ContentSpawnSystem.Create(context, spawn, origin, Quaternion.identity, Vector3.right * 4f, out _), Is.True);
            for (int i = 0; i < 20 && reported.Count == 0; i++)
                Step(simulation, bridge);
            var contact = reported.Single(item => item.Kind == MarbleContactKind.Device);
            Assert.That(contact.HasImpact, Is.EqualTo(solid));
            Assert.That(bridge.TryGetState(contact.Key, out var before), Is.True);
            var deviceScale = body.transform.localScale;
            var placementCenter = body.PlacementCenter;
            var placementRadius = body.Radius;

            presentation.Sync();
            var view = presentation.GetView(id);
            var feedback = view.ImpactFeedback;
            var visual = view.Root.transform;
            var baseline = visual.localScale;
            Assert.That(visual.GetComponentInChildren<Collider>(true), Is.Null);
            ActiveTween(feedback).Goto(.042f, andPlay: true);
            Assert.That(visual.localScale.x, Is.GreaterThan(baseline.x));
            Physics.SyncTransforms();
            Assert.That(body.transform.localScale, Is.EqualTo(deviceScale));
            Assert.That(collider.bounds, Is.EqualTo(colliderBounds));
            Assert.That(body.PlacementCenter, Is.EqualTo(placementCenter));
            Assert.That(body.Radius, Is.EqualTo(placementRadius));
            Assert.That(bridge.TryGetState(contact.Key, out var after), Is.True);
            Assert.That(after.Position, Is.EqualTo(before.Position));
            Assert.That(after.LinearVelocity, Is.EqualTo(before.LinearVelocity));

            bridge.RemoveDevice(id);
            presentation.Sync();
            Assert.That(ActiveTween(feedback), Is.Null);
            Assert.That(visual.localScale, Is.EqualTo(baseline));
            Assert.That(presentation.GetView(id), Is.Null);
        }

        private static void Step(MarbleSimulation simulation, MarblePhysicsBridge bridge)
        {
            const float duration = .02f;
            simulation.BeforePhysics(duration, bridge, Vector3.zero, Quaternion.identity);
            bridge.Simulate(duration);
            simulation.AfterPhysics(bridge);
        }

        private static Tween ActiveTween(ImpactScaleFeedback feedback) => DOTween.TweensByTarget(feedback)?.SingleOrDefault();
    }
}
