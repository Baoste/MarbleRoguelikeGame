using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MarblesECS.Tests
{
    public sealed partial class DaySceneTests
    {
        [UnityTest]
        public IEnumerator DaySevenShowsFourBatchesAndRetainsTheLiveMachineAcrossBlockedBoundaries()
        {
            var campaign = GameDaysLoader.Load(GameBalanceLoader.Load());
            var store = new ChapterSaveStore(Path.Combine(NewChapterFixtureDirectory(), "chapter-campaign.json"));
            SeedMachineMorning(campaign, store, 6, PhaseFiveSeed, false);
            byte[] save = File.ReadAllBytes(store.FilePath);
            yield return LoadTestScene(controller => controller.ChapterSaveStoreOverride = store);
            var game = InTestScene<MarbleGameController>();
            var walker = InTestScene<RoomCameraMovement>();
            yield return Until(() => game.IsReady && walker.CanMove, "exam morning");
            localScene = game.PhysicsRoot.gameObject.scene;
            long version = game.Day.Version;
            Assert.That(game.TryOpenShop(version), Is.False);
            var prep = InTestScene<MorningPrepController>();
            var notePoint = prep.transform.Find("Platform Note Anchor/Platform Note Interaction").position;
            WalkTo(walker, -14, -13);
            WalkTo(walker, notePoint.x - 5, -13);
            WalkTo(walker, notePoint.x - 5, notePoint.z);
            Assert.That(prep.TryInteract(), Is.True);
            var note = prep.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == "Note Text");
            Assert.That(note.text, Does.Contain("正式员工考核").And.Contain("1000 分").And.Contain("5 种")
                .And.Contain("第 1 批（25 颗）  普通珠 20 / 凝血珠 5 / 滑流珠 0 / 硬化珠 0")
                .And.Contain("第 2 批（25 颗）  普通珠 8 / 凝血珠 15 / 滑流珠 2 / 硬化珠 0")
                .And.Contain("第 3 批（25 颗）  普通珠 5 / 凝血珠 3 / 滑流珠 15 / 硬化珠 2")
                .And.Contain("第 4 批（25 颗）  普通珠 2 / 凝血珠 2 / 滑流珠 3 / 硬化珠 18")
                .And.Contain("末批含 18 颗硬化珠"));
            Canvas.ForceUpdateCanvases();
            note.ForceMeshUpdate();
            Assert.That(note.isTextOverflowing, Is.False);
            CapturePhaseFiveView("Day7-briefing");
            Assert.That(prep.TryInteract(), Is.True);

            Assert.That(game.TryOpenShop(version), Is.True);
            var shop = InTestScene<ShopUI>();
            yield return Until(() => shop.ShopCanvasGroup.interactable, "exam terminal");
            var daily = shop.ShopCanvasGroup.transform.Find("Daily Loadout");
            var action = daily.Find("装置详情/装置操作").GetComponent<Button>();
            foreach (uint id in new[] { 9033u, 9034u, 9040u, 9035u, 9038u })
            {
                PermissionCard(daily, id).onClick.Invoke();
                Assert.That(action.IsInteractable(), Is.True);
                action.onClick.Invoke();
            }
            PermissionCard(daily, 9036).onClick.Invoke();
            Assert.That(action.IsInteractable(), Is.False);
            Assert.That(action.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("背包已满"));
            Assert.That(game.TryToggleLoadoutPeg(version, 9036), Is.False);
            Assert.That(game.TryToggleLoadoutPeg(version, 9018), Is.False);
            Assert.That(game.DailyLoadout.SelectedCount, Is.EqualTo(5));
            CapturePhaseFiveView("Day7-five-types");
            Assert.That(game.TryConfirmLoadout(version), Is.True);
            Assert.That(game.TryCloseShop(version), Is.True);
            Assert.That(game.TryCompleteWakeUp(version, out var error), Is.True, error);

            var rig = InTestScene<DiegeticMachineUI>();
            var camera = InTestScene<Cinemachine.CinemachineBrain>();
            yield return Until(() => rig.IsBoardOpen && !camera.IsBlending &&
                camera.ActiveVirtualCamera?.VirtualCameraGameObject != walker.gameObject, "exam installation board and machine camera");
            long startingScrap = game.Session.BiomassScrapBalance;
            Assert.That(game.TryInstallDevice(9033, .6f, -1.73f, 0, out _), Is.True);
            Assert.That(game.TryInstallDevice(9034, .40f, .68f, 0, out var value), Is.True);
            Assert.That(game.TryInstallDevice(9034, -1.55f, 1f, 0, out var secondValue), Is.True);
            Assert.That(value, Is.Not.EqualTo(secondValue));
            Assert.That(game.TryGetOwnedDevice(value, out var initialValue), Is.True);
            bool firstValueExhausted = false;
            game.DeviceBroken += broken => firstValueExhausted |= broken.InstanceId == value;
            long installedBalance = startingScrap - game.GetOwnedDevices().Sum(device => device.PurchasePrice);
            Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(installedBalance));

            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var simulation = (MarbleSimulation)typeof(MarbleGameController).GetField("simulation", privateInstance).GetValue(game);
            var bridge = (MarblePhysicsBridge)typeof(MarbleGameController).GetField("bridge", privateInstance).GetValue(game);
            var context = simulation.Context;
            SessionSnapshot? settledSession = null;
            simulation.DayBoardResetting += CaptureSettlement;
            var expected = context.OriginalMarbleSupply.Select(marble => marble.Shell.TypeId).ToArray();
            var layout = game.PhysicsRoot.GetComponentsInChildren<MarblePin>()
                .Select(pin => pin.transform.localPosition).ToArray();
            game.AutoMoveLauncher = false;
            Assert.That(game.BeginRound(), Is.True);
            int startingRound = game.Snapshot.RoundId;
            simulation.SetFlow(1);
            Aim(-1.6f);
            for (int shot = 1; shot <= expected.Length; shot++)
            {
                if (shot == 7) Aim(.40f);
                if (shot == 25 || shot == 50 || shot == 75)
                {
                    var previous = context.MarbleKeys.Single();
                    while (context.Round.Time + 1e-7 < context.Launcher.LastFireAt + context.Tuning.MaxFireIntervalSeconds) Step();
                    Assert.That(bridge.TryGetState(previous, out _), Is.True);
                    var before = game.Session;
                    Assert.That(before.MarbleBatch.BatchNumber, Is.EqualTo(shot / 25));
                    Assert.That(before.MarbleBatch.LaunchedInBatch, Is.EqualTo(24));
                    if (!game.TryGetOwnedDevice(secondValue, out _))
                        Assert.That(game.TryInstallDevice(9034, -1.55f, 1f, 0, out secondValue), Is.True);
                    int effect = context.BoardScores.Add(context, secondValue, 1.01, 1);
                    Assert.That(effect, Is.Positive);
                    double expires = context.BoardScores.EndTime(context, effect);

                    var blocker = new GameObject("Blocked exam launch", typeof(SphereCollider));
                    SceneManager.MoveGameObjectToScene(blocker, localScene);
                    blocker.transform.position = game.LaunchPoint.TransformPoint(game.LaunchOffset);
                    ulong spawnAttempts = context.NextSpawnSequence;
                    float blood = game.Snapshot.Blood;
                    simulation.FireOnce();
                    Step();
                    blocker.SetActive(false);
                    Object.Destroy(blocker);
                    Assert.That(context.NextSpawnSequence, Is.EqualTo(spawnAttempts + 1), "the shot reached the PhysX overlap check");
                    Assert.That(game.Snapshot.Blood, Is.EqualTo(blood));
                    Assert.That(game.Session.OriginalMarblesLaunched, Is.EqualTo(shot - 1));
                    Assert.That(game.Session.MarbleBatch.BatchNumber, Is.EqualTo(before.MarbleBatch.BatchNumber));
                    Assert.That(game.Session.MarbleBatch.LaunchedInBatch, Is.EqualTo(24));

                    var beforeCommit = game.Session;
                    var wear = game.GetOwnedDevices().Select(device => (device.InstanceId, device.RemainingDurability)).ToArray();
                    Fire(shot);
                    Assert.That(game.Snapshot.Blood, Is.EqualTo(blood - 1));
                    Assert.That(game.Session.Phase, Is.EqualTo(RoundPhase.Playing));
                    Assert.That(game.Session.MarbleBatch.BatchNumber, Is.EqualTo(shot / 25 + 1));
                    Assert.That(game.Session.MarbleBatch.LaunchedInBatch, Is.Zero);
                    Assert.That(game.Snapshot.RoundId, Is.EqualTo(startingRound));
                    Assert.That(game.Session.LayoutRevision, Is.EqualTo(beforeCommit.LayoutRevision));
                    Assert.That(game.Session.RoundScore, Is.EqualTo(beforeCommit.RoundScore));
                    Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(beforeCommit.BiomassScrapBalance));
                    Assert.That(game.GetOwnedDevices().Select(device => (device.InstanceId, device.RemainingDurability)), Is.EqualTo(wear));
                    Assert.That(game.Snapshot.ActiveMarbles, Is.EqualTo(2));
                    Assert.That(bridge.TryGetState(previous, out _), Is.True);
                    Assert.That(context.BoardScores.EndTime(context, effect), Is.EqualTo(expires));
                    if (shot == 25)
                    {
                        Assert.That(before.RoundScore, Is.Positive);
                        Assert.That(before.BiomassScrapBalance, Is.GreaterThan(installedBalance));
                        Assert.That(firstValueExhausted || (game.TryGetOwnedDevice(value, out var worn) &&
                            worn.RemainingDurability < initialValue.RemainingDurability), Is.True);
                    }
                }
                else Fire(shot);

                if (shot == 15 || shot == 18 || shot == 20 || shot == expected.Length)
                {
                    game.SetPaused(true);
                    yield return null;
                    var panel = rig.BloodPipeline;
                    var next = panel.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Next");
                    Assert.That(panel.GetComponentsInChildren<BloodBatchSegment>(), Has.Length.EqualTo(game.CurrentDayDefinition.MarbleSupply.Count));
                    var grate = bridge.GeneratedBoardLayout.GetComponentsInChildren<MeshRenderer>().Single(r => r.name == "CollectorLouvers");
                    Assert.That(grate.GetComponentInParent<MarbleZone>().GetComponent<BoxCollider>().isTrigger, Is.True);
                    Assert.That(grate.GetComponent<Collider>(), Is.Null);
                    if (shot < 20) Assert.That(next.text, Does.Contain("凝血珠").And.Contain(shot == 15 ? "05" : "02"));
                    else if (shot == 20) Assert.That(next.text, Does.Contain("普通珠").And.Contain("05"));
                    else Assert.That(next.text, Does.Contain("原料耗尽"));
                    foreach (var label in panel.GetComponentsInChildren<TMP_Text>())
                    {
                        label.ForceMeshUpdate();
                        Assert.That(label.isTextOverflowing, Is.False, label.text);
                    }
                    CapturePhaseFiveView($"BloodGauge-{shot:D3}");
                    game.SetPaused(false);
                }
                if (shot == 24 || shot == 49 || shot == 74) continue;
                for (int step = 0; step < 2400 && game.Snapshot.ActiveMarbles != 0; step++) Step();
                Assert.That(game.Snapshot.ActiveMarbles, Is.Zero);
            }

            simulation.DayBoardResetting -= CaptureSettlement;
            Assert.That(settledSession.HasValue, Is.True);
            var settled = settledSession.Value;
            Assert.That(settled.OriginalMarblesLaunched, Is.EqualTo(100));
            TestContext.WriteLine($"Day 7 boundary replay scored {settled.RoundScore}/{settled.TargetScore}.");
            if (settled.RoundScore >= settled.TargetScore)
            {
                AssertChapterDaySettled(game, settled.TargetScore);
                Assert.That(game.Day.IsFormalEmployee && game.Day.ChapterTwoUnlocked, Is.True);
                yield break;
            }

            Assert.That(game.Day.Attempt, Is.EqualTo(2));
            Assert.That(game.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
            Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(startingScrap));
            Assert.That(game.Session.OriginalMarblesLaunched, Is.Zero);
            Assert.That(game.Session.MarbleBatch.BatchNumber, Is.EqualTo(1));
            Assert.That(game.Session.RoundScore, Is.Zero);
            Assert.That(game.Snapshot.Blood, Is.EqualTo(100));
            Assert.That(game.GetOwnedDevices(), Is.Empty);
            Assert.That(game.PhysicsRoot.GetComponentsInChildren<MarblePin>().Select(pin => pin.transform.localPosition), Is.EqualTo(layout));
            Assert.That(context.OriginalMarbleSupply.Select(marble => marble.Shell.TypeId), Is.EqualTo(expected));
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(save));
            version = game.Day.Version;
            Assert.That(game.TryCompleteMorningPrep(game.CurrentDayDefinition.MorningPrep.Single().ObjectiveId, version), Is.True);
            Assert.That(game.TryCompleteWakeUp(version, out error), Is.True, error);
            Assert.That(game.TryInstallDevice(9034, .40f, .68f, 0, out var rebuilt), Is.True);
            Assert.That(game.TryGetOwnedDevice(rebuilt, out var fresh), Is.True);
            Assert.That(fresh.RemainingDurability, Is.EqualTo(initialValue.RemainingDurability));
            Assert.That(game.BeginRound(), Is.True);
            Fire(1);

            void CaptureSettlement() => settledSession = game.Session;

            void Step() => StepMachine(game, simulation, bridge);

            void Aim(float z)
            {
                simulation.RequestLauncherPosition(z);
                for (int i = 0; i < 120 && Mathf.Abs(simulation.LauncherLocalPosition.z - z) > .0001f; i++) Step();
                Assert.That(simulation.LauncherLocalPosition.z, Is.EqualTo(z).Within(.0001f));
            }

            void Fire(int number)
            {
                for (int i = 0; i < 120 && game.Session.OriginalMarblesLaunched < number; i++)
                {
                    simulation.FireOnce();
                    Step();
                }
                Assert.That(game.Session.OriginalMarblesLaunched, Is.EqualTo(number));
                var key = new MarbleKey(game.Snapshot.RoundId, context.NextSpawnSequence);
                Assert.That(simulation.TryGetMarble(key, out var marble), Is.True);
                Assert.That(marble.TypeId, Is.EqualTo(expected[number - 1]));
            }
        }
    }
}
