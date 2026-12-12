using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MarblesECS.Tests
{
    public sealed partial class DayFrameworkTests
    {
        [Test]
        public void TrainingAndHardenedDaysDeclareTheirOwnStockAndOriginals()
        {
            var balance = GameBalanceLoader.Load();
            var definition = GameDaysLoader.Load(balance);
            var configuredTargets = ConfigJson.Read(Resources.Load<TextAsset>("GameDays").text, "GameDays.json").Array("days")
                .Select(row => ConfigFields.From(row, "Configured day"))
                .ToDictionary(row => row.String("dayId"), row => row.Number("targetScore"));
            var training = definition.Days[4];
            Assert.That(training.DayId, Is.EqualTo("day4"));
            Assert.That(training.TargetScore, Is.EqualTo(configuredTargets[training.DayId]));
            Assert.That(training.MarbleSupply.GroupBy(row => row.TypeId)
                .Select(group => (group.Key, group.Sum(row => row.Count))), Is.EqualTo(new[]
            {
                ("normal", 40), ("clotted", 30), ("corrupted", 30)
            }));
            Assert.That(training.Production.UsesTrainingStock, Is.True);
            Assert.That(training.Production.AllowDeviceReturn || training.Production.AllowDeviceSale, Is.False);
            Assert.That(training.Production.DestroyExhaustedDevices && training.Production.ClearDevicesOnDaySettlement, Is.True);
            Assert.That(training.TrainingStock.Select(row => (row.DeviceId, row.Count, row.RequiresPermanentPermission)), Is.EqualTo(new[]
            {
                (9033u, 2, false), (9034u, 3, false), (9040u, 2, false), (9035u, 3, false),
                (9037u, 2, false), (9041u, 2, false), (9018u, 1, true)
            }));
            var hardened = definition.Days[5];
            Assert.That(hardened.DayId, Is.EqualTo("day5"));
            Assert.That(hardened.TargetScore, Is.EqualTo(configuredTargets[hardened.DayId]));
            Assert.That(hardened.InitialBiomassScrap, Is.EqualTo(50));
            Assert.That(hardened.RequireMorningPrepBeforeLoadout, Is.True);
            Assert.That(hardened.DailyLoadout.MaxLoadoutTypeCount, Is.EqualTo(5));
            Assert.That(hardened.MarbleSupply.GroupBy(row => (row.TypeId, row.InitialShell))
                .Select(group => (group.Key.TypeId, group.Sum(row => row.Count), group.Key.InitialShell)), Is.EqualTo(new[]
            {
                ("normal", 45, 0), ("clotted", 20, 2), ("corrupted", 15, 0), ("hardened", 20, 6)
            }));
            Assert.That(definition.DeviceUnlocks.Entries.Single(entry => entry.DeviceId == 9036).DayId, Is.EqualTo(training.DayId));
        }

        [TestCase("{ \"deviceId\": 9033, \"count\": 2 }", "{ \"deviceId\": 9034, \"count\": 2 }", "deviceId")]
        [TestCase("{ \"deviceId\": 9033, \"count\": 2 }", "{ \"deviceId\": 9033, \"count\": 0 }", "count")]
        [TestCase("\"deviceSupply\": \"TrainingStock\"", "\"deviceSupply\": \"SelectedTypes\"", "trainingStock")]
        public void TrainingStockValidationReportsTheFailingField(string before, string after, string field)
        {
            var balance = GameBalanceLoader.Load();
            string original = Resources.Load<TextAsset>("GameDays").text;
            string changed = original.Replace(before, after);
            Assert.That(changed, Is.Not.EqualTo(original));
            var error = Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(changed, balance));
            Assert.That(error.Message, Does.Contain(field));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TrainingStockIsAtomicAndRestoresTheQuiescentMorningOnRetry(bool copyPermission)
        {
            const uint economy = 9033, copy = 9018;
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var definition = GameDaysLoader.Load(balance);
            var store = SeedChapterMorning(definition, 4, phaseTwoPermissions: true);
            Assert.That(store.TryLoad(definition.SequenceId, out var seeded, out var error), Is.True, error);
            if (copyPermission)
                Assert.That(store.TryCommit(seeded, seeded.WithPurchase(copy, 2), out error), Is.True, error);
            byte[] saved = File.ReadAllBytes(store.FilePath);
            var physics = new PhysicsStub();
            using var simulation = new MarbleSimulation(balance);
            StartSavedChapter(simulation, definition, physics, store);
            long tickets = simulation.Session.CompanyScripBalance;
            var baseline = simulation.GetDailyPegs().Select(peg => (peg.DefinitionId, peg.TrainingRemaining, peg.Durability)).ToArray();
            Assert.That(baseline.Select(peg => peg.Durability), Is.EqualTo(baseline.Select(peg =>
                balance.Devices.Single(device => device.Id == peg.DefinitionId).Durability)));
            Assert.That(baseline.Sum(peg => peg.TrainingRemaining), Is.EqualTo(copyPermission ? 15 : 14));
            Assert.That(baseline.Any(peg => peg.DefinitionId == copy), Is.EqualTo(copyPermission));
            Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == 9038).Status,
                Is.EqualTo(DevicePermissionStatus.Unlocked), "version 1 save clears restore a later fixed permission");
            Assert.That(simulation.TryOpenShop(simulation.Day.Version), Is.True);
            Assert.That(simulation.TryToggleLoadoutPeg(simulation.Day.Version, economy), Is.False);
            Assert.That(simulation.TryBuyDevicePermission(simulation.Day.Version, 9039, out _), Is.False);
            Assert.That(simulation.TryBuyDevicePermission(simulation.Day.Version, copy, out _), Is.False);
            Assert.That(simulation.BuyOffer(0), Is.False);
            Assert.That(simulation.RefreshShop(), Is.False);
            ConfirmAndStartProduction(simulation);

            physics.RejectDevicePlacement = true;
            int revision = simulation.Session.LayoutRevision;
            Assert.That(simulation.TryInstallDevice(economy, 1, 0, 0, 0, out _), Is.False);
            Assert.That(simulation.Session.LayoutRevision, Is.EqualTo(revision));
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(Left(economy), Is.EqualTo(2));
            physics.RejectDevicePlacement = false;

            Assert.That(simulation.TryInstallDevice(economy, 1, 0, 0, 0, out int first), Is.True);
            Assert.That(Left(economy), Is.EqualTo(1));
            Assert.That(simulation.TryInstallDevice(economy, 1, 0, 0, 0, out _), Is.False);
            Assert.That(simulation.TryInstallDevice(economy, float.NaN, 0, 0, 0, out _), Is.False);
            Assert.That(Left(economy), Is.EqualTo(1));
            Assert.That(simulation.RemoveDevicePlacement(first), Is.False);
            Assert.That(simulation.SellDevice(first), Is.False);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.Zero);
            Assert.That(simulation.GetOwnedDevices().Single().PurchasePrice, Is.Zero);
            if (copyPermission)
            {
                Assert.That(simulation.TryInstallDevice(copy, 0, 2, 0, 0, out _), Is.True);
                Assert.That(Left(copy), Is.Zero);
            }
            else Assert.That(simulation.TryInstallDevice(copy, 0, 2, 0, 0, out _), Is.False);

            Assert.That(simulation.BeginRound(), Is.True);
            var order = new List<string>();
            var broken = new List<DeviceBrokenEvent>();
            simulation.DeviceBroken += broken.Add;
            int wear = simulation.GetOwnedDevices().Single(peg => peg.InstanceId == first).RemainingDurability;
            int expectedWear = wear, expectedScrap = 0;
            var supply = simulation.Context.OriginalMarbleSupply;
            int replacement = 0;
            for (int i = 0; i < 100; i++)
            {
                simulation.FireOnce();
                simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
                Assert.That(simulation.TryGetMarble(physics.Last, out var marble), Is.True);
                order.Add(marble.TypeId);
                if (marble.InitialShell == 0 && broken.Count == 0)
                {
                    expectedWear = Math.Max(0, expectedWear - 1 - supply[i].Shell.ExtraDeviceDurabilityCost);
                    expectedScrap++;
                    simulation.EnqueueContact(DeviceHit(physics.Last, first));
                }
                simulation.EnqueueContact(SupplyScore(physics.Last, 0));
                simulation.AfterPhysics(physics);
                if (broken.Count == 1 && replacement == 0)
                {
                    Assert.That(broken.Single().InstanceId, Is.EqualTo(first));
                    Assert.That(physics.TryGetDevicePose(first, out _), Is.False);
                    Assert.That(expectedWear, Is.Zero);
                    Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(expectedScrap));
                    Assert.That(Left(economy), Is.EqualTo(1));
                    Assert.That(simulation.TryInstallDevice(economy, 1, 0, 0, 0, out replacement), Is.True);
                    Assert.That(replacement, Is.Not.EqualTo(first));
                    Assert.That(simulation.GetOwnedDevices().Single(peg => peg.InstanceId == replacement).RemainingDurability, Is.EqualTo(wear));
                    Assert.That(Left(economy), Is.Zero);
                    Assert.That(simulation.TryInstallDevice(economy, 2, 1, 0, 0, out _), Is.False, "scrap cannot buy more training stock");
                    Assert.That(simulation.TryInstallDevice(9039, -2, 1, 0, 0, out _), Is.False);
                }
            }
            DrainRushDrops(simulation, physics);
            Assert.That(replacement, Is.Positive);
            Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
            Assert.That(simulation.Session.Phase, Is.EqualTo(RoundPhase.Build));
            Assert.That(simulation.Session.BiomassScrapBalance, Is.Zero);
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(tickets));
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(physics.TryGetDevicePose(replacement, out _), Is.False);
            Assert.That(simulation.GetDailyPegs().Select(peg => (peg.DefinitionId, peg.TrainingRemaining, peg.Durability)), Is.EqualTo(baseline));
            Assert.That(simulation.Context.OriginalMarbleSupply.Select(marble => marble.Shell.TypeId), Is.EqualTo(order));
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(saved));

            int? Left(uint id) => simulation.GetDailyPegs().Single(peg => peg.DefinitionId == id).TrainingRemaining;
        }

        [Test]
        public void DayFiveClearPersistsTheHeavyDeclotterAndDaySixRejectsASixthType()
        {
            const uint heavy = 9036;
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var definition = GameDaysLoader.Load(balance);
            var store = SeedChapterMorning(definition, 4, phaseTwoPermissions: true);
            byte[] before = File.ReadAllBytes(store.FilePath);
            var physics = new PhysicsStub();
            using var simulation = new MarbleSimulation(balance);
            StartSavedChapter(simulation, definition, physics, store);
            Assert.That(simulation.TryOpenShop(simulation.Day.Version), Is.True);
            ConfirmAndStartProduction(simulation);
            Assert.That(simulation.TryInstallDevice(9034, 0, 0, 0, 0, out _), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.FireOnce();
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(SupplyScore(physics.Last, simulation.Session.TargetScore));
            simulation.AfterPhysics(physics);
            Assert.That(simulation.CashOut(), Is.False);
            using (var saveLock = new FileStream(store.FilePath + ".lock", FileMode.Open, FileAccess.Write, FileShare.None))
            {
                FinishSupply(simulation, physics);
                Assert.That(simulation.ChapterProgressSaveError, Is.Not.Null);
                Assert.That(simulation.Day.SettledRounds, Is.Zero);
                Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == heavy).Status,
                    Is.EqualTo(DevicePermissionStatus.DayClear));
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(before));
            }
            Assert.That(simulation.TryRetryChapterProgressSave(simulation.Day.Version, out var error), Is.True, error);
            Assert.That(simulation.TryRetryChapterProgressSave(simulation.Day.Version, out _), Is.False);
            Assert.That(simulation.Day.SettledRounds, Is.EqualTo(1));
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(simulation.GetDailyPegs(), Is.Empty);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.Zero);
            Assert.That(store.TryLoad(definition.SequenceId, out var written, out error), Is.True, error);
            Assert.That(written.dayId, Is.EqualTo("day5"));
            Assert.That(written.fixedDeviceIds.Count(id => id == heavy), Is.EqualTo(1));
            Assert.That(written.clears.Count(clear => clear.dayId == "day4"), Is.EqualTo(1));
            Assert.That(written.purchasedDeviceIds, Is.Empty);
            Assert.That(written.companyScripBalance, Is.EqualTo(simulation.Session.CompanyScripBalance));

            byte[] committed = File.ReadAllBytes(store.FilePath);
            using var resumed = new MarbleSimulation(balance);
            StartSavedChapter(resumed, definition, new PhysicsStub(), store);
            long version = resumed.Day.Version;
            Assert.That(resumed.Day.DayId, Is.EqualTo("day5"));
            Assert.That(resumed.TryOpenShop(version), Is.False);
            Assert.That(resumed.TryCompleteMorningPrep("read-hardened-supply", version), Is.True);
            Assert.That(resumed.TryOpenShop(version), Is.True);
            foreach (uint id in new[] { 9033u, 9034u, 9040u, heavy, 9035u })
                Assert.That(resumed.TryToggleLoadoutPeg(version, id), Is.True);
            Assert.That(resumed.TryToggleLoadoutPeg(version, 9038), Is.False);
            Assert.That(resumed.DailyLoadout.SelectedCount, Is.EqualTo(5));
            Assert.That(resumed.TryConfirmLoadout(version), Is.True);
            Assert.That(resumed.TryCloseShop(version), Is.True);
            Assert.That(resumed.TryCompleteWakeUp(version, out error), Is.True, error);
            Assert.That(resumed.TryInstallDevice(9038, 1, 3, 0, 0, out _), Is.False);
            long balanceBefore = resumed.Session.BiomassScrapBalance;
            Assert.That(resumed.TryInstallDevice(9034, 0, 0, 0, 0, out int first), Is.True);
            Assert.That(resumed.TryInstallDevice(9034, 2, 0, 0, 0, out int second), Is.True);
            Assert.That(first, Is.Not.EqualTo(second));
            var value = balance.Devices.Single(device => device.Id == 9034);
            Assert.That(resumed.GetDailyPegs().Single(peg => peg.DefinitionId == 9034).Durability, Is.EqualTo(value.Durability));
            Assert.That(resumed.GetOwnedDevices().Select(device => device.RemainingDurability),
                Is.EqualTo(new[] { value.Durability, value.Durability }));
            Assert.That(resumed.Session.BiomassScrapBalance, Is.EqualTo(balanceBefore - 2 * value.InstallPrice));
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(committed));
        }
    }
}
