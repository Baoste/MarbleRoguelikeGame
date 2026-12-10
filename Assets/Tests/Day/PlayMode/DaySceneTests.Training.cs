using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Cinemachine;
using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace MarblesECS.Tests
{
    public sealed partial class DaySceneTests
    {
        private const uint PhaseFiveSeed = 37491;

        [UnityTest]
        public IEnumerator DayOneRetriesWhenTheMachineScoresWithoutTheEconomyBenefit() =>
            RunChapterMachine(0, "Day1-without-economy", new MachineTrial
            {
                slots = new[] { Slot(9034, .60f, .53f) }, expectMissingEconomyBenefit = true
            });

        [UnityTest]
        public IEnumerator DayTwoUsesTheConfiguredSupplyAndBudget() =>
            RunChapterMachine(1, "Day2-configured", new MachineTrial
            {
                slots = new[] { Slot(9034, .60f, .53f), Slot(9040, -.75f, -1.31f) }
            });

        [UnityTest]
        public IEnumerator DayThreeUsesTheConfiguredSupplyAndBudget() =>
            RunChapterMachine(2, "Day3-configured", new MachineTrial
            {
                slots = new[] { Slot(9035, 1.90f, .95f), Slot(9034, .60f, .53f), Slot(9040, -.75f, -1.31f) }
            });

        [UnityTest]
        public IEnumerator DayFourUsesTheConfiguredSupplyAndBudget() =>
            RunChapterMachine(3, "Day4-configured", new MachineTrial
            {
                slots = new[] { Slot(9037, 1.90f, .95f), Slot(9034, .60f, .53f), Slot(9040, -.75f, -1.31f) }
            });

        [UnityTest]
        public IEnumerator DayFiveRunsTheCompanyTrainingSupplyOnTheMachine() =>
            RunChapterMachine(4, "Day5", new MachineTrial { slots = LightDeclottingLayout(training: true) });

        [UnityTest]
        public IEnumerator DayFiveWaitsForTheLastOriginalAndItsPhysXCopy() =>
            RunChapterMachine(4, "Day5-copy", new MachineTrial
            {
                slots = LightDeclottingLayout(training: true).Append(Slot(9018, .60f, -1.73f)).ToArray(),
                hasCopyPermission = true, expectFinalChild = true, lastZ = -1.675f
            });

        [UnityTest]
        public IEnumerator DaySixRunsHardenedSupplyWithAHeavyDeclotter() =>
            RunChapterMachine(5, "Day6-heavy", new MachineTrial
            {
                minHardenedBroken = 1, clottedZ = .40f, hardenedZ = .70f, slots = HeavyDeclottingLayout()
            });

        [UnityTest]
        public IEnumerator DaySixRunsHardenedSupplyWithLightDeclottingAndMotionControl() =>
            RunChapterMachine(5, "Day6-light", new MachineTrial
            {
                minHardenedBroken = 1, slots = LightDeclottingLayout(training: false)
            });

        [UnityTest]
        public IEnumerator DaySevenRunsTheEmployeeExamWithoutScripDevices() =>
            RunChapterMachine(6, "Day7-heavy", new MachineTrial
            {
                minHardenedBroken = 1, clottedZ = .40f, hardenedZ = .70f, slots = HeavyDeclottingLayout()
            });

        [UnityTest]
        public IEnumerator DaySevenRunsTheEmployeeExamWithLightDeclottingAndMotionControl() =>
            RunChapterMachine(6, "Day7-light", new MachineTrial { slots = LightDeclottingLayout(training: false) });

        [UnityTest]
        public IEnumerator DaySevenCommitsTheDrainedMachineAfterSaveRetry() =>
            RunChapterMachine(6, "Day7-save-retry", new MachineTrial
            {
                minHardenedBroken = 1, clottedZ = .40f, hardenedZ = .70f, slots = HeavyDeclottingLayout()
            }, saveRetryTarget: 200);

        [UnityTest]
        public IEnumerator DaySevenKeepsDrainingUntilTheLastCopyExits() =>
            RunChapterMachine(6, "Day7-copy", new MachineTrial
            {
                scrap = 73, hasCopyPermission = true, expectFinalChild = true, lastZ = -1.675f,
                clottedZ = .40f, hardenedZ = .70f,
                slots = HeavyDeclottingLayout().Append(Slot(9018, .60f, -1.73f)).ToArray()
            });

        private static MachineSlot[] HeavyDeclottingLayout() => new[]
        {
            Slot(9036, 1.75f, 1.08f), Slot(9035, 1.08f, .06f), Slot(9034, .40f, .68f),
            Slot(9034, -1.55f, 1f), Slot(9034, .35f, -.55f), Slot(9034, -.83f, -.22f)
        };

        private static MachineSlot[] LightDeclottingLayout(bool training)
        {
            var slots = new List<MachineSlot>
            {
                Slot(9035, 1.90f, .95f), Slot(9035, 1.08f, .06f), Slot(9034, .40f, .68f),
                Slot(9034, -1.55f, 1f), Slot(9034, .35f, -.55f)
            };
            if (training) slots.Add(Slot(9040, -.75f, -1.31f));
            slots.Add(Slot(9040, -1.56f, -.23f));
            slots.Add(Slot(9038, -.58f, -.37f));
            return slots.ToArray();
        }

        [Serializable]
        private sealed class MachineTrial
        {
            public string route;
            public uint seed = PhaseFiveSeed;
            public long scrap = -1;
            public bool hasCopyPermission;
            public bool expectFinalChild;
            public bool expectMissingEconomyBenefit;
            public int minHardenedBroken;
            public float normalZ = .40f, clottedZ = .66f, slipstreamZ = .66f, hardenedZ = .66f;
            public float lastZ = 999;
            public MachineSlot[] slots;
        }

        [Serializable]
        private struct MachineSlot
        {
            public uint id;
            public float x, z;
        }

        [Serializable]
        private sealed class MachineTrials
        {
            public MachineTrial[] trials;
        }

        private static MachineSlot Slot(uint id, float x, float z) => new MachineSlot { id = id, x = x, z = z };

        private IEnumerator RunChapterMachine(int dayIndex, string route, MachineTrial trial, long? saveRetryTarget = null)
        {
            string overridePath = Environment.GetEnvironmentVariable("MARBLES_PHASE5_TRIAL_FILE");
            if (!string.IsNullOrEmpty(overridePath))
            {
                var candidates = JsonUtility.FromJson<MachineTrials>(File.ReadAllText(overridePath));
                trial = candidates.trials.SingleOrDefault(candidate => candidate.route == route) ?? trial;
            }

            var definition = GameDaysLoader.Load(GameBalanceLoader.Load());
            var store = new ChapterSaveStore(Path.Combine(NewChapterFixtureDirectory(), "chapter-campaign.json"));
            var save = SeedMachineMorning(definition, store, dayIndex, trial.seed, trial.hasCopyPermission);
            byte[] before = File.ReadAllBytes(store.FilePath);
            yield return LoadTestScene(controller =>
            {
                controller.RefreshRandomSeedOnNewRun = false;
                controller.ChapterSaveStoreOverride = store;
                if (trial.scrap < 0) return;
                controller.ConfigureDayCampaign((_, campaign) =>
                {
                    var days = campaign.Days.ToArray();
                    var day = days[dayIndex];
                    days[dayIndex] = day.WithSetup(day.BoardLayoutFile, day.BoardLayout, trial.scrap, day.DailyLoadout, day.SkipMorningPrep);
                    return campaign.WithDays(days);
                });
            });
            var game = InTestScene<MarbleGameController>();
            yield return Until(() => game.IsReady, $"configured machine for {route}");
            localScene = game.PhysicsRoot.gameObject.scene;
            Assert.That(game.Day.DayId, Is.EqualTo(definition.Days[dayIndex].DayId));
            Assert.That(game.Day.RunSeed, Is.EqualTo(trial.seed));
            Assert.That(game.Session.CompanyScripBalance, Is.EqualTo(save.companyScripBalance));
            bool training = game.Session.Production.UsesTrainingStock;
            long version = game.Day.Version;
            if (game.CurrentDayDefinition.RequireMorningPrepBeforeLoadout)
                Assert.That(game.TryOpenShop(version), Is.False, "read the supply briefing first");
            foreach (var note in game.CurrentDayDefinition.MorningPrep)
                Assert.That(game.TryCompleteMorningPrep(note.ObjectiveId, version), Is.True);
            Assert.That(game.TryOpenShop(version), Is.True);
            var types = trial.slots.Select(slot => slot.id).Distinct().ToArray();
            if (!training)
            {
                if (dayIndex >= 5) Assert.That(game.DailyLoadout.Capacity, Is.EqualTo(5));
                foreach (uint id in types)
                    if (!game.GetDailyPegs().Single(peg => peg.DefinitionId == id).Selected)
                        Assert.That(game.TryToggleLoadoutPeg(version, id), Is.True);
            }
            else
            {
                Assert.That(game.GetDailyPegs().Sum(peg => peg.TrainingRemaining), Is.EqualTo(trial.hasCopyPermission ? 15 : 14));
                Assert.That(game.TryBuyDevicePermission(version, 9018, out _), Is.False);
            }
            Assert.That(game.TryConfirmLoadout(version), Is.True);
            Assert.That(game.TryCloseShop(version), Is.True);
            Assert.That(game.TryCompleteWakeUp(version, out var error), Is.True, error);
            game.AutoMoveLauncher = false;

            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var simulation = (MarbleSimulation)typeof(MarbleGameController).GetField("simulation", privateInstance).GetValue(game);
            var bridge = (MarblePhysicsBridge)typeof(MarbleGameController).GetField("bridge", privateInstance).GetValue(game);
            var configuredSupply = simulation.Context.OriginalMarbleSupply.Select(marble => marble.Shell).ToArray();
            var supply = configuredSupply.Length == 0
                ? new MarbleShell[game.Session.Production.OriginalMarbleQuota] : configuredSupply;
            var stockAtStart = game.GetDailyPegs();
            var startingScrap = game.Session.BiomassScrapBalance;
            if (saveRetryTarget.HasValue)
            {
                // Exercise a successful commit with PhysX scores at the current shared durability.
                var round = simulation.Context.Round;
                round.TargetScore = saveRetryTarget.Value;
                simulation.Context.Round = round;
            }
            long target = game.Session.TargetScore;
            var instances = new int[trial.slots.Length];
            var installs = new List<string> { "shot,slot,type,x,z,instance,paid,durability,remainingScrap,remainingStock" };
            var paths = new List<string> { "shot,type,steps,x,y,z,shell" };
            var scores = new List<MarbleScoreEvent>();
            var destroyed = new List<DeviceBrokenEvent>();
            var rows = new List<MachineShot>();
            SessionSnapshot? finalSession = null;
            OwnedDeviceSnapshot[] finalDevices = null;
            DailyPegSnapshot[] finalStock = null;
            uint[] missingBenefits = null;
            var beforeLastStep = game.Session;
            long installCost = 0;
            int targetReachedAt = 0, boardResets = 0;
            bool finalChildOutlastedOriginal = false;
            simulation.DeviceBroken += destroyed.Add;
            simulation.DayBoardResetting += CaptureSettlement;

            InstallMissing(1);
            bool capture = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MARBLES_PHASE5_REPORTS"));
            if (capture)
            {
                var rig = InTestScene<DiegeticMachineUI>();
                var camera = InTestScene<CinemachineBrain>();
                yield return Until(() => rig.IsBoardOpen && !camera.IsBlending, $"{route} layout view");
                CapturePhaseFiveView(route + "-layout");
            }
            Assert.That(game.BeginRound(), Is.True);
            simulation.SetFlow(1);
            simulation.SetLauncherMovementInput(0, false);
            using var saveLock = saveRetryTarget.HasValue
                ? new FileStream(store.FilePath + ".lock", FileMode.Open, FileAccess.Write, FileShare.None) : null;
            for (int shot = 0; shot < supply.Length; shot++)
            {
                if (shot > 0) InstallMissing(shot + 1);
                var beforeShot = game.Session;
                int batchSize = dayIndex == 6 ? 25 : 100;
                Assert.That(beforeShot.MarbleBatch.BatchSize, Is.EqualTo(batchSize));
                Assert.That(beforeShot.MarbleBatch.BatchCount, Is.EqualTo(100 / batchSize));
                Assert.That(beforeShot.MarbleBatch.BatchNumber, Is.EqualTo(shot / batchSize + 1));
                Assert.That(beforeShot.MarbleBatch.LaunchedInBatch, Is.EqualTo(shot % batchSize));
                var installed = game.GetOwnedDevices();
                string type = supply[shot].TypeId;
                float lane = type switch
                {
                    "clotted" => trial.clottedZ, "slipstream" => trial.slipstreamZ,
                    "hardened" => trial.hardenedZ, _ => trial.normalZ
                };
                if (shot == supply.Length - 1 && trial.lastZ != 999) lane = trial.lastZ;
                simulation.RequestLauncherPosition(lane);
                for (int wait = 0; wait < 120 && Mathf.Abs(simulation.LauncherLocalPosition.z - lane) > .0001f; wait++)
                    Step();
                scores.Clear();
                int brokenBefore = destroyed.Count;
                for (int wait = 0; wait < 30 && game.Session.OriginalMarblesLaunched == shot; wait++)
                {
                    simulation.FireOnce();
                    Step();
                }
                Assert.That(game.Session.OriginalMarblesLaunched, Is.EqualTo(shot + 1));
                var original = simulation.Context.Marbles.Keys.Single();
                Assert.That(simulation.TryGetMarble(original, out var launchedMarble), Is.True);
                Assert.That(launchedMarble.TypeId, Is.EqualTo(type));
                Assert.That(launchedMarble.InitialShell, Is.EqualTo(supply[shot].InitialPoints));
                if (shot == supply.Length - 1) Assert.That(game.Session.Phase, Is.EqualTo(RoundPhase.Draining));
                if (dayIndex == 6 && (shot == 24 || shot == 99))
                {
                    game.SetPaused(true);
                    yield return null;
                    var label = InTestScene<DiegeticMachineUI>().BatchProgressLabel;
                    Assert.That(label.text, shot == 24
                        ? Does.StartWith("第 2/4 批").And.Contain("本批 0/25").And.Contain("全天 25/100").And.Contain($"/{target}")
                        : Does.StartWith("排空中").And.Contain("本批 25/25").And.Contain("全天 100/100").And.Contain($"/{target}"));
                    label.ForceMeshUpdate();
                    Assert.That(label.isTextOverflowing, Is.False);
                    CapturePhaseFiveView(route + (shot == 24 ? "-batch-2" : "-draining"));
                    game.SetPaused(false);
                }
                float actualLane = simulation.LauncherLocalPosition.z;
                int steps = 0, originalSteps = 0, maxLive = 1, lastShell = supply[shot].RemainingPoints;
                MarbleKey? heldCopy = null;
                Vector3 copyVelocity = default;
                while (game.Snapshot.ActiveMarbles > 0 && steps < 2400)
                {
                    if (simulation.TryGetMarble(original, out var marble) && bridge.TryGetState(original, out var state))
                    {
                        originalSteps = steps + 1;
                        lastShell = marble.RemainingShell;
                        if (steps % 5 == 0)
                        {
                            var point = game.DeviceOrigin.InverseTransformPoint(state.Position);
                            paths.Add(FormattableString.Invariant(
                                $"{shot + 1},{type},{steps},{point.x:F4},{point.y:F4},{point.z:F4},{lastShell}"));
                        }
                    }
                    if (shot == supply.Length - 1)
                    {
                        Assert.That(game.Day.SettledRounds, Is.Zero);
                        // Keep the exam's real copy in flight until its original exits, independent of the score layout.
                        if (dayIndex == 6 && trial.expectFinalChild && !heldCopy.HasValue && game.Snapshot.ActiveMarbles == 2)
                        {
                            var copy = simulation.Context.MarbleKeys.Single(key => !key.Equals(original));
                            Assert.That(bridge.TryGetState(copy, out var copyState), Is.True);
                            Assert.That(bridge.TrySetSuspended(copy, true), Is.True);
                            heldCopy = copy;
                            copyVelocity = copyState.LinearVelocity;
                        }
                        if (!finalChildOutlastedOriginal && !simulation.TryGetMarble(original, out _))
                        {
                            finalChildOutlastedOriginal = true;
                            Assert.That(game.Session.Phase, Is.EqualTo(RoundPhase.Draining));
                            Assert.That(game.Session.OriginalMarblesLaunched, Is.EqualTo(100));
                            if (dayIndex == 6 && capture)
                            {
                                game.SetPaused(true);
                                yield return null;
                                CapturePhaseFiveView(route + "-last-copy");
                                game.SetPaused(false);
                            }
                            if (heldCopy.HasValue)
                            {
                                Assert.That(bridge.TrySetSuspended(heldCopy.Value, false), Is.True);
                                Assert.That(bridge.TrySetVelocity(heldCopy.Value, copyVelocity), Is.True);
                            }
                        }
                    }
                    maxLive = Math.Max(maxLive, game.Snapshot.ActiveMarbles);
                    Step();
                    steps++;
                }
                Assert.That(game.Snapshot.ActiveMarbles, Is.Zero, $"original {shot + 1} and its descendants have exited");
                DrainScores();
                var after = finalSession ?? game.Session;
                Assert.That(scores.Select(score => score.Key).Distinct().Count(), Is.EqualTo(scores.Count), "each marble settles at most once");
                Assert.That(scores.Sum(score => score.Score), Is.EqualTo(after.RoundScore - beforeShot.RoundScore));
                var liveDevices = finalDevices ?? game.GetOwnedDevices();
                var wear = installed.Where(device => device.Durability > 0).GroupBy(device => device.DefinitionId)
                    .ToDictionary(group => group.Key, group => group.Sum(device => device.RemainingDurability -
                        liveDevices.FirstOrDefault(now => now.InstanceId == device.InstanceId).RemainingDurability));
                var scoredOriginal = scores.Where(score => score.Key.Equals(original)).Sum(score => score.Score);
                int shellExits = after.ShellMarblesExited - beforeShot.ShellMarblesExited;
                int unbrokenExits = after.UnbrokenShellMarblesExited - beforeShot.UnbrokenShellMarblesExited;
                rows.Add(new MachineShot
                {
                    Batch = beforeShot.MarbleBatch.BatchNumber,
                    Type = type, Lane = actualLane, Seconds = originalSteps * game.FixedStep, DrainSeconds = steps * game.FixedStep,
                    Points = after.RoundScore - beforeShot.RoundScore, OriginalPoints = scoredOriginal,
                    OriginalScored = scores.Any(score => score.Key.Equals(original)), ScoredChildren = scores.Count(score => !score.Key.Equals(original)),
                    MaxLive = maxLive, ShellExits = shellExits, UnbrokenExits = unbrokenExits,
                    OriginalBroke = supply[shot].RemainingPoints > 0 && (lastShell == 0 || (maxLive == 1 && shellExits > unbrokenExits)),
                    Wear = wear, Destroyed = destroyed.Count - brokenBefore,
                    Balance = finalSession.HasValue && game.Day.Result == DayResult.Succeeded
                        ? beforeLastStep.BiomassScrapBalance : after.BiomassScrapBalance,
                    Stock = (finalStock ?? game.GetDailyPegs()).Sum(peg => peg.TrainingRemaining)
                });
                if (targetReachedAt == 0 && after.RoundScore >= target)
                {
                    targetReachedAt = shot + 1;
                    if (shot + 1 < supply.Length)
                    {
                        Assert.That(game.Session.Phase, Is.EqualTo(RoundPhase.Playing));
                        Assert.That(game.CashOut(), Is.False);
                        Assert.That(game.Day.SettledRounds, Is.Zero);
                    }
                }
            }
            if (saveLock != null)
            {
                Assert.That(game.Session.RoundScore, Is.GreaterThanOrEqualTo(target));
                Assert.That(game.ChapterProgressSaveError, Is.Not.Null);
                Assert.That(game.Session.Phase, Is.EqualTo(RoundPhase.Draining));
                Assert.That(game.Day.SettledRounds, Is.Zero);
                Assert.That(game.Day.IsFormalEmployee || game.Day.ChapterTwoUnlocked, Is.False);
                Assert.That(game.TryRetryChapterProgressSave(game.Day.Version, out _), Is.False);
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(before));
                saveLock.Dispose();
                Assert.That(game.TryRetryChapterProgressSave(game.Day.Version, out error), Is.True, error);
            }
            simulation.DayBoardResetting -= CaptureSettlement;
            simulation.DeviceBroken -= destroyed.Add;
            Assert.That(boardResets, Is.EqualTo(1));
            Assert.That(finalSession.HasValue, Is.True);
            Assert.That(finalSession.Value.OriginalMarblesLaunched, Is.EqualTo(100));
            Assert.That(rows.Count, Is.EqualTo(100));
            Assert.That(rows.Sum(row => row.Points), Is.EqualTo(finalSession.Value.RoundScore));
            ReportMachineRun(route, trial, target, startingScrap, installCost, targetReachedAt,
                finalChildOutlastedOriginal, stockAtStart, finalStock, rows, installs, paths);
            if (trial.expectFinalChild) Assert.That(finalChildOutlastedOriginal, Is.True);
            Assert.That(rows.Count(row => row.Type == "hardened" && row.OriginalBroke), Is.GreaterThanOrEqualTo(trial.minHardenedBroken));
            if (trial.expectMissingEconomyBenefit)
            {
                Assert.That(finalSession.Value.RoundScore, Is.GreaterThanOrEqualTo(target));
                Assert.That(missingBenefits, Is.EqualTo(new[] { 9033u }));
            }

            if (finalSession.Value.RoundScore < target || missingBenefits.Length != 0)
            {
                Assert.That(game.Day.DayId, Is.EqualTo(definition.Days[dayIndex].DayId));
                Assert.That(game.Day.Attempt, Is.EqualTo(2));
                Assert.That(game.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
                Assert.That(game.Day.SettledRounds, Is.Zero);
                Assert.That(game.Session.OriginalMarblesLaunched, Is.Zero);
                Assert.That(game.Session.CompanyScripBalance, Is.EqualTo(save.companyScripBalance));
                Assert.That(game.GetOwnedDevices(), Is.Empty);
                Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(startingScrap));
                Assert.That(game.GetDailyPegs().Select(peg => peg.TrainingRemaining),
                    Is.EqualTo(stockAtStart.Select(peg => peg.TrainingRemaining)));
                Assert.That(simulation.Context.OriginalMarbleSupply.Select(marble => marble.Shell.TypeId),
                    Is.EqualTo(configuredSupply.Select(shell => shell.TypeId)));
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(before));
                yield break;
            }

            AssertChapterDaySettled(game, target);
            Assert.That(game.Session.BiomassScrapBalance, Is.Zero);
            Assert.That(game.GetOwnedDevices(), Is.Empty);
            Assert.That(game.Session.CompanyScripBalance, Is.EqualTo(save.companyScripBalance + game.CurrentDayDefinition.ClearCompanyScripReward));
            Assert.That(store.TryLoad(definition.SequenceId, out var updated, out error), Is.True, error);
            Assert.That(updated.revision, Is.EqualTo(save.revision + 1));
            Assert.That(updated.clears.Count(clear => clear.dayId == game.Day.DayId), Is.EqualTo(1));
            foreach (var unlock in definition.DeviceUnlocks.Entries.Where(unlock =>
                unlock.Method == DeviceUnlockMethod.DayClear && unlock.DayId == game.Day.DayId))
                Assert.That(updated.fixedDeviceIds.Count(id => id == unlock.DeviceId), Is.EqualTo(1));
            Assert.That(updated.purchasedDeviceIds, Is.EqualTo(save.purchasedDeviceIds));
            bool finalDay = dayIndex == definition.Days.Count - 1;
            Assert.That(updated.dayId, Is.EqualTo(definition.Days[finalDay ? dayIndex : dayIndex + 1].DayId));
            var written = File.ReadAllBytes(store.FilePath);
            Assert.That(game.CashOut(), Is.False);
            Assert.That(game.TryRetryChapterProgressSave(game.Day.Version, out _), Is.False);
            Assert.That(game.Day.SettledRounds, Is.EqualTo(1));
            Assert.That(game.TryCompleteDaySettlement(game.Day.Version, out error), Is.True, error);
            Assert.That(game.TryCompleteDaySettlement(game.Day.Version, out _), Is.False);
            Assert.That(game.TryCompleteRest(game.Day.Version, out error), Is.True, error);
            Assert.That(game.Day.DayId, Is.EqualTo(updated.dayId));
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(written));
            if (finalDay)
            {
                Assert.That(updated.recoveryEntry, Is.EqualTo(ChapterSaveData.Completed));
                Assert.That(updated.chapterTwoUnlocked && updated.formalEmployee, Is.True);
                Assert.That(game.Day.Status, Is.EqualTo(DayCampaignStatus.Completed));
                Assert.That(game.Day.ChapterTwoUnlocked && game.Day.IsFormalEmployee, Is.True);
                Assert.That(updated.clears, Has.Length.EqualTo(7));
                yield return null;
                CapturePhaseFiveView(route + "-chapter-complete");
                var previousLocalScene = localScene;
                yield return SceneManager.UnloadSceneAsync(testScene);
                yield return Until(() => !previousLocalScene.isLoaded, "first machine's physics scene unloads before recovery");
                yield return LoadTestScene(controller => controller.ChapterSaveStoreOverride = store);
                game = InTestScene<MarbleGameController>();
                yield return Until(() => game.IsReady, "restored employee qualification");
                localScene = game.PhysicsRoot.gameObject.scene;
                Assert.That(game.Day.Status, Is.EqualTo(DayCampaignStatus.Completed));
                Assert.That(game.Day.ChapterTwoUnlocked && game.Day.IsFormalEmployee, Is.True);
                Assert.That(game.Day.CompletedDays, Is.EqualTo(7));
                Assert.That(game.Day.SettledRounds, Is.Zero);
                Assert.That(game.Snapshot.ActiveMarbles, Is.Zero);
                Assert.That(game.GetOwnedDevices(), Is.Empty);
                Assert.That(game.CashOut(), Is.False);
                Assert.That(game.TryCompleteRest(game.Day.Version, out _), Is.False);
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(written));
                yield break;
            }
            Assert.That(game.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
            if (training) Assert.That(game.GetDailyPegs().All(peg => !peg.TrainingRemaining.HasValue), Is.True);
            Assert.That(game.Snapshot.ActiveMarbles, Is.Zero);
            Assert.That(game.Session.OriginalMarblesLaunched, Is.Zero);
            if (capture && dayIndex == 5)
            {
                var walker = InTestScene<RoomCameraMovement>();
                yield return Until(() => walker.CanMove, "Day 7 morning is open");
                CapturePhaseFiveView(route + "-Day7-morning");
            }

            void InstallMissing(int shot)
            {
                for (int i = 0; i < instances.Length; i++)
                {
                    if (game.TryGetOwnedDevice(instances[i], out _)) continue;
                    var placement = trial.slots[i];
                    if (!game.CanSelectInstallation(placement.id)) continue;
                    var beforeInstall = game.Session;
                    var pegBefore = game.GetDailyPegs().First(peg => peg.DefinitionId == placement.id);
                    Assert.That(game.TryInstallDevice(placement.id, placement.x, placement.z, 0, out instances[i]), Is.True,
                        $"slot {i + 1}, device {placement.id} ({placement.x}, {placement.z}) before shot {shot}");
                    Assert.That(game.TryGetOwnedDevice(instances[i], out var device), Is.True);
                    installCost += device.PurchasePrice;
                    var peg = game.GetDailyPegs().First(item => item.DefinitionId == device.DefinitionId);
                    var deviceDefinition = game.Balance.Devices.Single(item => item.Id == device.DefinitionId);
                    Assert.That(device.PurchasePrice, Is.EqualTo(training ? 0L : deviceDefinition.InstallPrice));
                    Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(beforeInstall.BiomassScrapBalance - device.PurchasePrice));
                    Assert.That(game.Session.CompanyScripBalance, Is.EqualTo(beforeInstall.CompanyScripBalance));
                    Assert.That(peg.TrainingRemaining, Is.EqualTo(pegBefore.TrainingRemaining - 1));
                    Assert.That(peg.Durability, Is.EqualTo(deviceDefinition.Durability));
                    Assert.That(device.RemainingDurability, Is.EqualTo(deviceDefinition.Durability));
                    Assert.That(game.RemoveDevicePlacement(device.InstanceId), Is.False);
                    Assert.That(game.SellDevice(device.InstanceId), Is.False);
                    installs.Add(FormattableString.Invariant(
                        $"{shot},{i + 1},{placement.id},{device.X:F3},{device.Z:F3},{device.InstanceId},{device.PurchasePrice},{device.Durability},{game.Session.BiomassScrapBalance},{peg.TrainingRemaining}"));
                }
            }

            void Step()
            {
                beforeLastStep = game.Session;
                StepMachine(game, simulation, bridge);
            }

            void DrainScores()
            {
                while (simulation.TryDequeueScore(out var score)) scores.Add(score);
            }

            void CaptureSettlement()
            {
                boardResets++;
                finalSession = game.Session;
                finalDevices = game.GetOwnedDevices();
                finalStock = game.GetDailyPegs();
                var unmet = new List<uint>();
                foreach (var benefit in simulation.Context.Manager.GetBuffer<DayBenefitProgress>(simulation.Context.RoundEntity))
                    if (benefit.Count < benefit.Requirement.MinimumCount) unmet.Add(benefit.Requirement.DeviceId);
                missingBenefits = unmet.ToArray();
                DrainScores();
            }
        }

        private static void StepMachine(MarbleGameController game, MarbleSimulation simulation, MarblePhysicsBridge bridge)
        {
            float dt = game.FixedStep;
            simulation.StepLauncherMovement(dt);
            game.LaunchPoint.localPosition = simulation.LauncherLocalPosition;
            simulation.BeforePhysics(dt, bridge, game.LaunchPoint.TransformPoint(game.LaunchOffset), game.LaunchPoint.rotation);
            Physics.SyncTransforms();
            bridge.Simulate(dt);
            simulation.AfterPhysics(bridge);
        }

        private static ChapterSaveData SeedMachineMorning(DayCampaignDefinition definition, ChapterSaveStore store,
            int dayIndex, uint seed, bool hasCopyPermission)
        {
            var save = new ChapterSaveData { sequenceId = definition.SequenceId, dayId = "day0", runSeed = seed, randomState = seed };
            if (dayIndex == 0)
            {
                save.revision = 1;
                Assert.That(store.TryCommit(new ChapterSaveData { sequenceId = definition.SequenceId }, save, out var error), Is.True, error);
            }
            for (int i = 0; i < dayIndex; i++)
            {
                var day = definition.Days[i];
                var fixedIds = definition.DeviceUnlocks.Entries.Where(unlock =>
                    unlock.Method == DeviceUnlockMethod.DayClear && unlock.DayId == day.DayId &&
                    unlock.DeviceId != 9037 && unlock.DeviceId != 9038).Select(unlock => unlock.DeviceId);
                var next = save.WithClear(day, definition.Days[i + 1], seed, fixedIds);
                if (i == dayIndex - 1)
                {
                    next.companyScripBalance = 0;
                    if (hasCopyPermission) next.purchasedDeviceIds = new[] { 9018u };
                }
                Assert.That(store.TryCommit(save, next, out var error), Is.True, error);
                save = next;
            }
            return save;
        }

        private sealed class MachineShot
        {
            public int Batch;
            public string Type;
            public float Lane, Seconds, DrainSeconds;
            public long Points, OriginalPoints, Balance;
            public int MaxLive, ScoredChildren, ShellExits, UnbrokenExits, Destroyed;
            public int? Stock;
            public bool OriginalBroke, OriginalScored;
            public Dictionary<uint, int> Wear;
        }

        private static void ReportMachineRun(string route, MachineTrial trial, long target, long startingScrap, long spent,
            int targetShot, bool finalChildOutlastedOriginal, DailyPegSnapshot[] stockAtStart, DailyPegSnapshot[] stockAtEnd,
            List<MachineShot> rows, List<string> installs, List<string> paths)
        {
            var types = trial.slots.Select(slot => slot.id).Distinct().OrderBy(id => id).ToArray();
            var summary = new List<string>
            {
                FormattableString.Invariant(
                    $"{route} seed={trial.seed}, flow=1, dt=1/60, lane settled before each launch. Score={rows.Sum(row => row.Points)}/{target}, targetShot={targetShot}, originals={rows.Count}."),
                $"Layout X/Z: {string.Join("; ", trial.slots.Select(slot => FormattableString.Invariant($"{slot.id} ({slot.x:F3}, {slot.z:F3})")))}.",
                $"Scrap: start={startingScrap}, spent={spent}, remaining={rows.Last().Balance}. Final child outlasted original: {finalChildOutlastedOriginal}.",
                $"Stock start: {Stock(stockAtStart)}. Stock end: {Stock(stockAtEnd)}."
            };
            foreach (var group in rows.GroupBy(row => row.Type))
                summary.Add(FormattableString.Invariant(
                    $"{group.Key}: n={group.Count()}, score={group.Sum(row => row.Points)}, mean={group.Average(row => row.Seconds):F3}s, scored={group.Count(row => row.OriginalScored)} originals/{group.Sum(row => row.ScoredChildren)} children, broke={group.Count(row => row.OriginalBroke)}, shell exits={group.Sum(row => row.ShellExits)}, unbroken={group.Sum(row => row.UnbrokenExits)}, wear [{string.Join(", ", types.Select(id => $"{id}={group.Sum(row => Use(row, id))}"))}]."));
            foreach (var batch in rows.GroupBy(row => row.Batch))
                summary.Add($"Batch {batch.Key}: {batch.Sum(row => row.Points)} points. " +
                    string.Join(", ", batch.GroupBy(row => row.Type).Select(group => $"{group.Key} {group.Sum(row => row.Points)}")));
            foreach (var line in summary) TestContext.WriteLine(line);

            string folder = Environment.GetEnvironmentVariable("MARBLES_PHASE5_REPORTS");
            if (string.IsNullOrEmpty(folder)) return;
            string prefix = Path.Combine(folder, $"{Environment.GetEnvironmentVariable("MARBLES_PHASE5_TAG")}-{route}");
            string heading = "shot,batch,type,launcherZ,seconds,drainSeconds,score,originalScore,originalScored,scoredChildren,maxLive," +
                "broke,shellExits,unbrokenExits,destroyed,remainingScrap,remainingStock," + string.Join(",", types.Select(id => $"uses{id}"));
            File.WriteAllLines(prefix + "-shots.csv", new[] { heading }.Concat(rows.Select((row, i) => FormattableString.Invariant(
                $"{i + 1},{row.Batch},{row.Type},{row.Lane:F4},{row.Seconds:F4},{row.DrainSeconds:F4},{row.Points},{row.OriginalPoints},{row.OriginalScored},{row.ScoredChildren},{row.MaxLive},{row.OriginalBroke},{row.ShellExits},{row.UnbrokenExits},{row.Destroyed},{row.Balance},{row.Stock},{string.Join(",", types.Select(id => Use(row, id)))}"))));
            File.WriteAllLines(prefix + "-paths.csv", paths);
            File.WriteAllLines(prefix + "-installs.csv", installs);
            File.WriteAllLines(prefix + "-summary.txt", summary);

            static int Use(MachineShot row, uint id) => row.Wear.TryGetValue(id, out int spentWear) ? spentWear : 0;
            static string Stock(DailyPegSnapshot[] stock) => string.Join(", ", stock
                .Where(peg => peg.TrainingRemaining.HasValue).Select(peg => $"{peg.DefinitionId}={peg.TrainingRemaining}"));
        }
    }
}
