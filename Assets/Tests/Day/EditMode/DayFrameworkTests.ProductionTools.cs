using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MarblesECS.Tests
{
    public sealed partial class DayFrameworkTests
    {
        [Test]
        public void ProductionToolPurchasesAreAtomicAndOldSavesStartWithToolsLocked()
        {
            var balance = GameBalanceLoader.Load();
            var campaign = GameDaysLoader.Load(balance);
            var store = NewChapterSaveStore();
            Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath));
            File.WriteAllText(store.FilePath, @"{
                ""version"": 2, ""revision"": 1, ""sequenceId"": ""campaign"", ""dayId"": ""day0"",
                ""recoveryEntry"": ""Morning"", ""companyScripBalance"": 2, ""runSeed"": 17, ""randomState"": 17,
                ""purchasedDeviceIds"": [], ""fixedDeviceIds"": [], ""clears"": [],
                ""formalEmployee"": false, ""chapterTwoUnlocked"": false
            }");

            using var game = new MarbleSimulation(balance);
            using var stale = new MarbleSimulation(balance);
            StartSavedChapter(game, campaign, new PhysicsStub(), store);
            StartSavedChapter(stale, campaign, new PhysicsStub(), store);
            long version = game.Day.Version;
            Assert.That(game.ProductionTools.Select(tool => (tool.ToolId, tool.UnlockCost)),
                Is.EqualTo(new[] { ("shovel", 2), ("repair", 3) }));
            Assert.That(game.IsProductionToolUnlocked("shovel"), Is.False);
            Assert.That(game.IsProductionToolUnlocked("repair"), Is.False);
            Assert.That(game.TryBuyProductionTool(version, "shovel", out _), Is.False);
            Assert.That(game.TryOpenShop(version), Is.True);
            Assert.That(stale.TryOpenShop(stale.Day.Version), Is.True);
            var loadout = game.DailyLoadout;
            byte[] before = File.ReadAllBytes(store.FilePath);
            Assert.That(game.TryBuyProductionTool(version - 1, "shovel", out _), Is.False);
            Assert.That(game.TryBuyProductionTool(version, "repair", out var error), Is.False);
            Assert.That(error, Does.Contain("工票不足"));
            using (new FileStream(store.FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                Assert.That(game.TryBuyProductionTool(version, "shovel", out error), Is.False);
                Assert.That(game.Session.CompanyScripBalance, Is.EqualTo(2));
                Assert.That(game.IsProductionToolUnlocked("shovel"), Is.False);
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(before));
            }

            Assert.That(game.TryBuyProductionTool(version, "shovel", out error), Is.True, error);
            Assert.That(game.DailyLoadout.Revision, Is.EqualTo(loadout.Revision));
            Assert.That(game.DailyLoadout.SelectedCount, Is.EqualTo(loadout.SelectedCount));
            Assert.That(game.Day.RandomState, Is.EqualTo(17));
            Assert.That(game.TryBuyProductionTool(version, "shovel", out error), Is.False);
            Assert.That(error, Does.Contain("已解锁"));
            Assert.That(stale.TryBuyProductionTool(stale.Day.Version, "shovel", out error), Is.False);
            Assert.That(error, Does.Contain("另一个会话"));
            Assert.That(stale.Session.CompanyScripBalance, Is.EqualTo(2));
            Assert.That(stale.IsProductionToolUnlocked("shovel"), Is.False);

            using var restored = new MarbleSimulation(balance);
            StartSavedChapter(restored, campaign, new PhysicsStub(), store);
            Assert.That(restored.IsProductionToolUnlocked("shovel"), Is.True);
            Assert.That(restored.IsProductionToolUnlocked("repair"), Is.False);
            Assert.That(restored.Session.CompanyScripBalance, Is.Zero);
            Assert.That(restored.GetOwnedDevices(), Is.Empty);
        }

        [Test]
        public void ProductionToolsRecheckDurabilityWalletAndPlacementAtCommit()
        {
            const uint valuePeg = 9034;
            var balance = GameBalanceLoader.Load();
            balance.Devices.Single(device => device.Id == valuePeg).BiomassScrapPrice = 5;
            var campaign = GameDaysLoader.Load(balance);
            var store = NewChapterSaveStore();
            var morning = ToolTestMorning(campaign);
            Assert.That(store.TryCommit(morning, morning.WithProductionToolPurchase("repair", 3)
                .WithProductionToolPurchase("shovel", 2), out string error), Is.True, error);
            using var game = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            StartSavedChapter(game, campaign, physics, store);
            Assert.That(game.TryUseProductionTool("repair", 1, out var preview), Is.False);
            Assert.That(preview.Status, Is.EqualTo(ProductionToolStatus.Unavailable));
            Assert.That(game.TryOpenShop(game.Day.Version), Is.True);
            ConfirmAndStartProduction(game);
            Assert.That(game.BeginRound(), Is.True);

            Assert.That(game.TryInstallDevice(valuePeg, 0, 0, .1f, 0, out int id), Is.True);
            var context = game.Context;
            Assert.That(context.TryGetDevice(id, out var entity, out _), Is.True);
            DeviceDurabilitySystem.SetLimit(context, entity, 4);
            Assert.That(game.PreviewProductionTool("repair", id).Status, Is.EqualTo(ProductionToolStatus.FullDurability));
            Assert.That(DeviceDurabilitySystem.TryUseOnce(context, entity, "test-batch"), Is.True);
            Assert.That(DeviceDurabilitySystem.TryUse(context, id), Is.True);
            preview = game.PreviewProductionTool("repair", id);
            Assert.That(preview.Status, Is.EqualTo(ProductionToolStatus.Repair));
            Assert.That(preview.RemainingDurability, Is.EqualTo(2));
            Assert.That(preview.MaxDurability, Is.EqualTo(4));
            Assert.That(preview.ScrapCost, Is.EqualTo(3));

            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, 2);
            Assert.That(game.TryUseProductionTool("repair", id, out preview), Is.False);
            Assert.That(preview.Status, Is.EqualTo(ProductionToolStatus.InsufficientScrap));
            Assert.That(game.GetOwnedDevices().Single().RemainingDurability, Is.EqualTo(2));
            Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(2));
            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, 3);
            game.BeforePhysics(.02f, physics, Vector3.zero, Quaternion.identity);
            Assert.That(game.TryUseProductionTool("repair", id, out _), Is.False);
            Assert.That(game.TryUseProductionTool("shovel", id, out _), Is.False);
            game.AfterPhysics(physics);

            Assert.That(game.TryUseProductionTool("repair", id, out _), Is.True);
            Assert.That(game.Session.BiomassScrapBalance, Is.Zero);
            Assert.That(DeviceDurabilitySystem.TryUseOnce(context, entity, "test-batch"), Is.True);
            Assert.That(game.GetOwnedDevices().Single().RemainingDurability, Is.EqualTo(4));
            Assert.That(game.TryUseProductionTool("repair", id, out preview), Is.False);
            Assert.That(preview.Status, Is.EqualTo(ProductionToolStatus.FullDurability));
            DeviceDurabilitySystem.SetLimit(context, entity, -1);
            Assert.That(game.PreviewProductionTool("repair", id).Status, Is.EqualTo(ProductionToolStatus.UnlimitedDurability));
            DeviceDurabilitySystem.SetLimit(context, entity, 1);
            Assert.That(DeviceDurabilitySystem.TryUse(context, id), Is.True);
            Assert.That(game.TryUseProductionTool("repair", id, out preview), Is.False);
            Assert.That(preview.Status, Is.EqualTo(ProductionToolStatus.Exhausted));
            Assert.That(game.TryUseProductionTool("shovel", int.MaxValue, out preview), Is.False);
            Assert.That(preview.Status, Is.EqualTo(ProductionToolStatus.InvalidTarget));
            Assert.That(game.TryUseProductionTool("shovel", id, out _), Is.True);
            Assert.That(game.TryUseProductionTool("shovel", id, out _), Is.False);
            Assert.That(physics.TryGetDevicePose(id, out _), Is.False);
            Assert.That(game.GetOwnedDevices(), Is.Empty);
            Assert.That(game.Session.BiomassScrapBalance, Is.Zero);
            CampaignWalletSystem.Credit(context, GameCurrency.BiomassScrap, 5);
            Assert.That(game.TryInstallDevice(valuePeg, 0, 0, .1f, 0, out int replacement), Is.True);
            Assert.That(replacement, Is.Not.EqualTo(id));
        }

        [Test]
        public void ShovelRemovesLinkedInstallationAndReleasesItsHeldMarble()
        {
            const uint portal = 9039;
            var balance = GameBalanceLoader.Load();
            var source = GameDaysLoader.Load(balance);
            var ids = new[] { portal };
            var loadout = new DailyLoadoutDefinition(ids, ids, ids, 1, 1, LoadoutSelectionMode.Manual, null);
            var campaign = source.WithDays(source.Days[0].WithSetup(null, null, 100, loadout, skipMorningPrep: false));
            var store = NewChapterSaveStore();
            var morning = ToolTestMorning(campaign);
            Assert.That(store.TryCommit(morning, morning.WithProductionToolPurchase("shovel", 2)
                .WithProductionToolPurchase("repair", 3), out var error), Is.True, error);
            using var game = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            StartSavedChapter(game, campaign, physics, store);
            Assert.That(game.TryOpenShop(game.Day.Version), Is.True);
            ConfirmAndStartProduction(game);
            Assert.That(game.TryInstallDevice(portal, -3, 0, .1f, 0, out int first), Is.True);
            Assert.That(game.TryInstallDevice(portal, 3, 0, .1f, 0, out int second), Is.True);
            Assert.That(game.BeginRound(), Is.True);
            game.FireOnce();
            Step(game, physics);
            var context = game.Context;
            var key = physics.Last;
            Assert.That(context.TryGetFlying(key, out var marble), Is.True);
            Assert.That(HeldMotionSystem.Begin(context, marble, first, DeviceHit(key, first), 10), Is.True);
            Assert.That(context.TryGetDevice(first, out var firstEntity, out _), Is.True);
            DeviceDurabilitySystem.SetLimit(context, firstEntity, 1);
            Assert.That(DeviceDurabilitySystem.TryUse(context, first), Is.True);
            Assert.That(game.PreviewProductionTool("repair", second).Status, Is.EqualTo(ProductionToolStatus.Exhausted));
            long scrap = game.Session.BiomassScrapBalance;

            Assert.That(game.TryUseProductionTool("shovel", first, out var preview), Is.True);
            Assert.That(preview.RemovesPack, Is.True);
            Assert.That(game.GetOwnedDevices(), Is.Empty);
            Assert.That(physics.TryGetDevicePose(first, out _) || physics.TryGetDevicePose(second, out _), Is.False);
            Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(scrap));
            Step(game, physics);
            Assert.That(context.TryGetFlying(key, out marble), Is.True);
            Assert.That(context.Manager.HasComponent<HeldMotion>(marble), Is.False);
        }

        private static ChapterSaveData ToolTestMorning(DayCampaignDefinition campaign) => new ChapterSaveData
        {
            sequenceId = campaign.SequenceId, dayId = campaign.Days[0].DayId,
            companyScripBalance = 5, runSeed = 17, randomState = 17
        };
    }
}
