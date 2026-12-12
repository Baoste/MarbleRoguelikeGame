using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MarblesECS.DebugTools;
using NUnit.Framework;
using UnityEngine;

namespace MarblesECS.Tests
{
    public sealed partial class DayFrameworkTests
    {
        [Test]
        public void DebugConfigurationOnlyAcceptsAnExplicitBoolean()
        {
            var path = NewChapterSaveStore().FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Assert.That(DebugConfig.Read(path), Is.False);
            foreach (string text in new[] { "{}", "{\"enabled\":false}", "{\"enabled\":1}", "{\"enabled\":\"true\"}",
                "{\"enabled\":true,}", "{\"enabled\":true,\"enabled\":false}", "{\"enabled\":true} extra" })
            {
                File.WriteAllText(path, text);
                Assert.That(DebugConfig.Read(path), Is.False, text);
            }
            File.WriteAllText(path, "{ \"enabled\" : true }");
            Assert.That(DebugConfig.Read(path), Is.True);
        }

        [Test]
        public void ExplicitDayEntryWaitsForExitAndRejectsOverlappingRequests()
        {
            var balance = GameBalance.Default();
            var gate = new TaskCompletionSource<bool>();
            var registry = new DayBehaviorRegistry();
            int exits = 0;
            registry.RegisterAction("wait", raw => raw, (_, _, _) => { exits++; return gate.Task; });
            var config = GameDaysLoader.Parse(Json(Refs(First, "eventIds", "leave") + "," + Second,
                "[" + Event("leave", "WakeUpExited", Handler("wait", "")) + "]"), balance, registry);
            using var sim = new MarbleSimulation(balance);
            Start(sim, config, new PhysicsStub());
            long version = sim.Day.Version;
            string target = config.Days[1].DayId;
            Assert.That(sim.TryEnterDay(version, "missing", false, out _), Is.False);
            Assert.That(sim.TryEnterDay(version, target, false, out var error), Is.True, error);
            Assert.That(sim.Day.LifecyclePending, Is.True);
            Assert.That(sim.Day.DayIndex, Is.Zero);
            Assert.That(sim.TryEnterDay(version, null, true, out _), Is.False);
            gate.SetResult(true);
            sim.PumpDayLifecycle();
            Assert.That(exits, Is.EqualTo(1));
            Assert.That(sim.Day.DayId, Is.EqualTo(target));
            Assert.That(sim.Day.CompletedDays, Is.Zero);
            Assert.That(sim.Day.LastTransition, Is.EqualTo(DayTransitionReason.DaySelected));
            Assert.That(sim.TryEnterDay(version, target, false, out _), Is.False);
            Assert.That(sim.TryEnterDay(sim.Day.Version, null, true, out error), Is.True, error);
            Assert.That(sim.Day.Attempt, Is.EqualTo(2));
            Assert.That(sim.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
        }

        [Test]
        public void DayJumpAndCatalogUseTheChapterStoreAndReplayNeverPaysTwice()
        {
            var balance = GameBalanceLoader.Load();
            var campaign = GameDaysLoader.Load(balance);
            var first = campaign.Days[0];
            var second = campaign.Days[1];
            var store = NewChapterSaveStore();
            var fresh = new ChapterSaveData { sequenceId = campaign.SequenceId, dayId = first.DayId, runSeed = 17, randomState = 17 };
            var earned = fresh.WithClear(first, second, 17, new uint[0]);
            Assert.That(store.TryCommit(fresh, earned, out var error), Is.True, error);
            using var sim = new MarbleSimulation(balance);
            StartSavedChapter(sim, campaign, new PhysicsStub(), store);
            Assert.That(sim.TryGrantDeviceCatalog(out int added, out error), Is.True, error);
            Assert.That(added, Is.GreaterThan(0));
            Assert.That(sim.TryGrantDeviceCatalog(out added, out error), Is.True, error);
            Assert.That(added, Is.Zero);
            Assert.That(sim.TryEnterDay(sim.Day.Version, first.DayId, false, out error), Is.True, error);
            using var restored = new MarbleSimulation(balance);
            StartSavedChapter(restored, campaign, new PhysicsStub(), store);
            Assert.That(restored.Day.DayId, Is.EqualTo(first.DayId));
            Assert.That(restored.Day.CompletedDays, Is.EqualTo(1));
            Assert.That(restored.GetDevicePermissionCatalog().All(item => item.Status == DevicePermissionStatus.Unlocked), Is.True);
            Assert.That(store.TryLoad(campaign.SequenceId, out var replay, out error), Is.True, error);
            var cleared = replay.WithClear(first, second, 17, new uint[0]);
            Assert.That(cleared.companyScripBalance, Is.EqualTo(earned.companyScripBalance));
            Assert.That(cleared.clears.Length, Is.EqualTo(1));
            Assert.That(restored.TryEnterDay(restored.Day.Version, second.DayId, false, out error), Is.True, error);
            Assert.That(sim.TryEnterDay(sim.Day.Version, second.DayId, false, out _), Is.False, "stale writer");
            Assert.That(sim.Day.DayId, Is.EqualTo(first.DayId));
        }

        [Test]
        public void RestartingAFinishedChapterPreservesItsQualificationAndAllEarnedRewards()
        {
            var balance = GameBalanceLoader.Load();
            var campaign = GameDaysLoader.Load(balance);
            var last = campaign.Days.Last();
            var store = NewChapterSaveStore();
            var fresh = new ChapterSaveData { sequenceId = campaign.SequenceId, dayId = last.DayId, runSeed = 17, randomState = 17 };
            var earned = fresh.WithClear(last, null, 17, new uint[0]);
            Assert.That(store.TryCommit(fresh, earned, out var error), Is.True, error);
            using var sim = new MarbleSimulation(balance);
            StartSavedChapter(sim, campaign, new PhysicsStub(), store);
            Assert.That(sim.Day.Status, Is.EqualTo(DayCampaignStatus.Completed));
            Assert.That(sim.TryEnterDay(sim.Day.Version, null, true, out error), Is.True, error);
            Assert.That(sim.Day.Status, Is.EqualTo(DayCampaignStatus.Active));
            Assert.That(sim.Day.DayId, Is.EqualTo(last.DayId));
            using var restored = new MarbleSimulation(balance);
            StartSavedChapter(restored, campaign, new PhysicsStub(), store);
            Assert.That(restored.Day.Status, Is.EqualTo(DayCampaignStatus.Active));
            Assert.That(restored.Day.IsFormalEmployee && restored.Day.ChapterTwoUnlocked, Is.True);
            Assert.That(restored.Day.CompletedDays, Is.EqualTo(1));
            Assert.That(restored.Session.CompanyScripBalance, Is.EqualTo(earned.companyScripBalance));
        }

        [Test]
        public void FreeShotsKeepTheSupplyLimitAndLowBloodCanDrainAndRecover()
        {
            var balance = GameBalanceLoader.Load();
            using var sim = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(sim, GameDaysLoader.Load(balance), physics);
            Assert.That(sim.TryOpenShop(sim.Day.Version), Is.True);
            ConfirmAndStartProduction(sim);
            Assert.That(sim.BeginRound(), Is.True);
            var context = sim.Context;
            Assert.That(PlayerBloodSystem.TrySet(context, float.NaN), Is.False);
            Assert.That(PlayerBloodSystem.TrySet(context, context.BloodCapacity + 1), Is.False);
            Assert.That(PlayerBloodSystem.TrySet(context, 0), Is.True);
            context.FreeShots = true;
            sim.FireOnce();
            Step(sim, physics);
            Assert.That(sim.Snapshot.OriginalMarblesLaunched, Is.EqualTo(1));
            Assert.That(sim.Snapshot.Phase, Is.EqualTo(RoundPhase.Playing));
            Assert.That(sim.Snapshot.Blood, Is.Zero);
            Assert.That(sim.TryGetMarble(physics.Last, out var ball), Is.True);
            Assert.That(ball.BloodInvestment, Is.Zero);
            context.FreeShots = false;
            Step(sim, physics);
            Assert.That(sim.Snapshot.Phase, Is.EqualTo(RoundPhase.Draining));
            Assert.That(PlayerBloodSystem.TrySet(context, 5), Is.True);
            Assert.That(sim.Snapshot.Phase, Is.EqualTo(RoundPhase.Playing));
        }

        [Test]
        public void ExtraMarblesRespectStepBoundariesTypesAndIndependentSupply()
        {
            var balance = GameBalanceLoader.Load();
            var campaign = GameDaysLoader.Load(balance);
            var physics = new PhysicsStub { RejectSpawnNumber = 1 };
            using var sim = new MarbleSimulation(balance);
            Start(sim, campaign, physics);
            Assert.That(sim.TryOpenShop(sim.Day.Version), Is.True);
            ConfirmAndStartProduction(sim);
            Assert.That(sim.BeginRound(), Is.True);
            var original = sim.Snapshot;
            Assert.That(sim.TryRequestMarbles("unknown", 1, out _, out _), Is.False);
            Assert.That(sim.TryRequestMarbles("clotted", 0, out _, out _), Is.False);
            Assert.That(sim.TryRequestMarbles("clotted", 2, out var batch, out string error), Is.True, error);
            Assert.That(sim.Snapshot.ActiveMarbles, Is.Zero);
            sim.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            Assert.That(sim.TryClearMarbles(out _), Is.False);
            Assert.That(sim.TrySetRoundScore(42), Is.False);
            Assert.That(sim.TryEnterDay(sim.Day.Version, null, true, out _), Is.False);
            sim.AfterPhysics(physics);
            Assert.That(batch.Spawned, Is.Zero);
            Step(sim, physics);
            Step(sim, physics);
            Assert.That(batch.Completed && batch.Error == null, Is.True);
            Assert.That(sim.TryGetMarble(physics.Last, out var ball), Is.True);
            Assert.That(ball.TypeId, Is.EqualTo("clotted"));
            Assert.That(ball.InitialShell, Is.EqualTo(campaign.MarbleTypes[ball.TypeId].InitialPoints));
            Assert.That(ball.BloodInvestment, Is.Zero);
            Assert.That(sim.Snapshot.OriginalMarblesLaunched, Is.Zero);
            Assert.That(sim.TrySetRoundScore(44), Is.True);
            Assert.That(sim.TryClearMarbles(out int cleared), Is.True);
            Assert.That(cleared, Is.EqualTo(2));
            Assert.That(sim.Snapshot.Score, Is.EqualTo(44));
            Assert.That(sim.Snapshot.Blood, Is.EqualTo(original.Blood));
            Assert.That(sim.Context.MarbleQuery.IsEmptyIgnoreFilter, Is.True);
            Assert.That(physics.TryGetPosition(physics.Last, out _), Is.False);
            Assert.That(sim.TryRequestMarbles("clotted", 3, out batch, out error), Is.True, error);
            Step(sim, physics);
            Assert.That(sim.TryEnterDay(sim.Day.Version, null, true, out error), Is.True, error);
            Assert.That(batch.Completed && batch.Error != null, Is.True);
            Assert.That(sim.Snapshot.ActiveMarbles, Is.Zero);
            Assert.That(sim.Snapshot.Score, Is.Zero);
        }

        [Test]
        public void UnlimitedDurabilityPreservesWearAndOnceKeysAndRepairRestoresTheOriginalLimit()
        {
            var balance = GameBalanceLoader.Load();
            using var sim = new MarbleSimulation(balance);
            sim.StartSession(new PhysicsStub());
            var c = sim.Context;
            var definition = c.Balance.Devices.First(d => d.Durability > 2);
            var device = CampaignStateUtility.CreateSingleDevice(c, definition, new OwnedDeviceData { Placed = true });
            int remaining() => DeviceDurabilitySystem.Remaining(c, c.Manager.GetComponentData<OwnedDeviceData>(device));
            int maximum = remaining();
            Assert.That(DeviceDurabilitySystem.TryUse(c, device), Is.True);
            DeviceDurabilitySystem.SetUnlimited(c, true);
            Assert.That(remaining(), Is.EqualTo(-1));
            Assert.That(DeviceDurabilitySystem.TryUseOnce(c, device, "batch"), Is.True);
            DeviceDurabilitySystem.SetUnlimited(c, false);
            Assert.That(DeviceDurabilitySystem.TryUseOnce(c, device, "batch"), Is.True);
            Assert.That(remaining(), Is.EqualTo(maximum - 1));
            Assert.That(DeviceDurabilitySystem.RestoreAll(c), Is.EqualTo(1));
            Assert.That(remaining(), Is.EqualTo(maximum));
            Assert.That(definition.Durability, Is.EqualTo(maximum));
        }
    }
}
