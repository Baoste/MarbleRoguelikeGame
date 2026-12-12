using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using DG.Tweening;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace MarblesECS.Tests
{
    public sealed partial class DaySceneTests
    {
        [UnityTest]
        public IEnumerator RushGaugeTracksSnapshotsAndReversesInPlace()
        {
            testScene = SceneManager.CreateScene("Reversible instrument");
            board = new GameObject("Mount");
            SceneManager.MoveGameObjectToScene(board, testScene);
            var gauge = BloodBatchGauge.Mount(board.transform);
            var view = gauge.GetComponent<BloodRushGaugeView>();
            var pivot = gauge.transform.Find("Instrument/FlipPivot");
            var bearing = gauge.transform.Find("Instrument/FixedFrame/Bearing_R");
            var fill = pivot.Find("RushFace/RushFill").GetComponent<MeshRenderer>();
            var blood = gauge.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Blood");
            var properties = new MaterialPropertyBlock();
            var rows = new[] { new MarbleSupplyEntry("normal", 100, 0, 1, 1) };
            var tuning = new RushTuning { DurationSeconds = 8 };
            var snapshot = new MarbleSnapshot { Phase = RoundPhase.Playing, Blood = 100, BloodCapacity = 100 };
            void Show(RushState state, double remaining = 0, bool paused = false, bool settled = false)
            {
                snapshot.Rush = new RushSnapshot(true, state, 0, tuning, remaining, 0);
                gauge.Refresh(snapshot, rows, 5, 2, paused: paused, settled: settled);
            }
            float Read(string key) { fill.GetPropertyBlock(properties); return properties.GetFloat(key); }
            float Angle() => Quaternion.Angle(Quaternion.identity, pivot.localRotation);
            var rate = Time.captureFramerate;
            try
            {
                Time.captureFramerate = 60;
                Show(RushState.Accumulating);
                Assert.That(Angle(), Is.Zero);
                var fixedPose = bearing.localToWorldMatrix;
                Show(RushState.Active, 8);
                for (int i = 0; i < 15; i++) yield return null;
                float angle = Angle();
                Assert.That(angle, Is.InRange(10f, 150f));
                Assert.That(bearing.localToWorldMatrix, Is.EqualTo(fixedPose));
                Show(RushState.Active, 6, paused: true);
                yield return null;
                yield return null;
                Assert.That(Angle(), Is.EqualTo(angle).Within(.001f));
                Assert.That(Read("_Fill01"), Is.EqualTo(.75f).Within(.001f));
                Show(RushState.Accumulating);
                Assert.That(Angle(), Is.EqualTo(angle).Within(.001f), "no snap on early cancellation");
                yield return null;
                Assert.That(Read("_Fill01"), Is.EqualTo(.75f), "cancellation is not depletion");
                float retreat = Angle();
                Assert.That(retreat, Is.LessThan(angle));
                Show(RushState.Active, 7);
                Assert.That(Angle(), Is.EqualTo(retreat).Within(.001f));
                // Allow the interrupted travel (up to .45 s) and the .24 s lock glint to finish.
                yield return new WaitForSeconds(.72f);
                Assert.That(Angle(), Is.EqualTo(180).Within(.01f));
                Assert.That(DOTween.IsTweening(view), Is.False);
                Show(RushState.Active, 7, settled: true);
                Assert.That(DOTween.IsTweening(view), Is.False, "duplicate reading");
                snapshot.Blood = 87;
                Show(RushState.Active, 5, settled: true);
                Show(RushState.Active, 4, settled: true);
                Show(RushState.Active, 2, settled: true);
                yield return null;
                Assert.That(Read("_DrainPulse"), Is.Positive);
                Assert.That(DOTween.TweensByTarget(view).Count, Is.EqualTo(2));
                Assert.That(blood.text, Does.Contain("87 / 100"));
                for (int i = 0; i < 16; i++) yield return null;
                Assert.That(Read("_Fill01"), Is.EqualTo(.25f).Within(.001f));
                Assert.That(Read("_DrainPulse"), Is.Zero);
                Assert.That(fill.sharedMaterial.GetFloat("_Fill01"), Is.EqualTo(1));
                Show(RushState.Cooldown);
                for (int i = 0; i < 7; i++) yield return null;
                Assert.That(Read("_Fill01"), Is.Zero);
                gauge.Hide();
                Assert.That(DOTween.IsTweening(view), Is.False);
                Show(RushState.Active, 1);
                Assert.That(Angle(), Is.EqualTo(180).Within(.01f));
                Assert.That(Read("_Fill01"), Is.EqualTo(.125f));
                Assert.That(Read("_LowReserve"), Is.EqualTo(1));
                Assert.That(DOTween.IsTweening(view), Is.False, "rebind directly to the active face");
                Show(RushState.Cooldown);
                for (int i = 0; i < 36; i++) yield return null;
                Assert.That(Angle(), Is.Zero.Within(.01f));
                Assert.That(Read("_Fill01"), Is.Zero);
                Assert.That(DOTween.IsTweening(view), Is.False);
            }
            finally { Time.captureFramerate = rate; }
        }

        [UnityTest]
        public IEnumerator BloodGaugeShowsBatchProgressAndVisualWarnings()
        {
            testScene = SceneManager.CreateScene("Batch instruments");
            board = new GameObject("Instrument mount");
            SceneManager.MoveGameObjectToScene(board, testScene);
            var gauge = BloodBatchGauge.Mount(board.transform);
            MarbleSupplyEntry Row(string id, int count, double value) => new MarbleSupplyEntry(id, count, 0, 1, value);
            var rows = new[] { Row("normal",20,.5), Row("clotted",15,.5), Row("normal",20,1), Row("clotted",25,1) };
            var state = new MarbleSnapshot { RoundId = 1, Phase = RoundPhase.Playing, Blood = 96, BloodCapacity = 110 };
            void Show(int count, int warningAt = 5, int imminentAt = 2)
            {
                state.OriginalMarblesLaunched = count;
                gauge.Refresh(state, rows, warningAt, imminentAt);
                Canvas.ForceUpdateCanvases();
            }

            Show(0);
            var root = gauge.transform;
            TMP_Text Label(string name) => root.GetComponentsInChildren<TMP_Text>().Single(t => t.name == name);
            var next = Label("Next");
            var current = Label("Current");
            var lamp = root.GetComponentsInChildren<MeshRenderer>().Single(r => r.name == "SignalLens");
            var block = new MaterialPropertyBlock();
            Color LensColor() { lamp.GetPropertyBlock(block); return block.GetColor("_BaseColor"); }
            var idleColor = LensColor();
            var segments = root.GetComponentsInChildren<BloodBatchSegment>();
            MeshRenderer Liquid(int i) => segments[i].transform.Find("Liquid").GetComponent<MeshRenderer>();
            float Length(MeshRenderer liquid)
            {
                liquid.GetPropertyBlock(block);
                return block.GetFloat("_Length");
            }
            var lengths = Enumerable.Range(0, segments.Length).Select(i => Length(Liquid(i))).ToArray();
            Vector2 ChamberState(int i)
            {
                float liveLength = Length(Liquid(i));
                return new Vector2(1 - liveLength / lengths[i], block.GetFloat("_WarningLevel"));
            }
            Assert.That(lengths.Select(length => length / lengths.Sum()), Is.EqualTo(new[] { .25f, .1875f, .25f, .3125f }).Within(.0001f));
            Assert.That(Liquid(0).sharedMaterial, Is.SameAs(Liquid(2).sharedMaterial));
            Assert.That(Liquid(0).sharedMaterial.shader.isSupported, Is.True);
            Assert.That(Liquid(0).sharedMaterial.GetVector("_Hatch"), Is.Not.EqualTo(Liquid(1).sharedMaterial.GetVector("_Hatch")));
            Assert.That(Liquid(0).sharedMaterial.GetFloat("_FlowSpeed"), Is.GreaterThan(Liquid(1).sharedMaterial.GetFloat("_FlowSpeed")));
            Assert.That(root.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(root.GetComponentsInChildren<Canvas>().Single().renderMode, Is.EqualTo(RenderMode.WorldSpace));
            var sight = root.GetComponentsInChildren<MeshRenderer>().Single(r => r.name == "Level Liquid");
            float initialLevel = Length(sight);
            state.Blood /= 2;
            Show(0);
            Assert.That(Length(sight), Is.EqualTo(initialLevel * .5f).Within(.0001f));
            Assert.That(gauge.Progress.text, Does.Contain("0/80"));
            state.Blood *= 2;
            Assert.That(next.text, Does.Contain("凝血珠").And.Contain("20"));
            Show(14);
            Assert.That(ChamberState(1).y, Is.Zero);
            Assert.That(LensColor(), Is.EqualTo(idleColor));
            Show(15);
            Assert.That(ChamberState(1).y, Is.EqualTo(1));
            Assert.That(LensColor(), Is.Not.EqualTo(idleColor));
            Assert.That(next.text, Does.Contain("05"));
            Show(18);
            Assert.That(ChamberState(1).y, Is.EqualTo(2));
            Assert.That(next.text, Does.Contain("02"));
            Show(19);
            Assert.That(Label("Blood").text, Does.Contain("96 / 110"));
            Assert.That(gauge.Progress.text, Does.Contain("19/80"));
            Assert.That(ChamberState(0).x, Is.EqualTo(.95f).Within(.0001f));
            Assert.That(ChamberState(1).y, Is.EqualTo(2));
            Assert.That(ChamberState(2).x, Is.Zero);
            Assert.That(ChamberState(3).y, Is.Zero);
            Show(20);
            Assert.That(ChamberState(0).x, Is.EqualTo(1));
            Assert.That(Liquid(0).enabled, Is.False);
            Assert.That(sight.sharedMaterial, Is.SameAs(Liquid(1).sharedMaterial));
            Assert.That(ChamberState(1).y, Is.Zero);
            Assert.That(current.text, Does.Contain("换料").And.Contain("凝血珠"));
            Assert.That(next.text, Does.Contain("普通珠").And.Contain("15"));
            var wheel = root.GetComponentsInChildren<MeshRenderer>().Single(r => r.name == "ValveWheel").transform;
            var atChange = wheel.localRotation;
            yield return new WaitForSecondsRealtime(.15f);
            Show(20);
            Assert.That(Quaternion.Angle(atChange, wheel.localRotation), Is.GreaterThan(2));
            Show(30);
            Assert.That(ChamberState(2).y, Is.EqualTo(1));
            gauge.Hide();
            Show(33);
            Assert.That(root.gameObject.activeSelf, Is.True);
            Assert.That(ChamberState(2).y, Is.EqualTo(2));
            Assert.That(current.text, Does.Not.Contain("换料"));
            Show(35);
            Assert.That(current.text, Does.Contain("换料").And.Contain("普通珠"));
            Show(55);
            Assert.That(current.text, Does.Contain("换料").And.Contain("凝血珠"));
            Show(79);
            Assert.That(ChamberState(3).y, Is.Zero);
            Assert.That(next.text, Does.StartWith("FINAL"));
            state.Phase = RoundPhase.Draining;
            Show(80);
            Assert.That(next.text, Does.Contain("原料耗尽"));
            Assert.That(LensColor(), Is.EqualTo(idleColor));

            var previous = segments[0];
            rows = new[] { Row("normal", 1, .5), Row("normal", 2, 1), Row("corrupted", 1, 1) };
            state.RoundId++;
            state.Phase = RoundPhase.Playing;
            Show(0);
            Assert.That(ChamberState(1).y, Is.Zero, "value-only boundary");
            Assert.That(root.GetComponentsInChildren<BloodBatchSegment>().Length, Is.EqualTo(3));
            Assert.That(root.GetComponentsInChildren<BloodBatchSegment>()[0], Is.SameAs(previous));
            state.NextMarbleBaseValue = 1;
            Show(1);
            Assert.That(ChamberState(2).y, Is.EqualTo(2), "short row enters the highest applicable level directly");
            Assert.That(current.text, Does.Contain("基值 1").And.Not.Contain("换料"));
            var corruptedAppearance = MarbleGaugeAppearance.For("corrupted");
            Assert.That(next.text, Does.Contain("污染珠"));
            Assert.That(root.GetComponentsInChildren<RawImage>().Any(icon => icon.enabled && icon.texture == corruptedAppearance.Icon), Is.True);
            Assert.That(Liquid(2).sharedMaterial, Is.SameAs(corruptedAppearance.LiquidMaterial));
            Assert.That(Liquid(2).sharedMaterial.GetFloat("_Inclusions"), Is.Positive);
            Show(3);
            Assert.That(current.text, Does.Contain("换料").And.Contain("污染珠"));
            Assert.That(sight.sharedMaterial, Is.SameAs(corruptedAppearance.LiquidMaterial));
            state.RoundId++;
            Show(0);
            Assert.That(ChamberState(2).y, Is.Zero);
            Show(1);
            Assert.That(ChamberState(2).y, Is.EqualTo(2));

            rows = new[] { Row("hardened", 7, 1), Row("normal", 2, 1) };
            state.RoundId++;
            Show(0, 8, 4);
            Assert.That(ChamberState(1).y, Is.EqualTo(1));
            Show(3, 8, 4);
            Assert.That(ChamberState(1).y, Is.EqualTo(2));

            rows = new[] { Row("normal", 1, .5), Row("clotted", 1, .5), Row("clotted", 3, 1) };
            state.RoundId++;
            Show(0);
            Show(1);
            Assert.That(current.text, Does.Contain("换料"));
            Show(2);
            Assert.That(current.text, Does.Not.Contain("换料"), "the prior row's relay flash must end at a value-only boundary");

            // A declared gameplay type with missing art still has a name and a usable gauge material.
            const string missing = "missing-gauge-test";
            LogAssert.Expect(LogType.Warning, new Regex("Blood gauge.*" + missing));
            rows = new[] { Row(missing, 1, 1) };
            Show(0);
            Assert.That(current.text, Does.Contain(missing));
            Assert.That(next.text, Does.StartWith("FINAL"));
            Assert.That(Liquid(0).sharedMaterial, Is.SameAs(Resources.Load<Material>("BloodGauge/Default")));
            Show(0);
            gauge.Refresh(state, System.Array.Empty<MarbleSupplyEntry>(), 5, 2);
            Assert.That(root.gameObject.activeSelf, Is.False);
            yield return null;
        }
    }
}
