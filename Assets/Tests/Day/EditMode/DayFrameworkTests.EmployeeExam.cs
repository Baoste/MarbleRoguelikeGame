using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MarblesECS.Tests
{
    public sealed partial class DayFrameworkTests
    {
        [Test]
        public void EmployeeExamShufflesExactlyTheConfiguredTypesWithinEachBatch()
        {
            var balance = GameBalanceLoader.Load();
            var definition = GameDaysLoader.Load(balance);
            Assert.That(definition.Days.Take(6).All(day => day.MaterialBatches.Count == 0), Is.True);
            var exam = definition.Days.Last();
            Assert.That(exam.DayId, Is.EqualTo("day6"));
            Assert.That(exam.TargetScore, Is.EqualTo(1000));
            Assert.That(exam.DailyLoadout.MaxLoadoutTypeCount, Is.EqualTo(5));
            Assert.That(exam.EmployeeQualificationOnClear && exam.RequireMorningPrepBeforeLoadout, Is.True);
            Assert.That(exam.MaterialBatches.Select(batch => batch.Count), Is.EqualTo(new[] { 25, 25, 25, 25 }));
            string[] types = { "normal", "clotted", "slipstream", "hardened" };
            var expected = new[] { new[] { 20, 5, 0, 0 }, new[] { 8, 15, 2, 0 }, new[] { 5, 3, 15, 2 }, new[] { 2, 2, 3, 18 } };
            var order = MarbleSupplyDefinition.Prepare(exam, 37491, 1).Select(shell => shell.TypeId).ToArray();
            Assert.That(types.Select(id => order.Count(type => type == id)), Is.EqualTo(new[] { 35, 25, 20, 20 }));
            for (int i = 0; i < expected.Length; i++)
            {
                var batch = order.Skip(i * 25).Take(25).ToArray();
                Assert.That(types.Select(id => batch.Count(type => type == id)), Is.EqualTo(expected[i]));
            }
            Assert.That(MarbleSupplyDefinition.Prepare(exam, 37491, 909).Select(shell => shell.TypeId), Is.EqualTo(order));
            Assert.That(MarbleSupplyDefinition.Prepare(exam, 37492, 1).Select(shell => shell.TypeId), Is.Not.EqualTo(order));
            var renamed = GameDaysLoader.Parse(Resources.Load<TextAsset>("GameDays").text.Replace("\"day6\"", "\"exam\""), balance).Days.Last();
            Assert.That(MarbleSupplyDefinition.Prepare(renamed, 37491, 1).Select(shell => shell.TypeId), Is.Not.EqualTo(order));
        }

        [TestCase("\"typeId\": \"clotted\", \"count\": 5", "\"typeId\": \"unknown\", \"count\": 5", "typeId")]
        [TestCase("\"typeId\": \"clotted\", \"count\": 5", "\"typeId\": \"normal\", \"count\": 5", "typeId")]
        [TestCase("\"typeId\": \"clotted\", \"count\": 5", "\"typeId\": \"clotted\", \"count\": 4", "counts must sum to 25")]
        [TestCase("\"materialBatches\": [", "\"materialBatches\": [{\"count\":1,\"marbles\":[{\"typeId\":\"normal\",\"count\":1}]},", "batch sizes must sum")]
        [TestCase("\"materialBatches\": [", "\"marbleSupply\": [], \"materialBatches\": [", "specify only one")]
        public void EmployeeExamRejectsInvalidBatchConfiguration(string source, string replacement, string message)
        {
            string json = Resources.Load<TextAsset>("GameDays").text.Replace(source, replacement);
            Assert.That(() => GameDaysLoader.Parse(json, GameBalanceLoader.Load()), Throws.ArgumentException
                .With.Message.Contains("materialBatches").And.Message.Contains(message));
        }

        [Test]
        public void EmployeeExamPublishesQualificationOnlyAfterSaveRetryAndRecoversItOnce()
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var definition = GameDaysLoader.Load(balance);
            var store = NewChapterSaveStore();
            WriteVersionOneExamSave(store, cleared: false);
            byte[] before = File.ReadAllBytes(store.FilePath);
            var physics = new PhysicsStub();
            using (var simulation = new MarbleSimulation(balance))
            {
                StartSavedChapter(simulation, definition, physics, store);
                Assert.That(simulation.Day.DayId, Is.EqualTo("day6"));
                Assert.That(simulation.Day.RunSeed, Is.EqualTo(37491));
                Assert.That(simulation.Day.ChapterTwoUnlocked || simulation.Day.IsFormalEmployee, Is.False);
                long version = simulation.Day.Version;
                Assert.That(simulation.TryOpenShop(version), Is.False);
                Assert.That(simulation.TryCompleteMorningPrep(simulation.CurrentDayDefinition.MorningPrep.Single().ObjectiveId, version), Is.True);
                Assert.That(simulation.TryOpenShop(version), Is.True);
                Assert.That(simulation.TryToggleLoadoutPeg(version, 9033), Is.True);
                Assert.That(simulation.TryConfirmLoadout(version), Is.True);
                Assert.That(simulation.TryCloseShop(version), Is.True);
                Assert.That(simulation.TryCompleteWakeUp(version, out var error), Is.True, error);
                Assert.That(simulation.BeginRound(), Is.True);

                simulation.FireOnce();
                Step(simulation, physics);
                Step(simulation, physics, SupplyScore(physics.Last, 1000));
                Assert.That(simulation.Session.RoundScore, Is.GreaterThanOrEqualTo(1000));
                Assert.That(simulation.CashOut(), Is.False);

                using (File.Open(store.FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                {
                    FinishSupply(simulation, physics);
                    Assert.That(simulation.Session.OriginalMarblesLaunched, Is.EqualTo(100));
                    Assert.That(simulation.Session.Phase, Is.EqualTo(RoundPhase.Draining));
                    Assert.That(simulation.Session.TotalScore, Is.Zero);
                    Assert.That(simulation.Day.SettledRounds, Is.Zero);
                    Assert.That(simulation.Day.CompletedDays, Is.EqualTo(6));
                    Assert.That(simulation.Day.ChapterTwoUnlocked || simulation.Day.IsFormalEmployee, Is.False);
                    Assert.That(simulation.ChapterProgressSaveError, Is.Not.Null);
                    Assert.That(simulation.TryRetryChapterProgressSave(simulation.Day.Version, out _), Is.False);
                    Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(before));
                }

                Assert.That(simulation.TryRetryChapterProgressSave(simulation.Day.Version, out error), Is.True, error);
                Assert.That(simulation.Day.ChapterTwoUnlocked && simulation.Day.IsFormalEmployee, Is.True);
                Assert.That(simulation.Day.SettledRounds, Is.EqualTo(1));
                Assert.That(simulation.Session.TotalScore, Is.EqualTo(simulation.Session.RoundScore));
                Assert.That(simulation.TryRetryChapterProgressSave(simulation.Day.Version, out _), Is.False);
                Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out error), Is.True, error);
                Assert.That(simulation.TryCompleteRest(simulation.Day.Version, out _), Is.False);
            }

            Assert.That(store.TryLoad(definition.SequenceId, out var saved, out var loadError), Is.True, loadError);
            Assert.That(saved.version, Is.EqualTo(ChapterSaveData.CurrentVersion));
            Assert.That(saved.revision, Is.EqualTo(13));
            Assert.That(saved.recoveryEntry, Is.EqualTo(ChapterSaveData.Completed));
            Assert.That(saved.clears.Count(clear => clear.dayId == "day6"), Is.EqualTo(1));
            Assert.That(saved.companyScripBalance, Is.EqualTo(12));
            Assert.That(saved.chapterTwoUnlocked && saved.formalEmployee, Is.True);
            using var resumed = new MarbleSimulation(balance);
            StartSavedChapter(resumed, definition, new PhysicsStub(), store);
            AssertCompletedEmployeeExam(resumed);
        }

        [Test]
        public void EmployeeExamRestoresVersionOneCompletedChapterWithoutAwardingAgain()
        {
            var balance = GameBalanceLoader.Load();
            var definition = GameDaysLoader.Load(balance);
            var store = NewChapterSaveStore();
            WriteVersionOneExamSave(store, cleared: true);
            byte[] before = File.ReadAllBytes(store.FilePath);
            using var simulation = new MarbleSimulation(balance);
            StartSavedChapter(simulation, definition, new PhysicsStub(), store);
            AssertCompletedEmployeeExam(simulation);
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(before));
        }

        private static void AssertCompletedEmployeeExam(MarbleSimulation simulation)
        {
            Assert.That(simulation.Day.Status, Is.EqualTo(DayCampaignStatus.Completed));
            Assert.That(simulation.Day.ChapterTwoUnlocked && simulation.Day.IsFormalEmployee, Is.True);
            Assert.That(simulation.Day.CompletedDays, Is.EqualTo(7));
            Assert.That(simulation.Day.SettledRounds, Is.Zero);
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(12));
            Assert.That(simulation.TryCompleteDaySettlement(simulation.Day.Version, out _), Is.False);
            Assert.That(simulation.TryRetryChapterProgressSave(simulation.Day.Version, out _), Is.False);
        }

        private static void WriteVersionOneExamSave(ChapterSaveStore store, bool cleared)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath));
            string entry = cleared ? "ChapterCompleted" : "Morning";
            string finalClear = cleared ? ", {\"dayId\":\"day6\",\"companyScripAwarded\":0}" : string.Empty;
            File.WriteAllText(store.FilePath, $@"{{
                ""version"": 1, ""revision"": 12, ""sequenceId"": ""campaign"", ""dayId"": ""day6"",
                ""recoveryEntry"": ""{entry}"", ""companyScripBalance"": 12, ""runSeed"": 37491, ""randomState"": 689,
                ""purchasedDeviceIds"": [], ""fixedDeviceIds"": [9040, 9035, 9037, 9038, 9036],
                ""clears"": [
                    {{""dayId"":""day0"",""companyScripAwarded"":2}}, {{""dayId"":""day1"",""companyScripAwarded"":4}},
                    {{""dayId"":""day2"",""companyScripAwarded"":6}}, {{""dayId"":""day3"",""companyScripAwarded"":0}},
                    {{""dayId"":""day4"",""companyScripAwarded"":0}}, {{""dayId"":""day5"",""companyScripAwarded"":0}}{finalClear}
                ]
            }}");
        }
    }
}
