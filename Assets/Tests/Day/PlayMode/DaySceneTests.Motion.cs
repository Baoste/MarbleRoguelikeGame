using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
        [UnityTest]
        public IEnumerator DayFourRunsTheConfiguredMachineThroughItsFullSupply()
        {
            const uint seed = 37491;
            const uint bumper = 9037, value = 9034, multiplier = 9040;
            const float bumperX = 1.90f, bumperZ = .95f;
            var valuePositions = new[] { new Vector2(.6f, .53f), new Vector2(-1.55f, 1f), new Vector2(-.63f, -2.74f) };
            const float multiplierX = -.75f, multiplierZ = -1.31f;

            var store = new ChapterSaveStore(Path.Combine(NewChapterFixtureDirectory(), "chapter-campaign.json"));
            var campaign = GameDaysLoader.Load(GameBalanceLoader.Load());
            var save = new ChapterSaveData { sequenceId = campaign.SequenceId, dayId = "day0", runSeed = seed, randomState = seed };
            for (int day = 0; day < 3; day++)
            {
                var cleared = campaign.Days[day];
                var next = save.WithClear(cleared, campaign.Days[day + 1], seed, campaign.DeviceUnlocks.Entries
                    .Where(unlock => unlock.Method == DeviceUnlockMethod.DayClear && unlock.DayId == cleared.DayId)
                    .Select(unlock => unlock.DeviceId));
                Assert.That(store.TryCommit(save, next, out var saveError), Is.True, saveError);
                save = next;
            }

            yield return LoadTestScene(controller =>
            {
                controller.RefreshRandomSeedOnNewRun = false;
                controller.ChapterSaveStoreOverride = store;
                controller.ConfigureDayCampaign(WithChapterRegressionBudgets);
            });
            var game = InTestScene<MarbleGameController>();
            yield return Until(() => game.IsReady, "Day 4 configured machine");
            localScene = game.PhysicsRoot.gameObject.scene;
            Assert.That(game.Day.DayId, Is.EqualTo("day3"));
            Assert.That(game.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == bumper).Status,
                Is.EqualTo(DevicePermissionStatus.Unlocked));
            Assert.That(game.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == 9038).Status,
                Is.EqualTo(DevicePermissionStatus.DayClear));
            long version = game.Day.Version;
            Assert.That(game.TryOpenShop(version), Is.True);
            foreach (uint id in new[] { bumper, value, multiplier })
                Assert.That(game.TryToggleLoadoutPeg(version, id), Is.True);
            Assert.That(game.TryConfirmLoadout(version), Is.True);
            Assert.That(game.TryCloseShop(version), Is.True);
            foreach (var note in game.CurrentDayDefinition.MorningPrep)
                Assert.That(game.TryCompleteMorningPrep(note.ObjectiveId, version), Is.True);
            Assert.That(game.TryCompleteWakeUp(version, out var error), Is.True, error);

            long startingScrap = game.Session.BiomassScrapBalance;
            Assert.That(game.TryInstallDevice(bumper, bumperX, bumperZ, 0, out int powerPeg), Is.True);
            Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(startingScrap - 12));
            var valuePegs = new int[valuePositions.Length];
            for (int peg = 0; peg < valuePositions.Length; peg++)
                Assert.That(game.TryInstallDevice(value, valuePositions[peg].x, valuePositions[peg].y, 0, out valuePegs[peg]), Is.True,
                    $"value position {valuePositions[peg]}");
            Assert.That(game.TryInstallDevice(multiplier, multiplierX, multiplierZ, 0, out int multiPeg), Is.True);
            var purchases = new Dictionary<uint, int> { { bumper, 1 }, { value, valuePegs.Length }, { multiplier, 1 } };
            TestContext.WriteLine($"Day 4 seed {seed}. Scrap {startingScrap} at start, {startingScrap - 12} after bumper, " +
                $"{game.Session.BiomassScrapBalance} after downstream installation.");
            TestContext.WriteLine($"Machine X/Z: 9037 ({bumperX}, {bumperZ}); 9034 {string.Join(", ", valuePositions)}; " +
                $"9040 ({multiplierX}, {multiplierZ}). Launch Z .40 for normal, .66 for clotted and corrupted.");
            Assert.That(game.BeginRound(), Is.True);

            // Use the scene's own launcher, unchanged board, colliders and ECS/PhysX steps. The test advances the
            // same fixed steps synchronously so per-shot measurements are independent of render frame timing.
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var simulation = (MarbleSimulation)typeof(MarbleGameController).GetField("simulation", privateInstance).GetValue(game);
            var bridge = (MarblePhysicsBridge)typeof(MarbleGameController).GetField("bridge", privateInstance).GetValue(game);
            simulation.SetFlow(1);
            simulation.SetLauncherMovementInput(0, false);
            var supply = simulation.Context.OriginalMarbleSupply;
            var rows = new List<(string type, float lane, float seconds, long score, int bumper, int value, int multiplier)>();
            var traces = new List<string> { "shot,type,step,x,y,z" };
            long productionScrap = 0, runningScore = 0;
            int targetReachedAt = 0;
            for (int shot = 0; shot < supply.Length; shot++)
            {
                string type = supply[shot].Shell.TypeId;
                float lane = type == "normal" ? .4f : .66f;
                var owned = game.GetOwnedDevices();
                for (int peg = 0; peg < valuePositions.Length; peg++)
                    Reinstall(value, valuePositions[peg].x, valuePositions[peg].y, ref valuePegs[peg]);
                Reinstall(multiplier, multiplierX, multiplierZ, ref multiPeg);
                productionScrap = game.Session.BiomassScrapBalance;
                var installed = game.GetOwnedDevices();
                int beforePower = Wear(installed, powerPeg);
                int beforeValue = valuePegs.Sum(peg => Wear(installed, peg));
                int beforeMultiplier = Wear(installed, multiPeg);
                simulation.RequestLauncherPosition(lane);
                for (int wait = 0; wait < 30 && game.Session.OriginalMarblesLaunched == shot; wait++)
                {
                    simulation.FireOnce();
                    Step();
                }
                Assert.That(game.Session.OriginalMarblesLaunched, Is.EqualTo(shot + 1));

                int steps = 0;
                var key = simulation.Context.Marbles.Keys.Single();
                var after = installed;
                while (game.Snapshot.ActiveMarbles > 0 && steps < 2400)
                {
                    if (shot < 14 && bridge.TryGetState(key, out var state))
                    {
                        var point = game.DeviceOrigin.InverseTransformPoint(state.Position);
                        traces.Add(FormattableString.Invariant($"{shot + 1},{type},{steps},{point.x:F4},{point.y:F4},{point.z:F4}"));
                    }
                    Step();
                    if (game.Day.Phase == DayPhase.Production) after = game.GetOwnedDevices();
                    steps++;
                }
                Assert.That(game.Snapshot.ActiveMarbles, Is.Zero, $"original {shot + 1} cleared the board");
                long points = 0;
                while (simulation.TryDequeueScore(out var score)) points += score.Score;
                runningScore += points;
                if (targetReachedAt == 0 && runningScore >= game.CurrentDayDefinition.TargetScore)
                {
                    targetReachedAt = shot + 1;
                    if (targetReachedAt < supply.Length)
                    {
                        Assert.That(game.Session.Phase, Is.EqualTo(RoundPhase.Playing));
                        Assert.That(game.Session.CanCashOut, Is.False);
                    }
                }
                rows.Add((type, lane, steps * game.FixedStep, points,
                    beforePower - Wear(after, powerPeg), beforeValue - valuePegs.Sum(peg => Wear(after, peg)),
                    beforeMultiplier - Wear(after, multiPeg)));

                void Reinstall(uint definition, float x, float z, ref int instance)
                {
                    if (Wear(owned, instance) != 0) return;
                    Assert.That(game.TryInstallDevice(definition, x, z, 0, out instance), Is.True,
                        $"Refill {definition} before original {shot + 1}; scrap {game.Session.BiomassScrapBalance}");
                    purchases[definition]++;
                }
            }

            foreach (var group in rows.GroupBy(row => row.type))
                TestContext.WriteLine($"{group.Key}: n={group.Count()}, score={group.Sum(row => row.score)}, " +
                    $"mean time={group.Average(row => row.seconds):F3}s, value uses={group.Sum(row => row.value)}, " +
                    $"multiplier uses={group.Sum(row => row.multiplier)}, bumper uses={group.Sum(row => row.bumper)}.");
            TestContext.WriteLine($"Day 4 score {runningScore}, target reached at original {targetReachedAt}, originals {rows.Count}. " +
                $"Pre-settlement scrap {productionScrap}; installed 9037 ×{purchases[bumper]}, 9034 ×{purchases[value]}, 9040 ×{purchases[multiplier]}; " +
                $"shell exits {game.Session.UnbrokenShellMarblesExited}/{game.Session.ShellMarblesExited} with shell.");
            string directory = Environment.GetEnvironmentVariable("MARBLES_PHASE4_REPORTS");
            if (!string.IsNullOrEmpty(directory))
            {
                File.WriteAllLines(Path.Combine(directory, "Day4-shots.csv"),
                    new[] { "shot,type,launcherZ,seconds,score,bumperUses,valueUses,multiplierUses" }.Concat(
                        rows.Select((row, i) => FormattableString.Invariant(
                            $"{i + 1},{row.type},{row.lane},{row.seconds:F4},{row.score},{row.bumper},{row.value},{row.multiplier}"))));
                File.WriteAllLines(Path.Combine(directory, "Day4-paths.csv"), traces);
            }

            AssertChapterDaySettled(game, game.CurrentDayDefinition.TargetScore);
            Assert.That(rows.Sum(row => row.bumper), Is.Positive);
            Assert.That(game.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == 9038).Status,
                Is.EqualTo(DevicePermissionStatus.Unlocked));
            Assert.That(store.TryLoad(game.Day.SequenceId, out var saved, out string loadError), Is.True, loadError);
            Assert.That(saved.dayId, Is.EqualTo("day4"));
            Assert.That(saved.fixedDeviceIds, Does.Contain(9038u));
            Assert.That(saved.companyScripBalance, Is.EqualTo(save.companyScripBalance));

            void Step()
            {
                float dt = game.FixedStep;
                simulation.StepLauncherMovement(dt);
                game.LaunchPoint.localPosition = simulation.LauncherLocalPosition;
                simulation.BeforePhysics(dt, bridge, game.LaunchPoint.TransformPoint(game.LaunchOffset), game.LaunchPoint.rotation);
                Physics.SyncTransforms();
                bridge.Simulate(dt);
                simulation.AfterPhysics(bridge);
            }
        }

        private static int Wear(IEnumerable<OwnedDeviceSnapshot> devices, int id) =>
            devices.SingleOrDefault(device => device.InstanceId == id).RemainingDurability;
    }
}
