using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MarblesECS.PhysX;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MarblesECS.Tests
{
    public sealed partial class DayFrameworkTests
    {
        private const string Features = ",\"productionFeatures\":[\"DevicePlacement\",\"Rush\",\"GamblingWheel\"]";
        private const int FirstTarget = 150, SecondTarget = 450;
        private const string First = "{\"dayId\":\"fixture-first\",\"order\":1,\"targetScore\":150,\"clearCompanyScripReward\":35" + Features + "}";
        private const string Second = "{\"dayId\":\"fixture-second\",\"order\":2,\"targetScore\":450,\"clearCompanyScripReward\":45" + Features + "}";

        [Test]
        public void DeviceIndexRejectsDuplicatesAndDoesNotResolveRetiredEntities()
        {
            var balance = GameBalanceLoader.Load();
            foreach (var device in balance.Devices) device.StartingCount = 0;
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            simulation.StartSession(physics);
            var context = simulation.Context;
            var definition = CampaignStateUtility.Device(context, 9001);
            var original = CampaignStateUtility.CreateSingleDevice(context, definition, default);
            var data = context.Manager.GetComponentData<OwnedDeviceData>(original);
            int id = data.InstanceId;
            var originalScript = context.DeviceScripts.Get(id, definition.Id);

            context.Manager.SetEnabled(original, false);
            Assert.That(CampaignStateUtility.FindDevice(context, id, out _), Is.False);
            Assert.Throws<InvalidOperationException>(() => CampaignStateUtility.CreateDeviceEntity(context, data, default));
            context.Manager.SetEnabled(original, true);
            Assert.That(CampaignStateUtility.FindDevice(context, id, out var found), Is.True);
            Assert.That(found, Is.EqualTo(original));

            // Simulate an invalid handle arriving from an ECS-side teardown.
            context.Manager.DestroyEntity(original);
            Assert.That(CampaignStateUtility.FindDevice(context, id, out _), Is.False);
            Assert.That(originalScript.IsDisposed, Is.True);
            var restored = CampaignStateUtility.CreateDeviceEntity(context, data, default);
            Assert.That(CampaignStateUtility.FindDevice(context, id, out found), Is.True);
            Assert.That(found, Is.EqualTo(restored));
            Assert.That(found, Is.Not.EqualTo(original));

            simulation.StartSession(physics);
            Assert.That(CampaignStateUtility.FindDevice(context, id, out _), Is.False);
            var next = CampaignStateUtility.CreateSingleDevice(context, definition, default);
            Assert.That(CampaignStateUtility.FindDevice(context, id, out found), Is.True);
            Assert.That(found, Is.EqualTo(next));
        }

        [Test]
        public void TickFreezesItsMembersAndRechecksWearAndScriptBinding()
        {
            var balance = GameBalanceLoader.Load();
            foreach (var device in balance.Devices) device.StartingCount = 0;
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            const uint seed = 83;
            simulation.StartSession(physics, seed);
            var context = simulation.Context;
            var definition = CampaignStateUtility.Device(context, 9001);
            const string tick = "function OnTick(api) api:TrySetYaw(api:RandomRange(0, 1)) end";
            context.DeviceScripts.CreateScript = resource => resource.CreateScript(tick);

            var first = AddPlaced(1);
            var removed = AddPlaced(2);
            var dormant = AddPlaced(3);
            var noTick = AddPlaced(4);
            var resource = DeviceResourceCatalog.Current.Get(definition.Id);
            context.DeviceScripts.Bind(noTick.id, resource.CreateScript("local unused = 0"));
            DeviceDurabilitySystem.SetLimit(context, dormant.entity, 0);
            Assert.That(simulation.BeginRound(), Is.True);

            var calls = new List<int>();
            var poses = new List<int>();
            int added = 0;
            physics.DevicePoseRead = id => poses.Add(id);
            physics.DeviceYaw = id =>
            {
                calls.Add(id);
                if (id != first.id || added != 0) return;
                CampaignStateUtility.DestroyDevice(context, removed.entity);
                DeviceDurabilitySystem.SetLimit(context, dormant.entity, -1);
                added = AddPlaced(5).id;
            };
            DeviceScriptSystem.Tick(context);
            CollectionAssert.AreEqual(new[] { first.id, dormant.id }, calls);
            CollectionAssert.AreEqual(calls, poses);
            Assert.That(CampaignStateUtility.FindDevice(context, removed.id, out _), Is.False);

            calls.Clear(); poses.Clear();
            context.DeviceScripts.Bind(dormant.id, resource.CreateScript("local unused = 0"));
            context.DeviceScripts.Bind(noTick.id, resource.CreateScript(tick));
            DeviceScriptSystem.Tick(context);
            CollectionAssert.AreEqual(new[] { first.id, noTick.id, added }, calls);
            CollectionAssert.AreEqual(calls, poses);

            calls.Clear(); poses.Clear();
            context.DeviceScripts.Get(noTick.id, definition.Id).Dispose();
            DeviceScriptSystem.Tick(context);
            CollectionAssert.AreEqual(new[] { first.id, added }, calls);
            CollectionAssert.AreEqual(calls, poses);

            uint expected = seed;
            for (int i = 0; i < 7; i++) MarbleRules.NextRandom(ref expected);
            Assert.That(context.Round.RandomState, Is.EqualTo(expected));

            (int id, Unity.Entities.Entity entity) AddPlaced(int index)
            {
                var entity = CampaignStateUtility.CreateSingleDevice(context, definition,
                    new OwnedDeviceData { Placed = true, X = index * 3 });
                var device = context.Manager.GetComponentData<OwnedDeviceData>(entity);
                Assert.That(DevicePlacementSystem.TrySetPhysicsPlacement(context, device.InstanceId, definition, device), Is.True);
                return (device.InstanceId, entity);
            }
        }

        [Test]
        public void BallUpdateKeepsMarblesCreatedInACallbackForTheNextPass()
        {
            var balance = GameBalanceLoader.Load();
            foreach (var device in balance.Devices) device.StartingCount = 0;
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            simulation.StartSession(physics);
            var context = simulation.Context;
            context.DeviceScripts.CreateScript = resource => resource.CreateScript(@"
function OnRoundStart(api)
    OnBallUpdate = function(ball) ball.Motion:TrySetVelocity(ball.Motion.Velocity) end
end");
            var definition = CampaignStateUtility.Device(context, 9001);
            CampaignStateUtility.CreateDevice(context, definition, 0);
            Assert.That(simulation.PlaceDevice(context.Campaign.NextDeviceId, 4, 0), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            Step(simulation, physics);
            var spawn = AttributeRuntime.Prepare(context, 0);
            Assert.That(ContentSpawnSystem.Create(context, spawn, Vector3.one, Quaternion.identity, Vector3.zero, out _), Is.True);
            var original = physics.Last;
            var calls = new List<MarbleKey>();
            MarbleKey added = default;
            physics.BallVelocity = key =>
            {
                calls.Add(key);
                if (added.Sequence != 0) return;
                Assert.That(ContentSpawnSystem.Create(context, spawn, Vector3.right * 2, Quaternion.identity, Vector3.zero, out _), Is.True);
                added = physics.Last;
            };

            Step(simulation, physics);
            Assert.That(added.Sequence, Is.GreaterThan(original.Sequence));
            CollectionAssert.AreEqual(new[] { original }, calls);

            calls.Clear();
            Step(simulation, physics);
            CollectionAssert.AreEqual(new[] { original, added }, calls);
        }

        [Test]
        public void RejectedPhysicsUpdateKeepsInventoryPlacementAndPose()
        {
            using var simulation = new MarbleSimulation(GameBalanceLoader.Load());
            var physics = new PhysicsStub();
            simulation.StartSession(physics);
            var context = simulation.Context;
            var definition = CampaignStateUtility.Device(context, 9001);
            CampaignStateUtility.CreateDevice(context, definition, definition.InstallPrice);
            int id = context.Campaign.NextDeviceId;
            Assert.That(physics.TryGetDevicePose(id, out _), Is.False);
            Assert.That(simulation.PlaceDevice(id, 0, 1), Is.True);
            int revision = simulation.Session.LayoutRevision;
            physics.RejectDevicePlacement = true;
            Assert.That(simulation.PlaceDevice(id, 2, 3, angle: 45), Is.False);
            Assert.That(simulation.RotateDevice(id, 45), Is.False);
            Assert.That(simulation.Session.LayoutRevision, Is.EqualTo(revision));
            var device = simulation.GetOwnedDevices().Single(item => item.InstanceId == id);
            Assert.That((device.X, device.Z, device.Angle), Is.EqualTo((0f, 1f, 0f)));
            Assert.That(physics.TryGetDevicePose(id, out var pose), Is.True);
            Assert.That(pose.Position, Is.EqualTo(Vector3.forward));
        }

        [Test]
        public void SelectedDevicePacksUseTheSameWalletAndCompleteSafelyDuringProduction()
        {
            var balance = GameBalanceLoader.Load();
            var source = GameDaysLoader.Load(balance);
            var pair = balance.Devices.Single(device => device.Id == 9039);
            var ids = new[] { pair.Id };
            var loadout = new DailyLoadoutDefinition(ids, ids, Array.Empty<uint>(), 1, 1,
                LoadoutSelectionMode.AutoSelectAvailable, null);
            var day = source.Days[0].WithSetup(null, null, pair.InstallPrice, loadout, skipMorningPrep: true);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, source.WithDays(day), physics);
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.Production));
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(pair.InstallPrice));
            CampaignWalletSystem.Set(simulation.Context, GameCurrency.BiomassScrap, pair.InstallPrice - 1);
            Assert.That(simulation.TryInstallDevice(pair.Id, -4, 0, .15f, 0, out _), Is.False);
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            CampaignWalletSystem.Set(simulation.Context, GameCurrency.BiomassScrap, pair.InstallPrice);
            int capacity = simulation.Context.Balance.Campaign.MaxOwnedDevices;
            simulation.Context.Balance.Campaign.MaxOwnedDevices = 1;
            Assert.That(simulation.TryInstallDevice(pair.Id, -4, 0, .15f, 0, out _), Is.False);
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(pair.InstallPrice));
            simulation.Context.Balance.Campaign.MaxOwnedDevices = capacity;
            physics.RejectDevicePlacement = true;
            int revision = simulation.Session.LayoutRevision;
            Assert.That(simulation.TryInstallDevice(pair.Id, -4, 0, .15f, 0, out _), Is.False);
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(pair.InstallPrice));
            Assert.That(simulation.Session.LayoutRevision, Is.EqualTo(revision));

            physics.RejectDevicePlacement = false;
            Assert.That(simulation.TryInstallDevice(pair.Id, -4, 0, .15f, 0, out int first), Is.True);
            Assert.That(simulation.GetOwnedDevices().Count(device => device.Placed), Is.EqualTo(1));
            Assert.That(simulation.Session.BiomassScrapBalance, Is.Zero);
            Assert.That(simulation.GetDailyPegs().Single().InstallPrice, Is.Zero);
            Assert.That(simulation.BeginRound(), Is.True);
            Assert.That(simulation.TryInstallDevice(pair.Id, -4, 0, .15f, 0, out _), Is.False);
            Assert.That(simulation.TryInstallDevice(pair.Id, 4, 0, .15f, 0, out int second), Is.True);
            Assert.That(second, Is.Not.EqualTo(first));
            var installed = simulation.GetOwnedDevices();
            Assert.That(installed, Has.Length.EqualTo(2));
            Assert.That(installed.All(device => device.Placed && device.PairId > 0 && device.PairId == installed[0].PairId), Is.True);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.Zero);

            var context = simulation.Context;
            Assert.That(CampaignStateUtility.FindDevice(context, first, out var firstEntity), Is.True);
            Assert.That(CampaignStateUtility.FindDevice(context, second, out var secondEntity), Is.True);
            DeviceDurabilitySystem.SetLimit(context, firstEntity, 1);
            DeviceDurabilitySystem.SetLimit(context, secondEntity, 1);
            Assert.That(DeviceDurabilitySystem.TryUse(context, first), Is.True);
            Assert.That(DeviceDurabilitySystem.TryUse(context, second), Is.True);
            Assert.That(DeviceDurabilitySystem.KeepActive(context, secondEntity, .1f), Is.True);
            var broken = new List<DeviceBrokenEvent>();
            DeviceDurabilitySystem.RemoveExhausted(context, broken);
            Assert.That(simulation.GetOwnedDevices(), Has.Length.EqualTo(2));
            Assert.That(broken, Is.Empty);
            var round = context.Round;
            round.Time += 1;
            context.Round = round;
            DeviceDurabilitySystem.RemoveExhausted(context, broken);
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(broken, Has.Count.EqualTo(1), "the paired installation is removed as one group");
        }

        [Test]
        public void SequenceLoadsInOrderAndEmptyResourcePreservesLegacySession()
        {
            var balance = GameBalance.Default();
            var definition = GameDaysLoader.Parse(Json(Second + "," + First), balance);
            Assert.That(definition.IsConfigured, Is.True);
            Assert.That(definition.Days[0].DayId, Is.EqualTo("fixture-first"));
            Assert.That(definition.Days[1].DayId, Is.EqualTo("fixture-second"));
            Assert.That(definition.Days[1].TargetScore, Is.EqualTo(SecondTarget));
            Assert.That(definition.Days[1].ClearCompanyScripReward, Is.EqualTo(45));
            Assert.Throws<NotSupportedException>(() => ((IList<DayDefinition>)definition.Days)[0] = null);

            var empty = GameDaysLoader.Parse(Json(string.Empty), balance);
            Assert.That(empty.IsConfigured, Is.False);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            simulation.StartSession(physics);
            Assert.That(simulation.BeginRound(), Is.True);
            int round = simulation.Snapshot.RoundId;
            Assert.That(simulation.TryStartDayCampaign(empty, physics, out var error), Is.False);
            StringAssert.Contains("unconfigured", error);
            Assert.That(simulation.Day.Status, Is.EqualTo(DayCampaignStatus.NotStarted));
            Assert.That(simulation.Snapshot.RoundId, Is.EqualTo(round));
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Playing));
        }

        [Test]
        public void ChapterOneUsesFullOrderedSupplyOnTheExistingBoard()
        {
            var definition = GameDaysLoader.Load(GameBalanceLoader.Load());
            Assert.That(definition.Days.Select(day => day.Order), Is.EqualTo(Enumerable.Range(1, 7)));
            foreach (var day in definition.Days)
            {
                Assert.That(day.BoardLayoutFile, Is.EqualTo("Day0.json"));
                Assert.That(day.BoardLayout.Zones, Has.Count.EqualTo(1));
                Assert.That(day.MarbleSupplyCount, Is.EqualTo(day.MarbleSupply.Sum(entry => entry.Count)));
                Assert.That(day.BloodProgression.InitialBlood, Is.EqualTo(100));
                Assert.That(day.BloodProgression.Stages, Is.Empty);
                var supply = MarbleSupplyDefinition.Prepare(day);
                Assert.That(supply, Has.Length.EqualTo(day.MarbleSupplyCount));
                Assert.That(supply.Select(marble => marble.BaseValue), Is.All.Not.Null);
                Assert.That(day.ProductionFeatures.HasFlag(ProductionFeature.Rush), Is.EqualTo(day.DayId != "day0"));
                Assert.That(supply.Any(marble => marble.Shell.TypeId == "rush"), Is.False);
                Assert.That(day.DailyLoadout.Shop, Is.Null);
            }
            var first = definition.Days[0];
            Assert.That(first.DailyLoadout.RequiredPegIds, Is.EquivalentTo(new uint[] { 9033, 9034 }));
            Assert.That(first.SuccessRequirements.Select(rule => (rule.DeviceId, rule.Benefit, rule.MinimumCount)),
                Is.EquivalentTo(new[] { (9033u, DeviceBenefit.BiomassScrapCredited, 1), (9034u, DeviceBenefit.MarbleValueIncreased, 1) }));
            Assert.That(definition.Days.Skip(1).All(day => day.SuccessRequirements.Count == 0), Is.True);
        }

        [Test]
        public void PermissionCatalogUsesContentOrderAndStableDayReferences()
        {
            var balance = GameBalanceLoader.Load();
            string json = Resources.Load<TextAsset>("GameDays").text;
            Array.Reverse(balance.Devices);
            var definition = GameDaysLoader.Parse(json, balance);
            using var simulation = new MarbleSimulation(balance);
            Start(simulation, definition, new PhysicsStub());
            var catalog = simulation.GetDevicePermissionCatalog();
            Assert.That(catalog.Select(entry => entry.DeviceId), Is.EqualTo(balance.Devices.Select(device => device.Id)));
            Assert.That(catalog.Where(entry => entry.Status == DevicePermissionStatus.Unlocked).Select(entry => entry.DeviceId),
                Is.EquivalentTo(new uint[] { 9033, 9034 }));
            Assert.That(catalog.Single(entry => entry.DeviceId == 9040).ConditionDayId, Is.EqualTo("day0"));
            var copy = catalog.Single(entry => entry.DeviceId == 9018);
            Assert.That(copy.Status, Is.EqualTo(DevicePermissionStatus.CompanyScrip));
            Assert.That(copy.ConditionDayId, Is.EqualTo("day1"));
            Assert.That(copy.PurchaseDayReached, Is.False);
            Assert.That(copy.CompanyScripPrice, Is.EqualTo(2));
            Assert.That(catalog.Single(entry => entry.DeviceId == 9039).CompanyScripPrice, Is.EqualTo(3));
            Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(json.Replace("\"clearDayId\": \"day0\"",
                "\"clearDayId\": \"unknown\""), balance));
            Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(json.Replace("\"earliestDayId\": \"day1\"",
                "\"earliestDayId\": \"unknown\""), balance));
        }

        [TestCase(2, 9035u)]
        [TestCase(3, 9037u)]
        public void MixedStockUsesOnlySuccessfulLaunchesAndRestoresItsOrderOnRetry(int dayIndex, uint device)
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var definition = GameDaysLoader.Load(balance);
            var store = SeedChapterMorning(definition, dayIndex);
            var physics = new PhysicsStub { RejectSpawnNumber = 1 };
            using var simulation = new MarbleSimulation(balance);
            Assert.That(simulation.TryStartDayCampaign(definition, physics, out var error, 17,
                retry => retry.CheckpointState + 29, store), Is.True, error);
            var selected = balance.Devices.Single(item => item.Id == device);
            Assert.That(simulation.CurrentDayDefinition.InitialBiomassScrap, Is.GreaterThanOrEqualTo(selected.InstallPrice));
            var expected = simulation.CurrentDayDefinition.MarbleSupply.SelectMany(entry => Enumerable.Repeat(entry, entry.Count)).ToArray();

            RunAttempt(rejectFirstSpawn: true);
            Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
            RunAttempt(rejectFirstSpawn: false);

            void RunAttempt(bool rejectFirstSpawn)
            {
                Assert.That(simulation.Day.DayId, Is.EqualTo(definition.Days[dayIndex].DayId));
                if (!simulation.LoadoutConfirmed) ConfirmLoadout(simulation, device);
                else
                {
                    long version = simulation.Day.Version;
                    Assert.That(simulation.Day.MorningPrepRemaining, Is.Zero);
                    Assert.That(simulation.TryCompleteWakeUp(version, out var resumeError), Is.True, resumeError);
                }
                Assert.That(simulation.TryInstallDevice(device, 0, 0, .1f, 0, out _), Is.True);
                var installed = simulation.GetOwnedDevices().Single();
                Assert.That(installed.PurchasePrice, Is.EqualTo(selected.InstallPrice));
                Assert.That(installed.RemainingDurability, Is.EqualTo(selected.Durability));
                Assert.That(simulation.BeginRound(), Is.True);
                if (rejectFirstSpawn)
                {
                    simulation.FireOnce();
                    Step(simulation, physics);
                    Assert.That(simulation.Session.OriginalMarblesLaunched, Is.Zero);
                    Assert.That(simulation.Snapshot.BloodSpent, Is.Zero);
                }
                for (int i = 0; i < expected.Length; i++)
                {
                    var supplied = expected[i];
                    Assert.That(simulation.Snapshot.NextMarbleBaseValue, Is.EqualTo(supplied.BaseValue));
                    simulation.FireOnce();
                    Step(simulation, physics);
                    Assert.That(simulation.Session.OriginalMarblesLaunched, Is.EqualTo(i + 1));
                    Assert.That(simulation.TryGetMarble(physics.Last, out var marble), Is.True);
                    Assert.That(marble.TypeId, Is.EqualTo(supplied.TypeId));
                    Assert.That(marble.RemainingShell, Is.EqualTo(supplied.InitialShell));
                    Assert.That(marble.PassiveBounceScale, Is.EqualTo(supplied.PassiveBounceScale).Within(.0001f));
                    Assert.That(marble.BaseScore, Is.EqualTo(supplied.BaseValue));
                    Step(simulation, physics, SupplyScore(physics.Last, 0));
                }
                DrainRushDrops(simulation, physics);
                Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
            }
        }

        [TestCase(1, 9035u)]
        [TestCase(2, 9037u)]
        [TestCase(2, 9041u)]
        [TestCase(3, 9038u)]
        [TestCase(4, 9036u)]
        public void FixedPermissionUsesTheConfiguredClearAndPersists(int clearIndex, uint device)
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var definition = GameDaysLoader.Load(balance);
            var store = SeedChapterMorning(definition, clearIndex);
            var physics = new PhysicsStub();
            long balanceBefore;
            using (var simulation = new MarbleSimulation(balance))
            {
                StartSavedChapter(simulation, definition, physics, store);
                Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == device).Status,
                    Is.EqualTo(DevicePermissionStatus.DayClear));
                balanceBefore = simulation.Session.CompanyScripBalance;
                ConfirmLoadout(simulation, simulation.CurrentDayDefinition.Production.UsesTrainingStock
                    ? Array.Empty<uint>() : new[] { 9034u });
                Assert.That(simulation.BeginRound(), Is.True);
                for (int i = 0; i < 100; i++)
                {
                    simulation.FireOnce();
                    Step(simulation, physics);
                    Step(simulation, physics, SupplyScore(physics.Last, 10));
                }
                DrainRushDrops(simulation, physics);
                Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.DaySettlement));
                Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == device).Status,
                    Is.EqualTo(DevicePermissionStatus.Unlocked));
            }

            using var resumed = new MarbleSimulation(balance);
            StartSavedChapter(resumed, definition, new PhysicsStub(), store);
            Assert.That(resumed.Day.DayId, Is.EqualTo(definition.Days[clearIndex + 1].DayId));
            Assert.That(resumed.Session.CompanyScripBalance, Is.EqualTo(balanceBefore + definition.Days[clearIndex].ClearCompanyScripReward));
            Assert.That(resumed.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == device).Status,
                Is.EqualTo(DevicePermissionStatus.Unlocked));
        }

        [TestCase("normal", 0, "0.5", "count")]
        [TestCase("undefined", 2, "0.5", "typeId")]
        [TestCase("normal", 2, "-1", "baseValue")]
        [TestCase("normal", 2, "10001", "baseValue")]
        public void MarbleSupplyRejectsInvalidTypesCountsAndValues(string typeId, int count, string value, string field)
        {
            string json = $@"{{""schemaVersion"":2,""sequenceId"":""invalid-supply"",
                ""defaultInitialBlood"":2,
                ""days"":[{{""dayId"":""first"",""order"":1,""targetScore"":1,
                    ""marbleSupply"":[{{""typeId"":""{typeId}"",""count"":{count},""baseValue"":{value}}}]}}]}}";
            StringAssert.Contains(field, Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(json, GameBalanceLoader.Load())).Message);
        }

        [Test]
        public void HardShellPointsComeFromTheSameMaterialTypesAndItsPackageImports()
        {
            string json = Resources.Load<TextAsset>("GameDays").text.Replace(
                "\"typeId\": \"clotted\", \"count\": 25, \"baseValue\": 1",
                "\"typeId\": \"hardened\", \"count\": 25, \"baseValue\": 1");
            var definition = GameDaysLoader.Parse(json, GameBalanceLoader.Load());
            Assert.That(definition.Days[2].MarbleSupply.Single(entry => entry.TypeId == "hardened").InitialShell, Is.EqualTo(6));
            foreach (string id in new[] { "clotted", "hardened" })
            {
                var asset = MarbleAppearanceResource.Load(id);
                Assert.That(asset.Prefab.TryGetComponent<MarbleShellView>(out var view) && view.IsConfigured, Is.True);
                Assert.That(asset.LuaSource, Does.Contain("OnShellBroken"));
            }
        }

        [Test]
        public void CorruptedSupplyAndFilterImportWithTheirConfiguredValues()
        {
            var balance = GameBalanceLoader.Load();
            var config = GameDaysLoader.Load(balance);
            var corrupted = config.Days[3].MarbleSupply.First(entry => entry.TypeId == "corrupted");
            Assert.That((corrupted.InitialShell, corrupted.PassiveBounceScale, corrupted.ExtraDeviceDurabilityCost), Is.EqualTo((0, 1f, 1)));
            var appearance = MarbleAppearanceResource.Load(corrupted.TypeId);
            Assert.That(appearance.Prefab.TryGetComponent<MarbleShellView>(out var surface) && surface.IsConfigured, Is.True);
            Assert.That(appearance.Prefab.GetComponentInChildren<Renderer>().sharedMaterial.GetColor("_InclusionColor").a, Is.Positive);
            Assert.That(MarbleGaugeAppearance.For(corrupted.TypeId).Icon, Is.Not.Null);
            var filter = DeviceResourceCatalog.Current.Get(9041);
            Assert.That(filter.Definition.SourceId, Is.EqualTo("filter"));
            Assert.That((filter.Definition.InstallPrice, filter.Definition.Durability, filter.Definition.Value, filter.Definition.Strength),
                Is.EqualTo((8L, 20, 1d, 1f)));
            Assert.That(filter.Icon, Is.Not.Null);
            var feedback = filter.Prefab.transform.Find("PurificationFeedback");
            Assert.That(feedback.gameObject.activeSelf, Is.False);
            Assert.That(feedback.GetComponent<MeshRenderer>().sharedMaterial, Is.Not.Null);
            Assert.That(balance.Devices.Where(device => device.Id == 9037 || device.Id == 9038)
                .Select(device => (device.Id, device.InstallPrice, device.Durability)), Is.EqualTo(new[] { (9037u, 12L, 30), (9038u, 12L, 25) }));
            string json = Resources.Load<TextAsset>("GameDays").text;
            var changed = GameDaysLoader.Parse(json.Replace("\"extraDeviceDurabilityCost\": 1", "\"extraDeviceDurabilityCost\": 3"), balance);
            Assert.That(MarbleSupplyDefinition.Prepare(changed.Days[3]).First(marble => marble.Shell.TypeId == "corrupted")
                .Shell.ExtraDeviceDurabilityCost, Is.EqualTo(3));
            foreach (string invalidCost in new[] { "-1", "1.5", "10001" })
            {
                var invalid = json.Replace("\"extraDeviceDurabilityCost\": 1", "\"extraDeviceDurabilityCost\": " + invalidCost);
                Assert.That(Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(invalid, balance)).Message,
                    Does.Contain("extraDeviceDurabilityCost"));
            }
        }

        [TestCase(2, 9035u)]
        [TestCase(3, 9037u)]
        [TestCase(3, 9041u)]
        [TestCase(4, 9038u)]
        [TestCase(5, 9036u)]
        public void PhaseTwoSaveKeepsItsClearAndReceivesTheNewFixedPermission(int completed, uint device)
        {
            var balance = GameBalanceLoader.Load();
            var definition = GameDaysLoader.Load(balance);
            var store = SeedChapterMorning(definition, completed, phaseTwoPermissions: true);
            byte[] original = File.ReadAllBytes(store.FilePath);
            using var simulation = new MarbleSimulation(balance);
            StartSavedChapter(simulation, definition, new PhysicsStub(), store);
            Assert.That(simulation.Day.CompletedDays, Is.EqualTo(completed));
            Assert.That(simulation.Session.CompanyScripBalance,
                Is.EqualTo(definition.Days.Take(completed).Sum(day => day.ClearCompanyScripReward)));
            Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == device).Status,
                Is.EqualTo(DevicePermissionStatus.Unlocked));
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(original));
        }

        private static ChapterSaveStore SeedChapterMorning(DayCampaignDefinition definition, int completed,
            bool phaseTwoPermissions = false)
        {
            string directory = Environment.GetEnvironmentVariable("MARBLES_PHASE3_REPORTS") ??
                System.IO.Path.Combine(Application.dataPath, "..", ".utmp", "chapter1-phase3");
            var store = new ChapterSaveStore(System.IO.Path.Combine(directory, "fixtures", Guid.NewGuid().ToString("N"), "chapter.json"));
            var save = new ChapterSaveData
            {
                sequenceId = definition.SequenceId, dayId = definition.Days[0].DayId,
                runSeed = 17, randomState = 17
            };
            for (int i = 0; i < completed; i++)
            {
                var day = definition.Days[i];
                var next = save.WithClear(day, definition.Days[i + 1], 17,
                    definition.DeviceUnlocks.Entries.Where(unlock => unlock.Method == DeviceUnlockMethod.DayClear &&
                        unlock.DayId == day.DayId && (!phaseTwoPermissions || unlock.DeviceId == 9040)).Select(unlock => unlock.DeviceId));
                Assert.That(store.TryCommit(save, next, out var error), Is.True, error);
                save = next;
            }
            return store;
        }

        [Test]
        public void ChapterPurchasesAndClearsRetryFailedWritesAndSurviveProductionFailure()
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var definition = GameDaysLoader.Load(balance);
            // Reserve enough for the second purchase after the configured Day0 reward.
            long reward = definition.Days[0].ClearCompanyScripReward;
            long reserve = 2 - reward;
            var days = definition.Days.ToArray();
            var purchaseDay = days[1];
            days[1] = purchaseDay.WithSetup(purchaseDay.BoardLayoutFile, purchaseDay.BoardLayout, 23,
                purchaseDay.DailyLoadout, purchaseDay.SkipMorningPrep);
            definition = new DayCampaignDefinition(definition.SchemaVersion, definition.SequenceId,
                3 + reserve, days, definition.CampaignRules.ToArray(), definition.DeviceUnlocks, definition.MarbleTypes);
            var store = NewChapterSaveStore();
            var physics = new PhysicsStub();
            uint clearRandom;
            using (var simulation = new MarbleSimulation(balance))
            {
                StartSavedChapter(simulation, definition, physics, store);
                var day = simulation.Day;
                Assert.That(simulation.TryOpenShop(day.Version), Is.True);
                Assert.That(simulation.TryBuyDevicePermission(day.Version, 9018, out string error), Is.False);
                Assert.That(error, Does.Contain("尚未开放"));
                Assert.That(simulation.TryBuyDevicePermission(day.Version, 9040, out error), Is.False);
                Assert.That(error, Does.Contain("通关后"));
                Assert.That(simulation.TryBuyDevicePermission(day.Version, 9000, out error), Is.True, error);
                Assert.That(simulation.Day.RandomState, Is.EqualTo(day.RandomState));
                Assert.That(simulation.TryToggleLoadoutPeg(day.Version, 9000), Is.False, "both Day 1 slots are required");
                ConfirmAndStartProduction(simulation);
                byte[] beforeClear = File.ReadAllBytes(store.FilePath);
                Assert.That(simulation.TryInstallDevice(9033, 0, 0, .1f, 0, out int economy), Is.True);
                Assert.That(simulation.TryInstallDevice(9034, 2, 0, .1f, 0, out int value), Is.True);
                Assert.That(simulation.BeginRound(), Is.True);
                simulation.FireOnce();
                Step(simulation, physics);
                var ball = physics.Last;
                Step(simulation, physics, DeviceHit(ball, economy), DeviceHit(ball, value), SupplyScore(ball, 100));

                string blockedStage = store.FilePath + ".tmp";
                Directory.CreateDirectory(blockedStage);
                FinishSupply(simulation, physics);
                day = simulation.Day;
                Assert.That(day.Phase, Is.EqualTo(DayPhase.Production));
                Assert.That(day.Result, Is.EqualTo(DayResult.InProgress));
                Assert.That(day.CompletedDays, Is.Zero);
                Assert.That(day.SettledRounds, Is.Zero);
                Assert.That(simulation.Session.Phase, Is.EqualTo(RoundPhase.Draining));
                Assert.That(simulation.Snapshot.LastTransition, Is.EqualTo(RoundTransitionReason.SaveDeferred));
                Assert.That(simulation.Session.TotalScore, Is.Zero);
                Assert.That(simulation.Snapshot.ActiveMarbles, Is.Zero);
                Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(reserve));
                Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == 9040).Status,
                    Is.EqualTo(DevicePermissionStatus.DayClear));
                Assert.That(simulation.ChapterProgressSaveError, Does.Contain("写入失败"));
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(beforeClear));
                Assert.That(simulation.TryRetryChapterProgressSave(day.Version, out _), Is.False);
                Directory.Delete(blockedStage);

                Assert.That(simulation.TryRetryChapterProgressSave(day.Version, out error), Is.True, error);
                Assert.That(simulation.Snapshot.LastTransition, Is.EqualTo(RoundTransitionReason.ProgressSaved));
                clearRandom = simulation.Day.RandomState;
                Assert.That(clearRandom, Is.EqualTo(day.RandomState));
                Assert.That(simulation.TryRetryChapterProgressSave(day.Version, out _), Is.False);
                Assert.That(simulation.Day.SettledRounds, Is.EqualTo(1));
                Assert.That(simulation.Day.CompletedDays, Is.EqualTo(1));
                Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(2));
                Assert.That(simulation.Session.LastCompanyScripReward, Is.EqualTo(reward));
                Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == 9040).Status,
                    Is.EqualTo(DevicePermissionStatus.Unlocked));
                CompleteSettlement(simulation);
                Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(2));
                Assert.That(store.TryLoad(definition.SequenceId, out var clearSave, out error), Is.True, error);
                Assert.That(clearSave.dayId, Is.EqualTo("day1"), "the next morning is durable before resting");
                Assert.That(clearSave.clears.Select(clear => (clear.dayId, clear.companyScripAwarded)),
                    Is.EqualTo(new[] { ("day0", reward) }));
            }

            using (var simulation = new MarbleSimulation(balance))
            {
                StartSavedChapter(simulation, definition, physics, store, seed: 222);
                var day = simulation.Day;
                Assert.That(day.DayId, Is.EqualTo("day1"));
                Assert.That(day.Phase, Is.EqualTo(DayPhase.WakeUp));
                Assert.That(day.RunSeed, Is.EqualTo(17));
                Assert.That(day.RandomState, Is.EqualTo(clearRandom));
                Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(2));
                Assert.That(simulation.TryCompleteDaySettlement(day.Version, out _), Is.False);
                Assert.That(simulation.TryOpenShop(day.Version), Is.True);
                byte[] beforePurchase = File.ReadAllBytes(store.FilePath);
                Assert.That(simulation.TryBuyDevicePermission(day.Version, 9039, out string error), Is.False);
                Assert.That(error, Does.Contain("工票不足"));

                using (new FileStream(store.FilePath + ".lock", FileMode.Open, FileAccess.Write, FileShare.None))
                {
                    Assert.That(simulation.TryBuyDevicePermission(day.Version, 9018, out error), Is.False);
                    Assert.That(error, Does.Contain("写入失败"));
                    Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(2));
                    Assert.That(simulation.GetDailyPegs().Single(peg => peg.DefinitionId == 9018).Permitted, Is.False);
                    Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(beforePurchase));
                }

                Assert.That(simulation.TryBuyDevicePermission(day.Version, 9018, out error), Is.True, error);
                byte[] afterPurchase = File.ReadAllBytes(store.FilePath);
                Assert.That(simulation.TryBuyDevicePermission(day.Version, 9018, out error), Is.False);
                Assert.That(error, Does.Contain("已解锁"));
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(afterPurchase));
                Assert.That(simulation.Day.RandomState, Is.EqualTo(day.RandomState));
                Assert.That(simulation.GetOwnedDevices(), Is.Empty);
                Assert.That(simulation.TryToggleLoadoutPeg(day.Version, 9018), Is.True);
                ConfirmAndStartProduction(simulation);
                long scrap = simulation.Session.BiomassScrapBalance;
                Assert.That(simulation.TryInstallDevice(9018, 0, 0, .1f, 0, out _), Is.True);
                Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap - 23));
                Assert.That(simulation.Session.CompanyScripBalance, Is.Zero);
                Assert.That(simulation.BeginRound(), Is.True);
                FinishSupply(simulation, physics);
                Assert.That(simulation.Day.DayId, Is.EqualTo("day1"));
                Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
                Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
                Assert.That(simulation.GetOwnedDevices(), Is.Empty);
                Assert.That(simulation.GetDailyPegs().Single(peg => peg.DefinitionId == 9018).Selected, Is.True);
                Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap));
                Assert.That(simulation.Session.CompanyScripBalance, Is.Zero);
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(afterPurchase));
            }

            using var restored = new MarbleSimulation(balance);
            StartSavedChapter(restored, definition, new PhysicsStub(), store);
            Assert.That(restored.Day.DayId, Is.EqualTo("day1"));
            Assert.That(restored.Session.CompanyScripBalance, Is.Zero);
            Assert.That(restored.GetDailyPegs().Where(peg => peg.Permitted).Select(peg => peg.DefinitionId),
                Is.EquivalentTo(new uint[] { 9033, 9034, 9040, 9000, 9018 }));
            Assert.That(restored.DailyLoadout.SelectedCount, Is.Zero, "cross-start resumes before loadout selection");
        }

        [Test]
        public void ChapterFixedUnlockUsesStableDayIdAndRestoresFinalClearWithZeroReward()
        {
            const string json = @"{
                ""schemaVersion"": 3, ""sequenceId"": ""clear-fixture"",
                ""deviceUnlocks"": { ""defaultCompanyScripPrice"": 3, ""entries"": [
                    { ""deviceId"": 9033, ""method"": ""Initial"" },
                    { ""deviceId"": 9000, ""method"": ""DayClear"", ""clearDayId"": ""training-complete"" }
                ] },
                ""days"": [
                    { ""dayId"": ""training-complete"", ""order"": 40, ""targetScore"": 1,
                      ""initialBiomassScrap"": 0, ""clearCompanyScripReward"": 0, ""maxLoadoutTypeCount"": 1,
                      ""marbleSupply"": [{ ""typeId"": ""normal"", ""count"": 1 }],
                      ""requiredPegIds"": [9033], ""skipMorningPrep"": true },
                    { ""dayId"": ""training-start"", ""order"": 10, ""targetScore"": 1,
                      ""initialBiomassScrap"": 0, ""clearCompanyScripReward"": 1, ""maxLoadoutTypeCount"": 1,
                      ""marbleSupply"": [{ ""typeId"": ""normal"", ""count"": 1 }],
                      ""requiredPegIds"": [9033], ""skipMorningPrep"": true }
                ] }";
            var balance = GameBalanceLoader.Load();
            var definition = GameDaysLoader.Parse(json, balance);
            var store = NewChapterSaveStore();
            var physics = new PhysicsStub();
            ChapterSaveData beforeFinalClear;
            using (var simulation = new MarbleSimulation(balance))
            {
                StartSavedChapter(simulation, definition, physics, store);
                Assert.That(simulation.Day.DayId, Is.EqualTo("training-start"));
                ScoreSingleOriginal(simulation, physics);
                Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == 9000).Status,
                    Is.EqualTo(DevicePermissionStatus.DayClear));
                Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);
                Assert.That(simulation.Day.DayId, Is.EqualTo("training-complete"));
                Assert.That(store.TryLoad(definition.SequenceId, out beforeFinalClear, out string fixtureError), Is.True, fixtureError);
                ScoreSingleOriginal(simulation, physics);
                Assert.That(simulation.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == 9000).Status,
                    Is.EqualTo(DevicePermissionStatus.Unlocked));
                Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(1));
            }

            Assert.That(store.TryLoad(definition.SequenceId, out var saved, out string error), Is.True, error);
            Assert.That(saved.fixedDeviceIds, Is.EqualTo(new uint[] { 9000 }));
            Assert.That(saved.recoveryEntry, Is.EqualTo(ChapterSaveData.Completed));
            Assert.That(saved.clears.Select(clear => (clear.dayId, clear.companyScripAwarded)),
                Is.EqualTo(new[] { ("training-start", 1L), ("training-complete", 0L) }));
            Assert.That(store.TryCommit(beforeFinalClear, beforeFinalClear.WithPurchase(9018, 1), out error), Is.False,
                "stale revisions cannot replace the save");

            using var restored = new MarbleSimulation(balance);
            StartSavedChapter(restored, definition, new PhysicsStub(), store);
            Assert.That(restored.Day.Status, Is.EqualTo(DayCampaignStatus.Completed));
            Assert.That(restored.Day.DayId, Is.EqualTo("training-complete"));
            Assert.That(restored.Day.CompletedDays, Is.EqualTo(2));
            Assert.That(restored.Session.CompanyScripBalance, Is.EqualTo(1));
            Assert.That(restored.GetDevicePermissionCatalog().Single(entry => entry.DeviceId == 9000).Status,
                Is.EqualTo(DevicePermissionStatus.Unlocked));
            Assert.That(restored.TryCompleteDaySettlement(restored.Day.Version, out _), Is.False);
        }

        private static ChapterSaveStore NewChapterSaveStore() => new ChapterSaveStore(Path.Combine(
            Environment.GetEnvironmentVariable("MARBLES_PHASE3_REPORTS") ?? Path.Combine(Application.dataPath, "..", ".utmp", "chapter1-phase2"),
            "fixtures", Guid.NewGuid().ToString("N"), "chapter-campaign.json"));

        private static void StartSavedChapter(MarbleSimulation simulation, DayCampaignDefinition definition, PhysicsStub physics,
            ChapterSaveStore store, uint seed = 17) =>
            Assert.That(simulation.TryStartDayCampaign(definition, physics, out var error, seed, null, store), Is.True, error);

        private static void ConfirmAndStartProduction(MarbleSimulation simulation)
        {
            long version = simulation.Day.Version;
            Assert.That(simulation.TryConfirmLoadout(version), Is.True);
            Assert.That(simulation.TryCloseShop(version), Is.True);
            foreach (var objective in simulation.CurrentDayDefinition.MorningPrep)
                Assert.That(simulation.TryCompleteMorningPrep(objective.ObjectiveId, version), Is.True);
            Assert.That(simulation.TryCompleteWakeUp(version, out string error), Is.True, error);
        }

        private static void ScoreSingleOriginal(MarbleSimulation simulation, PhysicsStub physics)
        {
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.FireOnce();
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(SupplyScore(physics.Last, 1));
            simulation.AfterPhysics(physics);
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.DaySettlement));
        }

        [TestCase(9033u)]
        [TestCase(9034u)]
        public void DayOneRetriesWhenEitherTeachingBenefitDidNotActuallyChangeAnything(uint cappedDevice)
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var definition = GameDaysLoader.Load(balance);
            var first = definition.Days[0];
            var note = first.MorningPrep.Single();
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, definition, physics);

            long wake = simulation.Day.Version;
            Assert.That(simulation.TryCompleteWakeUp(wake, out _), Is.False);
            Assert.That(simulation.TryOpenShop(wake), Is.True);
            Assert.That(simulation.TryToggleLoadoutPeg(wake, 9033), Is.False, "required types are already selected");
            Assert.That(simulation.TryConfirmLoadout(wake), Is.True);
            Assert.That(simulation.TryCloseShop(wake), Is.True);
            Assert.That(simulation.TryCompleteWakeUp(wake, out _), Is.False, "the note still needs to be read");
            Assert.That(simulation.TryCompleteMorningPrep(note.ObjectiveId, wake - 1), Is.False);
            Assert.That(simulation.TryCompleteMorningPrep(note.ObjectiveId, wake), Is.True);
            Assert.That(simulation.TryCompleteWakeUp(wake, out _), Is.True);
            Assert.That(simulation.TryInstallDevice(9033, 0, 0, .1f, 0, out int economy), Is.True);
            Assert.That(simulation.TryInstallDevice(9034, 2, 0, .1f, 0, out int value), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);

            simulation.FireOnce();
            Step(simulation, physics);
            var ball = physics.Last;
            if (cappedDevice == 9033)
                CampaignWalletSystem.Set(simulation.Context, GameCurrency.BiomassScrap, CampaignWalletSystem.MaxBalance);
            Step(simulation, physics, DeviceHit(ball, economy));
            if (cappedDevice == 9034)
            {
                double cap = balance.Content.Definition(GameAttribute.BALL_BASE_VALUE).MaxValue;
                Assert.That(simulation.ApplyAttribute(ball, 123, GameAttribute.BALL_BASE_VALUE, AttributeOperation.Set, cap), Is.True);
            }
            Step(simulation, physics, DeviceHit(ball, value));
            var progress = simulation.Context.Manager.GetBuffer<DayBenefitProgress>(simulation.Context.RoundEntity);
            foreach (var item in progress)
                Assert.That(item.Count, Is.EqualTo(item.Requirement.DeviceId == cappedDevice ? 0 : 1));
            Step(simulation, physics, SupplyScore(ball, first.TargetScore));
            Assert.That(simulation.Session.RoundScore, Is.GreaterThanOrEqualTo(first.TargetScore));
            Assert.That(simulation.CashOut(), Is.False);
            FinishSupply(simulation, physics);

            Assert.That(simulation.Day.DayId, Is.EqualTo(first.DayId));
            Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
            Assert.That(simulation.Day.SettledRounds, Is.Zero);
            Assert.That(simulation.Session.RoundScore, Is.Zero);
            Assert.That(simulation.Session.OriginalMarblesLaunched, Is.Zero);
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(100));
            Assert.That(simulation.Snapshot.BloodSpent, Is.Zero);
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(simulation.LoadoutConfirmed, Is.True);
            Assert.That(simulation.Session.CompanyScripBalance, Is.Zero);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(first.InitialBiomassScrap));
            Assert.That(physics.LayoutChanges, Is.EqualTo(1), "retry keeps the generated geometry");
            foreach (var item in simulation.Context.Manager.GetBuffer<DayBenefitProgress>(simulation.Context.RoundEntity))
                Assert.That(item.Count, Is.Zero);
            Assert.That(simulation.Day.MorningPrepRemaining, Is.Zero);
            Assert.That(simulation.IsMorningPrepComplete(note.ObjectiveId), Is.True);
            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            Assert.That(simulation.TryInstallDevice(9033, 0, 0, .1f, 0, out economy), Is.True);
            Assert.That(simulation.TryInstallDevice(9034, 2, 0, .1f, 0, out value), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.FireOnce();
            Step(simulation, physics);
            ball = physics.Last;
            Step(simulation, physics, DeviceHit(ball, economy), DeviceHit(ball, value), SupplyScore(ball, first.TargetScore));
            FinishSupply(simulation, physics);

            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.DaySettlement));
            Assert.That(simulation.Day.SettledRounds, Is.EqualTo(1));
            Assert.That(simulation.Session.OriginalMarblesLaunched, Is.EqualTo(100));
            Assert.That(simulation.Snapshot.BloodSpent, Is.EqualTo(100));
            Assert.That(simulation.Session.BiomassScrapBalance, Is.Zero);
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(first.ClearCompanyScripReward));
            Assert.That(simulation.CashOut(), Is.False);
            Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(first.ClearCompanyScripReward));
            Assert.That(simulation.Day.DayId, Is.EqualTo("day1"));
            Assert.That(simulation.Session.TargetScore, Is.EqualTo(definition.Days[1].TargetScore));
            Assert.That(simulation.Session.OriginalMarblesLaunched, Is.Zero);
        }

        private static void FinishSupply(MarbleSimulation simulation, PhysicsStub physics)
        {
            int total = simulation.Session.MarbleSupplyCount;
            for (int launched = simulation.Session.OriginalMarblesLaunched; launched < total; launched++)
            {
                simulation.FireOnce();
                simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
                Assert.That(simulation.Session.OriginalMarblesLaunched, Is.EqualTo(launched + 1));
                simulation.EnqueueContact(SupplyScore(physics.Last, 0));
                simulation.AfterPhysics(physics);
            }
            DrainRushDrops(simulation, physics);
        }

        // This physics stub has no gravity or exit sensors. Let every automatic drop leave
        // without changing the production score targeted by the chapter fixture.
        private static void DrainRushDrops(MarbleSimulation simulation, PhysicsStub physics)
        {
            int steps = (int)Math.Ceiling(simulation.Rush.DurationSeconds / .01) + 2;
            while (simulation.Rush.CurrentState == RushState.Active || simulation.Snapshot.ActiveMarbles > 0)
            {
                Assert.That(steps--, Is.Positive, "RUSH did not finish draining");
                simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
                foreach (var key in simulation.Context.Marbles.Keys)
                {
                    Assert.That(simulation.TryGetMarble(key, out var drop) && drop.IsRushSource, Is.True);
                    simulation.EnqueueContact(new MarbleContact { Key = key, TargetId = 1, Kind = MarbleContactKind.Drain });
                }
                simulation.AfterPhysics(physics);
            }
        }

        private static MarbleContact SupplyScore(MarbleKey ball, long flatScore) => new MarbleContact
        {
            Key = ball, TargetId = 1, Kind = MarbleContactKind.Score, Multiplier = 1, FlatScore = flatScore
        };

        [TestCase(9018u, 2)]
        [TestCase(9015u, 3)]
        public void FullSupplyCommitsOnlySuccessfulOriginalsAndWaitsForTheLastChild(uint device, int remainingBalls)
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var definition = GameDaysLoader.Parse($@"{{
                ""schemaVersion"":3,""sequenceId"":""supply-test"",
                ""defaultBloodProgression"":{{""initialBlood"":4}},
                ""days"":[{{""dayId"":""first"",""order"":1,""targetScore"":10,""initialBiomassScrap"":100,
                    ""marbleSupply"":[{{""typeId"":""normal"",""count"":3}}],
                    ""clearCompanyScripReward"":2,""unlockedPegIds"":[{device}],""defaultPegIds"":[{device}],""maxLoadoutTypeCount"":1}}]
            }}", balance);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub { RejectSpawnNumber = 3 };
            Start(simulation, definition, physics);
            ConfirmLoadout(simulation, device);
            Assert.That(simulation.TryInstallDevice(device, 0, 0, .1f, 0, out int installed), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.SetFlow(1);
            Assert.That(simulation.ApplyGlobalAttribute(123, GameAttribute.BALL_SPAWN_COUNT, AttributeOperation.Set, 2), Is.True);
            Assert.That(simulation.QuoteShot(1).Cost, Is.EqualTo(1));
            Assert.That(simulation.QuoteShot(1).BaseValue, Is.EqualTo(simulation.QuoteShot(0).BaseValue));

            for (int launched = 0; launched < 2; launched++)
            {
                simulation.FireOnce();
                Step(simulation, physics);
                Assert.That(simulation.Snapshot.ActiveMarbles, Is.EqualTo(1));
                Step(simulation, physics, SupplyScore(physics.Last, 10));
            }
            Assert.That(simulation.Session.RoundScore, Is.GreaterThanOrEqualTo(definition.Days[0].TargetScore));
            Assert.That(simulation.Session.CanCashOut, Is.False);
            Assert.That(simulation.CashOut(), Is.False);
            simulation.EndFiring();
            Assert.That(simulation.Session.Phase, Is.EqualTo(RoundPhase.Playing));
            Assert.That(simulation.Day.SettledRounds, Is.Zero);

            simulation.FireOnce();
            Step(simulation, physics);
            Assert.That(simulation.Session.OriginalMarblesLaunched, Is.EqualTo(2), "the last failed spawn leaves the supply position unchanged");
            Assert.That(simulation.Snapshot.OriginalMarblesLaunched, Is.EqualTo(2));
            Assert.That(simulation.Snapshot.BloodSpent, Is.EqualTo(2));
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(2));
            Assert.That(simulation.Snapshot.ActiveMarbles, Is.Zero);
            Assert.That(simulation.Session.Phase, Is.EqualTo(RoundPhase.Playing));

            simulation.FireOnce();
            Step(simulation, physics);
            Assert.That(simulation.Session.OriginalMarblesLaunched, Is.EqualTo(3));
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(1), "the supply drains even with blood left over");
            Assert.That(simulation.Session.Phase, Is.EqualTo(RoundPhase.Draining));
            var parent = physics.Last;
            var hit = DeviceHit(parent, installed, impact: device == 9018);
            hit.IncomingVelocity = Vector3.right * 3;
            hit.Normal = Vector3.left;
            Step(simulation, physics, hit);
            Assert.That(simulation.Snapshot.ActiveMarbles, Is.EqualTo(remainingBalls));
            Assert.That(simulation.Snapshot.OriginalMarblesLaunched, Is.EqualTo(3), "derived marbles never move the supply gauge");
            Assert.That(simulation.Session.OriginalMarblesLaunched, Is.EqualTo(3));
            var child = physics.Last;
            Assert.That(child, Is.Not.EqualTo(parent));
            Step(simulation, physics, simulation.Context.Marbles.Keys.Where(key => !key.Equals(child))
                .Select(key => SupplyScore(key, 0)).ToArray());
            Assert.That(simulation.Context.Marbles.Keys, Is.EqualTo(new[] { child }));
            Assert.That(PlayerBloodSystem.Restore(simulation.Context, 1), Is.EqualTo(1));
            simulation.FireOnce();
            for (int i = 0; i < 30; i++) Step(simulation, physics);
            Assert.That(simulation.Session.Phase, Is.EqualTo(RoundPhase.Draining));
            Assert.That(simulation.Session.OriginalMarblesLaunched, Is.EqualTo(3));
            Assert.That(simulation.Day.SettledRounds, Is.Zero);
            Assert.That(simulation.Session.CompanyScripBalance, Is.Zero);

            long beforeLast = simulation.Session.RoundScore;
            if (device == 9018)
                Step(simulation, physics, SupplyScore(child, 7));
            else
            {
                physics.Remove(child);
                Step(simulation, physics);
            }
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.DaySettlement));
            Assert.That(simulation.Day.SettledRounds, Is.EqualTo(1));
            Assert.That(simulation.Session.RoundScore, Is.EqualTo(beforeLast + (device == 9018 ? 7 : 0)));
            Assert.That(simulation.Snapshot.ActiveMarbles, Is.Zero);
            Assert.That(simulation.Snapshot.BloodSpent, Is.EqualTo(3));
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(2));
            Assert.That(simulation.CashOut(), Is.False);
            simulation.PumpDayLifecycle();
            Assert.That(simulation.Day.SettledRounds, Is.EqualTo(1));
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(2));
        }

        [TestCase("[]", "at least one entry")]
        [TestCase("[{\"typeId\":\"normal\",\"count\":100}]", "one blood per original marble")]
        [TestCase("[{\"typeId\":\"normal\",\"count\":2147483647},{\"typeId\":\"normal\",\"count\":1}]", "supported total")]
        public void InvalidMarbleSupplyTotalsNameTheConfigurationField(string supply, string message)
        {
            var balance = GameBalanceLoader.Load();
            string json = $@"{{""schemaVersion"":2,""sequenceId"":""supply-test"",
                ""defaultInitialBlood"":99,
                ""days"":[{{""dayId"":""first"",""order"":1,""targetScore"":1,""marbleSupply"":{supply}}}]}}";
            Assert.That(Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(json, balance)).Message,
                Does.Contain("marbleSupply").And.Contain(message));
        }

        [Test]
        public void LegacyDaysSeparateSelectionInstallationAndPermissionPurchases()
        {
            var balance = GameBalanceLoader.Load();
            var definition = GameDaysLoader.Parse(@"{""schemaVersion"":3,""sequenceId"":""legacy-loadouts"",""days"":[
                {""dayId"":""day0"",""order"":1,""targetScore"":200,""initialBiomassScrap"":8,""clearCompanyScripReward"":2,
                 ""unlockedPegIds"":[9033,9034],""defaultPegIds"":[9033,9034],""maxLoadoutTypeCount"":2},
                {""dayId"":""day1"",""order"":2,""targetScore"":500,""initialBiomassScrap"":8,""clearCompanyScripReward"":4,
                 ""unlockedPegIds"":[9033,9034,9040,9018],""defaultPegIds"":[9033,9034,9040,9018],""maxLoadoutTypeCount"":3},
                {""dayId"":""day2"",""order"":3,""targetScore"":1000,""initialBiomassScrap"":8,""clearCompanyScripReward"":6,
                 ""unlockedPegIds"":[9033,9034,9040,9018],""defaultPegIds"":[9033],""maxLoadoutTypeCount"":3,
                 ""shopEnabled"":true,""shopDrawCost"":2,""shopOfferCount"":3,""shopSelectionLimit"":4}]}", balance);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, definition, physics);

            ConfirmLoadout(simulation, 9033, 9034);
            ScoreRound(simulation, physics, simulation.Session.TargetScore);
            Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);
            Assert.That(simulation.GetDailyPegs().Count(peg => peg.Permitted), Is.EqualTo(4));
            Assert.That(simulation.DailyLoadout.Capacity, Is.EqualTo(3));
            long version = simulation.Day.Version;
            Assert.That(simulation.TryOpenShop(version), Is.True);
            Assert.That(simulation.GetShopOffers(), Is.Empty);
            foreach (uint id in new uint[] { 9040, 9034, 9018 })
                Assert.That(simulation.TryToggleLoadoutPeg(version, id), Is.True);
            Assert.That(simulation.TryToggleLoadoutPeg(version, 9033), Is.False);
            Assert.That(simulation.TryToggleLoadoutPeg(version, 9034), Is.True);
            Assert.That(simulation.TryToggleLoadoutPeg(version, 9033), Is.True);
            FinishLoadout(simulation);
            Assert.That(simulation.TryInstallDevice(9034, 0, 0, .1f, 0, out _), Is.False);
            ScoreRound(simulation, physics, simulation.Session.TargetScore);
            Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);

            Assert.That(simulation.Day.DayId, Is.EqualTo("day2"));
            Assert.That(simulation.GetDailyPegs().Where(peg => peg.Permitted).Select(peg => peg.DefinitionId),
                Is.EqualTo(new uint[] { 9033 }));
            long startScrip = simulation.Session.CompanyScripBalance;
            long startScrap = simulation.Session.BiomassScrapBalance;
            uint expectedRandom = simulation.Day.RandomState;
            version = simulation.Day.Version;
            Assert.That(simulation.TryOpenShop(version), Is.True);
            var offers = simulation.GetShopOffers();
            Assert.That(offers.Select(offer => offer.DefinitionId), Is.EquivalentTo(new uint[] { 9034, 9040, 9018 }));
            foreach (var _ in offers) MarbleRules.NextRandom(ref expectedRandom);
            Assert.That(simulation.Day.RandomState, Is.EqualTo(expectedRandom));
            uint acquired = offers[0].DefinitionId;
            Assert.That(simulation.TryToggleLoadoutPeg(version, acquired), Is.False);
            Assert.That(simulation.BuyOffer(0, offers[1].DefinitionId), Is.False, "stale card cannot draw a replacement");
            Assert.That(simulation.BuyOffer(0, acquired), Is.True);
            Assert.That(simulation.BuyOffer(0, acquired), Is.False);
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(simulation.DailyLoadout.SelectedCount, Is.Zero);
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(startScrip - offers[0].Price));
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(startScrap));
            Assert.That(simulation.TryToggleLoadoutPeg(version, acquired), Is.True);
            Assert.That(simulation.TryToggleLoadoutPeg(version, 9033), Is.True);
            FinishLoadout(simulation);
            Assert.That(simulation.BeginRound(), Is.True);
            Assert.That(simulation.TryInstallDevice(9033, 0, 0, .15f, 0, out int first), Is.True);
            Assert.That(simulation.TryInstallDevice(9033, 0, 0, .15f, 0, out _), Is.False);
            Assert.That(simulation.TryInstallDevice(9033, 2, 0, .15f, 0, out int second), Is.True);
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(simulation.TryInstallDevice(offers[1].DefinitionId, 4, 0, .15f, 0, out _), Is.False);
            long economyPrice = balance.Devices.Single(device => device.Id == 9033).InstallPrice;
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(startScrap - 2 * economyPrice));
            var player = simulation.Context.Player;
            player.Blood = 0;
            simulation.Context.Player = player;
            Step(simulation, physics);

            Assert.That(simulation.Day.DayId, Is.EqualTo("day2"));
            Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(startScrap));
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(startScrip - offers[0].Price));
            Assert.That(simulation.DailyLoadout.SelectedCount, Is.EqualTo(2));
            Assert.That(simulation.DailyLoadout.Confirmed, Is.True);
            Assert.That(simulation.TryOpenShop(simulation.Day.Version), Is.True);
            Assert.That(simulation.Day.RandomState, Is.EqualTo(expectedRandom));
            var reopened = simulation.GetShopOffers();
            Assert.That(reopened.Select(offer => offer.DefinitionId), Is.EqualTo(offers.Select(offer => offer.DefinitionId)));
            Assert.That(reopened[0].Sold && reopened[0].Selected, Is.True);
            Assert.That(simulation.BuyOffer(0), Is.False);
            Assert.That(simulation.RefreshShop(), Is.False);
            FinishLoadout(simulation);
            ScoreRound(simulation, physics, simulation.Session.TargetScore);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.Zero);
            Assert.That(simulation.Session.CompanyScripBalance,
                Is.EqualTo(startScrip - offers[0].Price + definition.Days[2].ClearCompanyScripReward));
            Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);
            Assert.That(simulation.Day.Status, Is.EqualTo(DayCampaignStatus.Completed));
        }

        [TestCase(PegPermissionScope.CampaignPermanent)]
        [TestCase(PegPermissionScope.DayOnly)]
        [TestCase(PegPermissionScope.RunOnly)]
        public void ConfiguredPermissionScopeAndPaidRefreshHaveIndependentLifetimes(PegPermissionScope scope)
        {
            var balance = GameBalanceLoader.Load();
            string json = @"{""schemaVersion"":3,""sequenceId"":""permissions"",""startingCompanyScrip"":8,""days"":[
                {""dayId"":""first"",""order"":1,""targetScore"":20,""unlockedPegIds"":[9033,9034,9040,9018],
                ""defaultPegIds"":[9033],""requiredPegIds"":[9033],""maxLoadoutTypeCount"":3,
                ""initialBiomassScrap"":4,""clearCompanyScripReward"":0,""shopEnabled"":true,""shopDrawCost"":2,
                ""shopRefreshCost"":1,""shopOfferCount"":2,""shopGuaranteedPegIds"":[9018],""shopSelectionLimit"":2,
                ""pegPermissionScope"":""" + scope + @"""},
                {""dayId"":""next"",""order"":2,""targetScore"":20,""unlockedPegIds"":[9033,9018],
                ""defaultPegIds"":[9033],""maxLoadoutTypeCount"":2,""initialBiomassScrap"":3,""clearCompanyScripReward"":0}]}";
            var definition = GameDaysLoader.Parse(json, balance);
            foreach (var invalid in new[]
            {
                json.Replace("\"shopDrawCost\":2", "\"shopDrawCost\":-2"),
                json.Replace("\"shopDrawCost\":2", "\"shopDrawCost\":2,\"shopCurrencyType\":\"BiomassScrap\""),
                json.Replace("\"shopGuaranteedPegIds\":[9018]", "\"shopGuaranteedPegIds\":[9018,9018]"),
                json.Replace("\"requiredPegIds\":[9033]", "\"requiredPegIds\":[9034]")
            })
                Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(invalid, balance));
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, definition, physics);
            Assert.That(simulation.TryOpenShop(simulation.Day.Version), Is.True);
            Assert.That(simulation.TryToggleLoadoutPeg(simulation.Day.Version, 9033), Is.False);
            Assert.That(simulation.GetShopOffers()[0].DefinitionId, Is.EqualTo(9018));
            Assert.That(simulation.BuyOffer(0), Is.True);
            Assert.That(simulation.RefreshShop(), Is.True);
            Assert.That(simulation.GetShopOffers().Select(offer => offer.DefinitionId).Distinct().Count(), Is.EqualTo(2));
            Assert.That(simulation.GetShopOffers().Any(offer => offer.DefinitionId == 9018), Is.False);
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(5));
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(4));
            FinishLoadout(simulation);
            ScoreRound(simulation, physics, simulation.Session.TargetScore);
            Assert.That(simulation.GetDailyPegs().Single(peg => peg.DefinitionId == 9018).Permitted,
                Is.EqualTo(scope != PegPermissionScope.RunOnly));
            Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);
            Assert.That(simulation.GetDailyPegs().Single(peg => peg.DefinitionId == 9018).Permitted,
                Is.EqualTo(scope == PegPermissionScope.CampaignPermanent));
        }

        private static void ConfirmLoadout(MarbleSimulation simulation, params uint[] types)
        {
            Assert.That(simulation.TryOpenShop(simulation.Day.Version), Is.True);
            foreach (uint id in types) Assert.That(simulation.TryToggleLoadoutPeg(simulation.Day.Version, id), Is.True);
            FinishLoadout(simulation);
        }

        private static void FinishLoadout(MarbleSimulation simulation)
        {
            long version = simulation.Day.Version;
            Assert.That(simulation.TryConfirmLoadout(version), Is.True);
            Assert.That(simulation.TryCloseShop(version), Is.True);
            foreach (var note in simulation.CurrentDayDefinition.MorningPrep)
                Assert.That(simulation.TryCompleteMorningPrep(note.ObjectiveId, version), Is.True);
            Assert.That(simulation.TryCompleteWakeUp(version, out string error), Is.True, error);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void BloodValueIsFixedAtLaunchAndCopiedFromTheCurrentParent(int copies)
        {
            const uint copyId = 9018;
            var balance = GameBalanceLoader.Load();
            balance.Marble.MinInvestment = 1;
            balance.Marble.MaxFireIntervalSeconds = .005f;
            balance.Content.Definition(GameAttribute.BLOOD_COST).DefaultValue = 1;
            var definition = GameDaysLoader.Parse($@"{{
                ""schemaVersion"":3,""sequenceId"":""blood-pegs"",
                ""defaultInitialBlood"":100,
                ""days"":[{{
                    ""dayId"":""first"",""order"":1,""targetScore"":20,
                    ""unlockedPegIds"":[9033,{copyId}],""defaultPegIds"":[9033,{copyId}],
                    ""maxLoadoutTypeCount"":2,""initialBiomassScrap"":30,""clearCompanyScripReward"":0,
                    ""marbleSupply"":[
                        {{""typeId"":""normal"",""count"":30,""baseValue"":0.5}},
                        {{""typeId"":""normal"",""count"":30,""baseValue"":1}},
                        {{""typeId"":""normal"",""count"":39,""baseValue"":2}},
                        {{""typeId"":""normal"",""count"":1,""baseValue"":0}}
                    ]
                }}]
            }}", balance);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, definition, physics);
            ConfirmLoadout(simulation, 9033, copyId);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.SetFlow(0);
            simulation.Context.DeviceScripts.CreateScript = resource => resource.Definition.Id == copyId
                ? resource.CreateScript(CopyCurrentBallScript(copies))
                : resource.CreateScript();
            Assert.That(simulation.TryInstallDevice(9033, -1, 0, .1f, 0, out int economy), Is.True);
            Assert.That(simulation.TryInstallDevice(copyId, 1, 0, .1f, 0, out int copier), Is.True);

            var first = Launch(.5);
            for (int shot = 2; shot <= 30; shot++) Launch(.5);
            for (int shot = 31; shot <= 60; shot++) Launch(1);
            var later = Launch(2);
            double Value(MarbleKey ball) => simulation.GetMarbleAttribute(ball, GameAttribute.BALL_BASE_VALUE);
            Assert.That(Value(first), Is.EqualTo(.5), "later launches preserve the first ball's value");

            long scrap = simulation.Session.BiomassScrapBalance;
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(DeviceHit(first, economy));
            simulation.EnqueueContact(DeviceHit(later, economy));
            simulation.AfterPhysics(physics);
            Assert.That(Value(first), Is.EqualTo(.25));
            Assert.That(Value(later), Is.EqualTo(1));
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap + 2));

            var knownBalls = new HashSet<MarbleKey>(simulation.Context.Marbles.Keys);
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(DeviceHit(first, copier));
            simulation.AfterPhysics(physics);
            var children = simulation.Context.Marbles.Keys.Where(ball => !knownBalls.Contains(ball)).ToArray();
            Assert.That(children, Has.Length.EqualTo(copies));
            Assert.That(children.Select(Value), Is.All.EqualTo(.25));
            Assert.That(simulation.Snapshot.BloodSpent, Is.EqualTo(61));
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(39));

            for (int shot = 62; shot <= 99; shot++) Launch(2);
            Launch(0);
            Assert.That(simulation.Snapshot.BloodSpent, Is.EqualTo(100));
            Assert.That(simulation.Snapshot.Blood, Is.Zero);

            MarbleKey Launch(double expected)
            {
                var preview = simulation.Snapshot;
                Assert.That(preview.NextMarbleBaseValue, Is.EqualTo(expected));
                simulation.FireOnce();
                Step(simulation, physics);
                Assert.That(simulation.Snapshot.BloodSpent, Is.EqualTo(preview.BloodSpent + 1));
                Assert.That(simulation.GetMarbleAttribute(physics.Last, GameAttribute.BALL_BASE_VALUE), Is.EqualTo(expected));
                return physics.Last;
            }
        }

        [Test]
        public void BloodProgressionUsesCommittedCostAndResetsAcrossAttemptsAndDays()
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MinInvestment = 1;
            balance.Marble.MaxInvestment = 2;
            balance.Marble.MaxFireIntervalSeconds = .005f;
            balance.Content.Definition(GameAttribute.BLOOD_COST).DefaultValue = 1;
            balance.Content.Definition(GameAttribute.BALL_SPAWN_COUNT).DefaultValue = 2;
            var definition = GameDaysLoader.Parse(@"{
                ""schemaVersion"":2,""sequenceId"":""blood-lifecycle"",""defaultProductionFeatures"":[""Rush""],
                ""defaultBloodProgression"":{""initialBlood"":20,""stages"":[
                    {""spentBlood"":0,""baseValue"":0.5},
                    {""spentBlood"":3,""baseValue"":1},
                    {""spentBlood"":6,""baseValue"":2}
                ]},
                ""days"":[
                    {""dayId"":""first"",""order"":1,""targetScore"":20,""clearCompanyScripReward"":0},
                    {""dayId"":""second"",""order"":2,""targetScore"":20,""clearCompanyScripReward"":0,
                     ""bloodProgression"":{""initialBlood"":45,""stages"":[{""spentBlood"":0,""baseValue"":0.75}]}}
                ]
            }", balance);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub { RejectSpawnNumber = 2 };
            Start(simulation, definition, physics);
            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.SetFlow(1);
            double flowMultiplier = Math.Pow(2, balance.Content.FlowValueExponent);

            simulation.FireOnce();
            Step(simulation, physics);
            Assert.That(simulation.Context.Marbles, Is.Empty);
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(20));
            Assert.That(simulation.Snapshot.BloodSpent, Is.Zero);
            Assert.That(simulation.Snapshot.NextMarbleBaseValue, Is.EqualTo(.5 * flowMultiplier).Within(1e-6));

            simulation.FireOnce();
            Step(simulation, physics);
            Assert.That(simulation.Context.Marbles, Has.Count.EqualTo(2));
            foreach (var ball in simulation.Context.Marbles.Keys)
                Assert.That(simulation.GetMarbleAttribute(ball, GameAttribute.BALL_BASE_VALUE), Is.EqualTo(.5 * flowMultiplier).Within(1e-6));
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(16));
            Assert.That(simulation.Snapshot.BloodSpent, Is.EqualTo(4));
            Assert.That(simulation.Snapshot.NextMarbleBaseValue, Is.EqualTo(flowMultiplier).Within(1e-6));

            var context = simulation.Context;
            Assert.That(PlayerBloodSystem.Restore(context, 9), Is.EqualTo(4));
            context.Rush.RecordScore(simulation.Rush.ScoreThreshold);
            simulation.FireOnce();
            Step(simulation, physics);
            Assert.That(context.Marbles, Has.Count.EqualTo(4));
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(16));
            Assert.That(simulation.Snapshot.BloodSpent, Is.EqualTo(8));
            Assert.That(simulation.Snapshot.NextMarbleBaseValue, Is.EqualTo(2 * flowMultiplier).Within(1e-6));

            context.RemoveAllMarbles();
            var player = context.Player;
            player.Blood = 0;
            context.Player = player;
            Step(simulation, physics);
            Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(20));
            Assert.That(simulation.Snapshot.BloodSpent, Is.Zero);
            Assert.That(simulation.Snapshot.NextMarbleBaseValue, Is.EqualTo(.5));

            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            simulation.ApplyGlobalAttribute(940, GameAttribute.BALL_SPAWN_COUNT, AttributeOperation.Set, 1);
            ScoreRound(simulation, physics, definition.Days[0].TargetScore);
            Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);
            Assert.That(simulation.Day.DayId, Is.EqualTo("second"));
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(45));
            Assert.That(simulation.Snapshot.BloodCapacity, Is.EqualTo(45));
            Assert.That(simulation.Snapshot.BloodSpent, Is.Zero);
            Assert.That(simulation.Snapshot.NextMarbleBaseValue, Is.EqualTo(.75));
        }

        [TestCase(@"""initialBlood"":0", "initialBlood")]
        [TestCase(@"""stages"":[{""spentBlood"":1,""baseValue"":0.5}]", "stages[0]")]
        [TestCase(@"""stages"":[{""spentBlood"":0,""baseValue"":1},{""spentBlood"":30,""baseValue"":0.5}]", "stages[1]")]
        public void InvalidBloodProgressionNamesTheInvalidField(string fields, string error)
        {
            string json = Json(First).Insert(1, "\"defaultBloodProgression\":{" + fields + "},");
            var exception = Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(json, GameBalanceLoader.Load()));
            StringAssert.Contains("defaultBloodProgression", exception.Message);
            StringAssert.Contains(error, exception.Message);
        }

        [TestCase(9033u)]
        [TestCase(9034u)]
        [TestCase(9040u)]
        public void DailyPegLuaAppliesTheLastUseBeforeBreaking(uint id)
        {
            var balance = GameBalanceLoader.Load();
            balance.Devices.Single(peg => peg.Id == id).Durability = 1;
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, SinglePegDay(id, balance), physics);
            ConfirmLoadout(simulation, id);
            Assert.That(simulation.BeginRound(), Is.True);
            Assert.That(simulation.TryInstallDevice(id, 0, 0, .1f, 0, out int installed), Is.True);
            var broken = new List<DeviceBrokenEvent>();
            simulation.DeviceBroken += broken.Add;
            long scrap = simulation.Session.BiomassScrapBalance;
            simulation.FireOnce();
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            var ball = physics.Last;
            double value = AttributeRuntime.Get(simulation.Context, simulation.Context.Marbles[ball], GameAttribute.BALL_BASE_VALUE);
            if (id != 9040) simulation.EnqueueContact(DeviceHit(ball, installed, impact: false));
            simulation.AfterPhysics(physics);
            Assert.That(broken, Is.Empty);
            Assert.That(simulation.GetOwnedDevices().Single().RemainingDurability, Is.EqualTo(1));

            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(DeviceHit(ball, installed));
            simulation.EnqueueContact(DeviceHit(ball, installed));
            simulation.AfterPhysics(physics);
            Assert.That(broken.Single().InstanceId, Is.EqualTo(installed));
            Assert.That(simulation.GetOwnedDevices(), Is.Empty);
            Assert.That(simulation.DailyLoadout.SelectedCount, Is.EqualTo(1));
            Assert.That(simulation.Session.CompanyScripBalance, Is.Zero);
            Assert.That(simulation.Session.BiomassScrapBalance, Is.EqualTo(scrap + (id == 9033 ? 1 : 0)));
            var context = simulation.Context;
            var parent = context.Marbles[ball];
            Assert.That(context.Marbles.Count, Is.EqualTo(1));
            double expectedValue = id == 9033 ? value / 2 : id == 9034 ? value + 3 : value;
            Assert.That(AttributeRuntime.Get(context, parent, GameAttribute.BALL_BASE_VALUE), Is.EqualTo(expectedValue).Within(1e-6));
            Assert.That(context.Manager.GetComponentData<MarbleScore>(parent).DeviceMultiplier.Value, Is.EqualTo(id == 9040 ? 1.5 : 1));
        }

        [TestCase(1.5d)]
        [TestCase(.5d)]
        public void FixedPinsAndInstalledPegsCompoundUntilSettlement(double factor)
        {
            const uint pegId = 9040;
            var balance = GameBalanceLoader.Load();
            var peg = balance.Devices.Single(device => device.Id == pegId);
            peg.ScoreMultiplier = factor;
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, SinglePegDay(pegId, balance, initialScrap: 20), physics);
            ConfirmLoadout(simulation, pegId);
            Assert.That(simulation.BeginRound(), Is.True);
            Assert.That(simulation.TryInstallDevice(pegId, 0, 0, .1f, 0, out int first), Is.True);
            Assert.That(simulation.TryInstallDevice(pegId, 2, 0, .1f, 0, out int second), Is.True);
            simulation.FireOnce();
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            var ball = physics.Last;
            var context = simulation.Context;
            var entity = context.Marbles[ball];
            double value = AttributeRuntime.Get(context, entity, GameAttribute.BALL_BASE_VALUE);
            var pin = new MarbleContact
            {
                Key = ball, TargetId = 42, Kind = MarbleContactKind.Multiplier, Multiplier = (float)factor, IsPin = true
            };

            simulation.EnqueueContact(pin);
            simulation.EnqueueContact(DeviceHit(ball, first));
            simulation.AfterPhysics(physics);
            Assert.That(context.Manager.GetComponentData<MarbleScore>(entity).ScoreMultiplier, Is.EqualTo(factor * factor));

            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(pin);
            simulation.EnqueueContact(DeviceHit(ball, first));
            simulation.EnqueueContact(DeviceHit(ball, second));
            simulation.AfterPhysics(physics);
            double product = factor * factor * factor;
            Assert.That(context.Manager.GetComponentData<MarbleScore>(entity).ScoreMultiplier, Is.EqualTo(product));
            Assert.That(simulation.GetOwnedDevices().Select(device => device.RemainingDurability), Is.All.EqualTo(peg.Durability - 1));

            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(new MarbleContact
            {
                Key = ball, TargetId = 10, Kind = MarbleContactKind.Score, Multiplier = 1
            });
            simulation.AfterPhysics(physics);
            Assert.That(context.Round.Score + context.Round.FractionalScore, Is.EqualTo(value * product).Within(1e-6));
        }

        [Test]
        public void ReciprocalFactorsRecoverTheProductBeyondDisplayAndFloatingPointLimits()
        {
            var score = new MarbleScore { BaseMultiplier = 1 };
            double large = Math.Pow(2, 900);
            score.MultiplyDeviceMultiplier(large);
            score.MultiplyDeviceMultiplier(large);
            Assert.That(score.ScoreMultiplier, Is.EqualTo(1000));
            score.MultiplyDeviceMultiplier(1 / large);
            score.MultiplyDeviceMultiplier(1 / large);
            Assert.That(score.ScoreMultiplier, Is.EqualTo(1));

            score.MultiplyDeviceMultiplier(1 / large);
            score.MultiplyDeviceMultiplier(1 / large);
            Assert.That(score.ScoreMultiplier, Is.Zero);
            score.MultiplyDeviceMultiplier(large);
            score.MultiplyDeviceMultiplier(large);
            Assert.That(score.ScoreMultiplier, Is.EqualTo(1));

            score.MultiplyDeviceMultiplier(0);
            score.MultiplyDeviceMultiplier(large);
            Assert.That(score.ScoreMultiplier, Is.Zero);
            Assert.That(score.SetDeviceMultiplier(1), Is.True);
            Assert.That(score.ScoreMultiplier, Is.EqualTo(1));
        }

        [Test]
        public void CopyBatchRollsBackTheFirstChildWhenTheSecondSpawnFails()
        {
            const uint copyId = 9018;
            var balance = GameBalanceLoader.Load();
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub { RejectSpawnNumber = 3 };
            Start(simulation, SinglePegDay(copyId, balance, initialScrap: 25), physics);
            ConfirmLoadout(simulation, copyId);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.Context.DeviceScripts.CreateScript = resource => resource.CreateScript(CopyCurrentBallScript(2));
            Assert.That(simulation.TryInstallDevice(copyId, 0, 0, .1f, 0, out int installed), Is.True);
            simulation.FireOnce();
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            var parent = physics.Last;
            simulation.EnqueueContact(DeviceHit(parent, installed));
            simulation.AfterPhysics(physics);
            Assert.That(simulation.Context.Marbles.Keys, Is.EqualTo(new[] { parent }));
            Assert.That(simulation.GetOwnedDevices().Single().RemainingDurability,
                Is.EqualTo(balance.Devices.Single(peg => peg.Id == copyId).Durability));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BrokenDeviceWaitsForItsExistingCompletion(bool hold)
        {
            const uint id = 9033;
            var balance = GameBalanceLoader.Load();
            balance.Devices.Single(peg => peg.Id == id).Durability = 1;
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, SinglePegDay(id, balance), physics);
            ConfirmLoadout(simulation, id);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.Context.DeviceScripts.CreateScript = resource => resource.CreateScript(hold ? @"
                function OnContact(api)
                    if api.Motion:TryHold(0.05) then api:TryUse() end
                end
                function OnHoldEnd(api)
                    api:SetCurrent('BALL_BASE_VALUE', 20)
                end" : @"
                function OnContact(api)
                    if api:TryUse() then api:TryKeepActive(0.05) end
                end");
            Assert.That(simulation.TryInstallDevice(id, 0, 0, .1f, 0, out int installed), Is.True);
            var broken = new List<DeviceBrokenEvent>();
            simulation.DeviceBroken += broken.Add;
            simulation.FireOnce();
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            var key = physics.Last;
            simulation.EnqueueContact(DeviceHit(key, installed));
            simulation.AfterPhysics(physics);
            Assert.That(simulation.GetOwnedDevices().Single().RemainingDurability, Is.Zero);
            Assert.That(simulation.GetOwnedDevices().Single().CompletingEffect, Is.True);
            Step(simulation, physics);
            Step(simulation, physics);
            Assert.That(broken, Is.Empty);
            for (int i = 0; i < 6; i++) Step(simulation, physics);
            Assert.That(broken.Single().InstanceId, Is.EqualTo(installed));
            var context = simulation.Context;
            Assert.That(context.Marbles.ContainsKey(key), Is.True);
            Assert.That(context.Manager.HasComponent<HeldMotion>(context.Marbles[key]), Is.False);
            if (hold)
                Assert.That(AttributeRuntime.Get(context, context.Marbles[key], GameAttribute.BALL_BASE_VALUE), Is.EqualTo(20));
        }

        private static DayCampaignDefinition SinglePegDay(uint id, GameBalance balance, int initialScrap = 10) => GameDaysLoader.Parse(
            "{\"schemaVersion\":3,\"sequenceId\":\"peg-test\",\"days\":[{\"dayId\":\"first\",\"order\":1,\"targetScore\":20," +
            $"\"unlockedPegIds\":[{id}],\"defaultPegIds\":[{id}]," +
            $"\"maxLoadoutTypeCount\":1,\"initialBiomassScrap\":{initialScrap}," +
            "\"clearCompanyScripReward\":0}]}", balance);

        private static string CopyCurrentBallScript(int count) => $@"
            function OnContact(api)
                local copy = api:CreateCopy({count})
                if not copy.CanCopy then return end
                local source = api.Motion.Source
                for i = 1, {count} do
                    local heading = source:Rotate(source.Down, (i - ({count} + 1) / 2) * 50)
                    if not copy:TryAddSpawn(source.Position + heading * 0.5, heading * 3) then return end
                end
                if copy:TryCommit() then api:TryUse() end
            end";

        private static MarbleContact DeviceHit(MarbleKey ball, int installed, bool impact = true)
        {
            var contact = MarbleContact.ForDevice(ball, installed, Vector3.zero);
            contact.HasImpact = impact;
            contact.IncomingVelocity = Vector3.down * 3;
            contact.Normal = Vector3.up;
            return contact;
        }

        [TestCase(0, 3)]
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        public void FixedPinAndTwoInstancesOfOneDefinitionKeepIndependentVisitLimits(int maximum, int accepted)
        {
            const uint definition = 9033;
            var balance = GameBalanceLoader.Load();
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, SinglePegDay(definition, balance), physics);
            ConfirmLoadout(simulation, definition);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.Context.DeviceScripts.CreateScript = resource => resource.CreateScript($@"
                function OnContact(api)
                    if api:Visit(0, {maximum}) then api:TryUse() end
                end");
            Assert.That(simulation.TryInstallDevice(definition, 0, 0, .1f, 0, out int first), Is.True);
            Assert.That(simulation.TryInstallDevice(definition, 2, 0, .1f, 0, out int second), Is.True);
            Assert.That(first, Is.EqualTo(1));
            Assert.That(second, Is.Not.EqualTo(first));
            int durability = balance.Devices.Single(peg => peg.Id == definition).Durability;

            simulation.FireOnce();
            for (int tick = 1; tick <= 3; tick++)
            {
                simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
                var ball = physics.Last;
                var pin = new MarbleContact
                {
                    Key = ball, Kind = MarbleContactKind.Pin, TargetId = 100001, Priority = 1, Multiplier = 1
                };
                var firstHit = DeviceHit(ball, first);
                Assert.That(firstHit.TargetId, Is.EqualTo(pin.TargetId));
                simulation.EnqueueContact(pin);
                simulation.EnqueueContact(pin);
                simulation.EnqueueContact(firstHit);
                simulation.EnqueueContact(firstHit);
                simulation.EnqueueContact(DeviceHit(ball, second));
                simulation.EnqueueContact(DeviceHit(ball, second));
                simulation.AfterPhysics(physics);

                int spent = Math.Min(tick, accepted);
                var devices = simulation.GetOwnedDevices();
                Assert.That(devices.Select(item => item.RemainingDurability),
                    Is.EqualTo(new[] { durability - spent, durability - spent }));
                var context = simulation.Context;
                var visits = context.Manager.GetBuffer<DeviceVisit>(context.Marbles[ball]);
                Assert.That(visits.Length, Is.EqualTo(3));
                Assert.That(visits[0].Key, Is.EqualTo(DeviceVisitKey.ForTarget(ContactTargetKey.FromContact(pin))));
                Assert.That(visits[0].Count, Is.EqualTo(tick));
                Assert.That(visits[1].Key, Is.EqualTo(DeviceVisitKey.ForDevice(first)));
                Assert.That(visits[2].Key, Is.EqualTo(DeviceVisitKey.ForDevice(second)));
                Assert.That(visits[1].Count, Is.EqualTo(spent));
                Assert.That(visits[2].Count, Is.EqualTo(spent));
            }
        }

        [Test]
        public void LuaVisitsSeparateNumericCustomKeysFromPairAndLinkAliases()
        {
            const uint portal = 9039;
            using var simulation = new MarbleSimulation(GameBalanceLoader.Load());
            var physics = new PhysicsStub();
            simulation.StartSession(physics);
            var context = simulation.Context;
            context.DeviceScripts.CreateScript = resource => resource.CreateScript(@"
                function OnContact(api)
                    local key = api.LinkKey
                    if key == 0 then key = -api.PairId end
                    if api:Visit(key, 1) then api:AddBase('BALL_BASE_VALUE', 1) end
                    if api:VisitShared(key, 1) then api:AddBase('BALL_BASE_VALUE', 2) end
                    if api:Visit(100001, 1) then api:AddBase('BALL_BASE_VALUE', 4) end
                end");
            var definition = CampaignStateUtility.Device(context, portal);
            CampaignStateUtility.CreateDevice(context, definition, definition.InstallPrice);
            var endpoints = simulation.GetOwnedDevices().Where(item => item.DefinitionId == portal).ToArray();
            int first = endpoints[0].InstanceId, second = endpoints[1].InstanceId;
            Assert.That(endpoints[0].PairId, Is.EqualTo(endpoints[1].PairId).And.GreaterThan(0));
            Assert.That(simulation.PlaceDevice(first, 0, 0), Is.True);
            Assert.That(simulation.PlaceDevice(second, 2, 0), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.FireOnce();
            Step(simulation, physics);
            var ball = physics.Last;
            double initial = simulation.GetMarbleAttribute(ball, GameAttribute.BALL_BASE_VALUE);

            var firstHit = DeviceHit(ball, first);
            var secondHit = DeviceHit(ball, second);
            var pin = new MarbleContact { Key = ball, Kind = MarbleContactKind.Pin, TargetId = 100001, Multiplier = 1, Priority = 1 };
            Step(simulation, physics, pin, firstHit);
            Assert.That(simulation.GetMarbleAttribute(ball, GameAttribute.BALL_BASE_VALUE), Is.EqualTo(initial + 7));
            Step(simulation, physics, secondHit);
            Assert.That(simulation.GetMarbleAttribute(ball, GameAttribute.BALL_BASE_VALUE), Is.EqualTo(initial + 7));

            firstHit.LinkKey = MarbleContact.LinkId(first, second);
            secondHit.LinkKey = MarbleContact.LinkId(second, first);
            Step(simulation, physics, firstHit, secondHit);
            Assert.That(simulation.GetMarbleAttribute(ball, GameAttribute.BALL_BASE_VALUE), Is.EqualTo(initial + 10));
            Step(simulation, physics, secondHit);
            Assert.That(simulation.GetMarbleAttribute(ball, GameAttribute.BALL_BASE_VALUE), Is.EqualTo(initial + 10));
        }

        [Test]
        public void OnlySettledScoresChargeRushAndFixedMultiplierSourcesStayIndependent()
        {
            const uint definition = 9033;
            using var simulation = new MarbleSimulation(GameBalanceLoader.Load());
            var physics = new PhysicsStub();
            simulation.StartSession(physics);
            var context = simulation.Context;
            context.DeviceScripts.CreateScript = resource =>
                resource.CreateScript("function OnContact(api) api:TryUse() end");
            var device = CampaignStateUtility.Device(context, definition);
            CampaignStateUtility.CreateDevice(context, device, device.InstallPrice);
            int instance = context.Campaign.NextDeviceId;
            Assert.That(simulation.PlaceDevice(instance, 0, 0), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            simulation.FireOnce();
            Step(simulation, physics);
            var ball = physics.Last;
            var entity = context.Marbles[ball];
            var pin = new MarbleContact { Key = ball, TargetId = instance, Kind = MarbleContactKind.Multiplier, IsPin = true, Multiplier = 2 };
            var zone = pin;
            zone.IsPin = false;
            zone.Multiplier = 3;
            var deviceHit = DeviceHit(ball, instance);

            Step(simulation, physics, pin, pin, zone, zone, deviceHit);
            Assert.That(context.Manager.GetComponentData<MarbleScore>(entity).DeviceMultiplier.Value, Is.EqualTo(6));
            Assert.That(simulation.Rush.CurrentScore, Is.Zero);
            Step(simulation, physics, pin, zone, deviceHit, deviceHit);
            Assert.That(context.Manager.GetComponentData<MarbleScore>(entity).DeviceMultiplier.Value, Is.EqualTo(6));
            Assert.That(simulation.Rush.CurrentScore, Is.Zero);
        }

        [Test]
        public void BoardLayoutJsonRoundTripsBothPinAndZoneTypesAndProjectsFromTopLeft()
        {
            var layout = BoardLayoutLoader.Parse(@"{
                ""schemaVersion"":1,
                ""pins"":[{""x"":0.43,""y"":0.43,""radius"":0.1},
                          {""x"":0.6,""y"":0.5,""radius"":0.1,""collisionOnly"":true,""scoreMultiplier"":2}],
                ""zones"":[{""type"":""Score"",""x"":0.5,""y"":0.96,""width"":8.3,""depth"":0.55}]}");
            var pins = new List<BoardLayoutPin>(layout.Pins);
            var zones = new List<BoardLayoutZone>(layout.Zones);
            Assert.That(pins[0].collisionOnly, Is.False);
            Assert.That(pins[0].scoreMultiplier, Is.EqualTo(2));
            Assert.That(pins[1].collisionOnly, Is.True);
            Assert.That(pins[1].scoreMultiplier, Is.EqualTo(1));
            zones.Add(new BoardLayoutZone
            {
                type = "RandomScore", x = .2f, y = .7f, width = .6f, depth = .8f, triggerHeight = .75f,
                multiplier = 2.5f, flatScore = 3, priority = -1, scoreStackEnabled = false
            });
            var saved = BoardLayoutLoader.Parse(BoardLayoutLoader.ToJson(pins, zones));
            Assert.That(saved.Pins, Is.EqualTo(pins));
            Assert.That(saved.Zones, Is.EqualTo(zones));
            Assert.That(saved.Zones[0].Kind, Is.EqualTo(MarbleContactKind.Score));
            Assert.That(saved.Zones[1].Kind, Is.EqualTo(MarbleContactKind.RandomScore));
            var projection = new BoardLayoutProjection(8, 6, 10);
            projection.Validate(saved);
            Assert.That(projection.ToSurfaceLocal(0, 0, 0), Is.EqualTo(new Vector3(4, 0, 3)));
            Assert.That(projection.ToSurfaceLocal(1, 1, 0), Is.EqualTo(new Vector3(-4, 0, -5)));
            var position = projection.ToNormalized(projection.ToPlane(.25f, .75f));
            Assert.That(position.x, Is.EqualTo(.25f).Within(.00001f));
            Assert.That(position.y, Is.EqualTo(.75f).Within(.00001f));

            var pin = pins[0];
            pin.x = 0;
            pins[0] = pin;
            var outside = BoardLayoutLoader.Parse(BoardLayoutLoader.ToJson(pins, zones));
            StringAssert.Contains("pins[0]", Assert.Throws<ArgumentException>(() => projection.Validate(outside)).Message);
        }

        [Test]
        public void DefaultDayProductionScoresTheWheelLaneDirectlyAndSkipsTheShop()
        {
            var balance = GameBalanceLoader.Load();
            var definition = GameDaysLoader.Parse(Json(Second.Replace(Features, "")), balance);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, definition, physics);
            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            Assert.That(simulation.HasProductionFeature(ProductionFeature.Shop), Is.False);
            Assert.That(simulation.HasProductionFeature(ProductionFeature.DevicePlacement), Is.False);
            Assert.That(simulation.HasProductionFeature(ProductionFeature.Rush), Is.False);
            Assert.That(simulation.HasProductionFeature(ProductionFeature.GamblingWheel), Is.False);
            Assert.That(simulation.PlaceDevice(1, 0, 0), Is.False);
            Assert.That(simulation.BeginRound(), Is.True);
            uint random = simulation.Day.RandomState;
            simulation.FireOnce();
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(new MarbleContact
            {
                Key = physics.Last, TargetId = 1, Kind = MarbleContactKind.RandomScore,
                FlatScore = definition.Days[0].TargetScore, Multiplier = 1
            });
            simulation.AfterPhysics(physics);
            Assert.That(simulation.TryDequeueScore(out var score), Is.True);
            Assert.That(score.IsPending, Is.False);
            Assert.That(simulation.GamblingWheel.BallCount, Is.Zero);
            Assert.That(simulation.GamblingWheel.DrawCount, Is.Zero);
            Assert.That(simulation.Rush.CurrentScore, Is.Zero);
            Assert.That(simulation.CashOut(), Is.True);
            Assert.That(simulation.Day.RandomState, Is.EqualTo(random));
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.DaySettlement));
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Won));
            Assert.That(simulation.GetShopOffers(), Is.Empty);
            Assert.That(simulation.BuyOffer(0), Is.False);
            Assert.That(simulation.RefreshShop(), Is.False);
            Assert.That(simulation.BeginRound(), Is.False);
        }

        [Test]
        public void InvalidContentNamesTheEntryAndReference()
        {
            var balance = GameBalance.Default();
            var behaviors = Recording((_, __) => { });
            string evt = Event("fixture-event", "WakeUpEntered", Handler("record", "ok"));
            string rule = FeatureRule("fixture-rule");
            behaviors.RegisterFeature("fixture-feature", raw => raw, _ => new FeatureProbe());
            ExpectInvalid(Json(First + "," + First), balance, behaviors, "duplicate ID 'fixture-first'");
            ExpectInvalid(Json(First + "," + Second.Replace("\"order\":2", "\"order\":1")), balance, behaviors, ".order conflicts");
            ExpectInvalid(Json(First, "[" + evt + "," + evt + "]"), balance, behaviors, "duplicate ID 'fixture-event'");
            ExpectInvalid(Json(First, rules: "[" + rule + "," + rule + "]"), balance, behaviors, "duplicate ID 'fixture-rule'");
            ExpectInvalid(Json(Refs(First, "eventIds", "missing")), balance, behaviors, "fixture-first').eventIds[0]: unknown reference 'missing'");
            ExpectInvalid(Json(Refs(First, "ruleIds", "missing")), balance, behaviors, "fixture-first').ruleIds[0]: unknown reference 'missing'");
            ExpectInvalid(Json(First.Replace("\"targetScore\":150,", "")), balance, behaviors, "invalid/missing targetScore");
            ExpectInvalid(Json(First.Replace("\"clearCompanyScripReward\":35", "\"clearCompanyScripReward\":-1")), balance, behaviors, "invalid/missing clearCompanyScripReward");
            ExpectInvalid(Json(First.Replace("\"clearCompanyScripReward\":35", "\"clearCompanyScripReward\":0.5")), balance, behaviors, "invalid/missing clearCompanyScripReward");
            ExpectInvalid(Json(First.Insert(First.Length - 1, ",\"boardLayout\":\"missing.json\"")),
                balance, behaviors, "boardLayout: Board layout 'missing.json' was not found");
            ExpectInvalid(Json(First.Insert(First.Length - 1, ",\"boardLayout\":\"../Day0.json\"")),
                balance, behaviors, "Invalid board layout file '../Day0.json'");
            ExpectInvalid(Json(First, "[" + evt.Replace("record", "missing") + "]"), balance, behaviors, "actions[0].type: unknown type 'missing'");
            ExpectInvalid(Json(First, rules: "[" + rule.Replace("fixture-feature", "missing") + "]"), balance, behaviors, "fixture-rule').type: unknown type 'missing'");
            ExpectInvalid(Json(First, "[" + evt.Replace("WakeUpEntered", "42") + "]"), balance, behaviors, ".trigger: unknown DayTrigger '42'");
            ExpectInvalid("{\"schemaVersion\":2,\"sequenceId\":\"fixture\"}", balance, behaviors, "invalid/missing days");
            ExpectInvalid(Json(First) + "garbage", balance, behaviors, "Invalid JSON");
            ExpectInvalid(Json(First).Replace("\"schemaVersion\":2", "\"schemaVersion\":2,\"schemaVersion\":2"), balance, behaviors, "Duplicate JSON field");
            ExpectInvalid(Json(First).Replace("\"schemaVersion\":2", "\"schemaVersion\":1"), balance, behaviors, "schemaVersion: expected 3 or 2");
            ExpectInvalid("this is not JSON", balance, behaviors, "GameDays.json");
            var contentBalance = GameBalanceLoader.Load();
            string attribute = AttributeRule("typed", "Day", "Add", 2);
            ExpectInvalid(Json(First, rules: "[" + attribute.Replace(",\"value\":2", "") + "]"),
                contentBalance, behaviors, "invalid/missing value");
            ExpectInvalid(Json(First, rules: "[" + attribute.Replace("\"value\":2", "\"value\":\"2\"") + "]"),
                contentBalance, behaviors, "invalid/missing value");
        }

        [Test]
        public void EachDayEndsAfterOneProductionRoundAndRejectsStaleCommands()
        {
            var balance = GameBalance.Default();
            var seen = new List<(DayTrigger trigger, string name)>();
            var behaviors = Recording((notice, value) => seen.Add((notice.Trigger, value)));
            string events = "[" + Event("round", "RoundSettled", Handler("record", "round"), policy: "EveryOccurrence") + "," +
                Event("once", "RoundSettled", Handler("record", "once")) + "," +
                Event("settlement", "DaySettlementEntered", Handler("record", "day")) + "," +
                Event("drain", "DrainingEntered", Handler("record", "drain"), policy: "EveryOccurrence") + "]";
            var definition = GameDaysLoader.Parse(Json(First + "," + Refs(Second, "eventIds", "round", "once", "settlement", "drain"), events),
                balance, behaviors);

            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, definition, physics);
            long firstWake = simulation.Day.Version;
            Assert.That(simulation.TryCompleteRest(firstWake, out _), Is.False);
            Assert.That(simulation.TryCompleteDaySettlement(firstWake, out _), Is.False);
            Assert.That(simulation.BeginRound(), Is.False);
            Assert.That(simulation.TryCompleteWakeUp(firstWake, out _), Is.True);
            Assert.That(simulation.TryCompleteWakeUp(firstWake, out var stale), Is.False);
            StringAssert.Contains("stale", stale);
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.Production));
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Build));
            Assert.Throws<InvalidOperationException>(() => simulation.StartSession(physics));
            ScoreRound(simulation, physics, FirstTarget);
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Won));
            Assert.That(simulation.Session.LastCompanyScripReward, Is.EqualTo(35));
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.DaySettlement));
            Assert.That(simulation.Day.CompletedDays, Is.Zero);
            Assert.That(simulation.Day.SettlementCommitted, Is.False);
            long firstRest = CompleteSettlement(simulation);
            Assert.That(simulation.TryCompleteRest(firstRest, out _), Is.True);
            Assert.That(simulation.Day.DayId, Is.EqualTo("fixture-second"));
            Assert.That(simulation.Day.CompletedDays, Is.EqualTo(1));
            Assert.That(simulation.TryCompleteRest(firstRest, out _), Is.False);

            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            Assert.That(simulation.Snapshot.TargetScore, Is.EqualTo(SecondTarget));
            ScoreRound(simulation, physics, SecondTarget);
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Won));
            Assert.That(simulation.Session.LastCompanyScripReward, Is.EqualTo(45));
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.DaySettlement));
            Assert.That(simulation.TryOpenShop(simulation.Day.Version), Is.False);
            Assert.That(simulation.Day.SettledRounds, Is.EqualTo(1));
            Assert.That(seen, Is.EqualTo(new[]
            {
                (DayTrigger.DrainingEntered, "drain"), (DayTrigger.RoundSettled, "once"),
                (DayTrigger.RoundSettled, "round"), (DayTrigger.DaySettlementEntered, "day")
            }));

            long secondRest = CompleteSettlement(simulation);
            Assert.That(simulation.TryCompleteRest(firstRest, out _), Is.False);
            Assert.That(simulation.TryCompleteRest(secondRest, out _), Is.True);
            Assert.That(simulation.Day.Status, Is.EqualTo(DayCampaignStatus.Completed));
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.Rest));
            Assert.That(simulation.Day.LastTransition, Is.EqualTo(DayTransitionReason.CampaignCompleted));
            Assert.That(simulation.Day.PhaseElapsedSeconds, Is.Zero);
            Assert.That(simulation.Day.DayIndex, Is.EqualTo(1));
            Assert.That(simulation.Day.CompletedDays, Is.EqualTo(2));
            Assert.That(simulation.TryCompleteRest(simulation.Day.Version, out _), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RetryRestoresOnlyCurrentDayWithSelectedSharedRandomPolicy(bool injectSeed)
        {
            var balance = GameBalance.Default();
            var lifecycle = new List<DayTrigger>();
            var behaviors = Recording((notice, _) => lifecycle.Add(notice.Trigger));
            var triggers = new[] { "WakeUpEntered", "ProductionFailed", "ProductionExited", "DayRetried", "DaySettlementEntered", "RestEntered" };
            var definitions = Array.ConvertAll(triggers, trigger => Event(trigger, trigger, Handler("record", trigger)));
            var config = GameDaysLoader.Parse(Json(First + "," + Refs(Second, "eventIds", triggers),
                "[" + string.Join(",", definitions) + "]"), balance, behaviors);
            var physics = new PhysicsStub();
            DayRetryRandomContext? selected = null;
            DayRetryRandomPolicy policy = null;
            if (injectSeed) policy = context => { selected = context; return 83u; };
            using var simulation = new MarbleSimulation(balance);
            Start(simulation, config, physics, policy);
            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            ScoreRound(simulation, physics, FirstTarget);
            Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);
            var baseline = simulation.Day;
            long scrip = simulation.Session.CompanyScripBalance;
            Assert.That(simulation.TryCompleteWakeUp(baseline.Version, out _), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            var round = simulation.Context.Round;
            MarbleRules.NextRandom(ref round.RandomState);
            simulation.Context.Round = round;
            var player = simulation.Context.Player;
            player.Blood = 0;
            simulation.Context.Player = player;
            Step(simulation, physics);

            var day = simulation.Day;
            Assert.That(day.DayId, Is.EqualTo(baseline.DayId));
            Assert.That(day.CompletedDays, Is.EqualTo(1));
            Assert.That(day.Attempt, Is.EqualTo(2));
            Assert.That(day.Phase, Is.EqualTo(DayPhase.WakeUp));
            Assert.That(day.PreviousPhase, Is.EqualTo(DayPhase.Production));
            Assert.That(day.LastTransition, Is.EqualTo(DayTransitionReason.ProductionFailed));
            Assert.That(day.Result, Is.EqualTo(DayResult.Pending));
            Assert.That(day.SettledRounds, Is.Zero);
            Assert.That(day.RandomState, Is.EqualTo(injectSeed ? 83u : baseline.RandomState));
            Assert.That(day.AttemptStartRandomState, Is.EqualTo(day.RandomState));
            Assert.That(simulation.Session.CompanyScripBalance, Is.EqualTo(scrip));
            Assert.That(simulation.Snapshot.RoundId, Is.GreaterThan(round.RoundId));
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Build));
            Assert.That(simulation.Snapshot.Blood, Is.EqualTo(balance.Marble.BloodCapacity));
            Assert.That(lifecycle, Is.EqualTo(new[]
            {
                DayTrigger.WakeUpEntered, DayTrigger.ProductionFailed, DayTrigger.ProductionExited, DayTrigger.DayRetried, DayTrigger.WakeUpEntered
            }));
            if (injectSeed)
            {
                Assert.That(selected.Value.CheckpointState, Is.EqualTo(baseline.RandomState));
                Assert.That(selected.Value.FailedAttempt.Result, Is.EqualTo(DayResult.Failed));
                Assert.That(selected.Value.FailedAttempt.RandomState, Is.EqualTo(round.RandomState));
            }
        }

        [Test]
        public void CheckpointRebuildsDeviceReferencesAndRestoresItsBuffers()
        {
            var balance = GameBalanceLoader.Load();
            foreach (var device in balance.Devices) device.StartingCount = 0;
            Array.Find(balance.Devices, device => device.PurchaseQuantity == 1 && device.PlacementRadius > 0).StartingCount = 2;
            var definition = GameDaysLoader.Parse(Json(First + "," + Second), balance);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            Start(simulation, definition, physics);
            var context = simulation.Context;
            var inventory = simulation.GetOwnedDevices();
            int id = inventory[0].InstanceId;
            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            Assert.That(simulation.PlaceDevice(id, 2, 3, clearance: 0), Is.True);
            Assert.That(simulation.PlaceDevice(inventory[1].InstanceId, -2, -3, clearance: 0), Is.True);
            Assert.That(CampaignStateUtility.FindDevice(context, id, out var original), Is.True);
            ulong stableId = context.Manager.GetComponentData<StableIdentity>(original).StableId;
            DeviceInstanceState.Set(context, original, "fixture", 42);
            DeviceDurabilitySystem.SetLimit(context, original, 7);
            Assert.That(simulation.ApplyDeviceAttribute(id, 3, GameAttribute.MACHINE_MULT, AttributeOperation.Set, 10), Is.True);
            Assert.That(simulation.ApplyGlobalAttribute(4, GameAttribute.GLOBAL_MULT, AttributeOperation.Add, 1), Is.True);
            ScoreRound(simulation, physics, FirstTarget);
            int firstProductionRoundOfNextDay = context.Round.RoundId + 2;
            DeviceRoundState.Write(context, original, firstProductionRoundOfNextDay,
                new Dictionary<string, double> { { "fixture-upcoming", 27 } });
            context.DeviceScripts.SetStatus(id, firstProductionRoundOfNextDay, "fixture status");
            Assert.That(simulation.TryCompleteRest(CompleteSettlement(simulation), out _), Is.True);
            Assert.That(simulation.GetOwnedDevices(), Has.Length.EqualTo(2));
            Assert.That(Array.TrueForAll(simulation.GetOwnedDevices(), device => !device.Placed), Is.True);
            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            DeviceDurabilitySystem.SetLimit(context, original, 1);
            Assert.That(simulation.SellDevice(id), Is.True);
            Assert.That(simulation.ApplyGlobalAttribute(4, GameAttribute.GLOBAL_MULT, AttributeOperation.Add, 8), Is.True);
            Assert.That(simulation.BeginRound(), Is.True);
            var player = context.Player;
            player.Blood = 0;
            context.Player = player;
            Step(simulation, physics);

            Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
            Assert.That(context.Manager.Exists(original), Is.False);
            Assert.That(CampaignStateUtility.FindDevice(context, id, out var rebuilt), Is.True);
            Assert.That(context.Manager.GetComponentData<StableIdentity>(rebuilt).StableId, Is.EqualTo(stableId));
            Assert.That(context.Manager.GetComponentData<Owner>(rebuilt).Player, Is.EqualTo(context.PlayerEntity));
            Assert.That(context.Manager.GetComponentData<OnBoard>(rebuilt).Board, Is.EqualTo(context.BoardEntity));
            Assert.That(context.Manager.GetComponentData<DefinitionRef>(rebuilt).DefinitionId,
                Is.EqualTo(context.Manager.GetComponentData<OwnedDeviceData>(rebuilt).DefinitionId));
            Assert.That(DeviceInstanceState.Get(context, rebuilt, "fixture"), Is.EqualTo(42));
            Assert.That(DeviceRoundState.Get(context, rebuilt, "fixture-upcoming"), Is.EqualTo(27));
            Assert.That(context.DeviceScripts.Status(id, DeviceRoundState.Round(context)), Is.EqualTo("fixture status"));
            Assert.That(simulation.GetOwnedDevices()[0].Durability, Is.EqualTo(7));
            Assert.That(simulation.GetOwnedDevices()[0].Placed, Is.False);
            Assert.That(AttributeRuntime.Device(context, rebuilt, GameAttribute.MACHINE_MULT), Is.EqualTo(10));
            Assert.That(simulation.GetGlobalAttribute(GameAttribute.GLOBAL_MULT), Is.EqualTo(2));
        }

        [Test]
        public void DuplicateNotificationsAndConditionsDoNotDuplicateActions()
        {
            var calls = new List<string>();
            int conditionCalls = 0;
            var behaviors = Recording((_, name) => calls.Add(name));
            behaviors.RegisterCondition("after-first", raw => raw, (notice, _) => { conditionCalls++; return notice.Occurrence > 1; });
            string events = "[" + Event("every", "BuildEntered", Handler("record", "every"), policy: "EveryOccurrence") + "," +
                Event("once", "BuildEntered", Handler("record", "once"), condition: Handler("after-first", "")) + "]";
            var balance = GameBalance.Default();
            var definition = GameDaysLoader.Parse(Json(Refs(First, "eventIds", "once", "every"), events), balance, behaviors);
            using var simulation = new MarbleSimulation(balance);
            using var rules = new DayRuleSystem(simulation.Context);
            using var runner = new DayEventSystem(simulation.Context, rules);
            runner.SetDay(definition.Days[0]);
            for (long occurrence = 1; occurrence <= 3; occurrence++)
            {
                var notice = new DayLifecycleNotice(default, DayTrigger.BuildEntered, occurrence, RoundPhase.Build, 1);
                runner.Publish(notice);
                runner.Publish(notice);
                Assert.That(runner.Drain(), Is.True);
                runner.Publish(notice);
                Assert.That(runner.Drain(), Is.True);
            }
            Assert.That(calls, Is.EqualTo(new[] { "every", "every", "once", "every" }));
            Assert.That(conditionCalls, Is.EqualTo(2));
        }

        [Test]
        public void AsyncActionsPreserveOrderAndBlockPhaseExitUntilComplete()
        {
            var calls = new List<string>();
            var wait = new TaskCompletionSource<bool>();
            var behaviors = Recording((_, name) => calls.Add(name));
            behaviors.RegisterAction("wait", raw => raw, (_, name, __) => { calls.Add(name); return wait.Task; });
            string events = "[" +
                Event("high", "WakeUpEntered", Handler("record", "first") + "," + Handler("wait", "pending") + "," + Handler("record", "third"), 4) + "," +
                Event("low", "WakeUpEntered", Handler("record", "fourth")) + "," +
                Event("exit", "WakeUpExited", Handler("record", "exit")) + "]";
            var balance = GameBalance.Default();
            var config = GameDaysLoader.Parse(Json(Refs(First, "eventIds", "exit", "low", "high"), events), balance, behaviors);
            using var simulation = new MarbleSimulation(balance);
            Start(simulation, config, new PhysicsStub());
            long version = simulation.Day.Version;
            Assert.That(calls, Is.EqualTo(new[] { "first", "pending" }));
            Assert.That(simulation.Day.LifecyclePending, Is.True);
            Assert.That(simulation.TryCompleteWakeUp(version, out var busy), Is.False);
            StringAssert.Contains("still processing", busy);
            wait.SetResult(true);
            simulation.PumpDayLifecycle();
            Assert.That(simulation.TryCompleteWakeUp(version, out _), Is.True);
            Assert.That(simulation.TryCompleteWakeUp(version, out _), Is.False);
            Assert.That(calls, Is.EqualTo(new[] { "first", "pending", "third", "fourth", "exit" }));
        }

        [Test]
        public void FailedActionAbortsOnlyItsEventAndDisposalCancelsPendingAction()
        {
            var calls = new List<string>();
            CancellationToken cancellation = default;
            DayActionContext pending = null;
            var wait = new TaskCompletionSource<bool>();
            var behaviors = Recording((_, name) => calls.Add(name));
            behaviors.RegisterAction("fail", raw => raw, (_, __, ___) => Task.FromException(new InvalidOperationException("fixture failure")));
            behaviors.RegisterAction("wait", raw => raw, (context, _, token) => { pending = context; cancellation = token; return wait.Task; });
            string events = "[" +
                Event("fail", "WakeUpEntered", Handler("fail", "") + "," + Handler("record", "unreachable"), 2) + "," +
                Event("next", "WakeUpEntered", Handler("record", "next") + "," + Handler("wait", "")) + "]";
            var balance = GameBalance.Default();
            var config = GameDaysLoader.Parse(Json(Refs(First, "eventIds", "fail", "next"), events), balance, behaviors);
            var simulation = new MarbleSimulation(balance);
            LogAssert.Expect(LogType.Error, new Regex("event 'fail'.*fixture failure"));
            try
            {
                Start(simulation, config, new PhysicsStub());
                Assert.That(calls, Is.EqualTo(new[] { "next" }));
                Assert.That(simulation.Day.LifecyclePending, Is.True);
            }
            finally { simulation.Dispose(); }
            Assert.That(cancellation.IsCancellationRequested, Is.True);
            Assert.Throws<InvalidOperationException>(() => pending.RemoveRules("fixture", DayRuleScope.Day));
            wait.TrySetCanceled();
        }

        [Test]
        public void RuleScopesReuseAttributeMergeAndReleaseFeaturesOnRetryAndDisposal()
        {
            var balance = GameBalanceLoader.Load();
            var created = new List<FeatureProbe>();
            var behaviors = new DayBehaviorRegistry();
            behaviors.RegisterFeature("fixture-feature", raw => raw, _ =>
            {
                var feature = new FeatureProbe();
                created.Add(feature);
                return feature;
            });
            int removed = 0;
            behaviors.RegisterAction("remove", raw => raw, (context, _, __) =>
            {
                removed += context.RemoveRules(context.Notice.Day.DayId, DayRuleScope.Day);
                return Task.CompletedTask;
            });
            string rules = "[" +
                AttributeRule("add", "Campaign", "Add", 2) + "," +
                AttributeRule("multiply", "Day", "Multiply", 2) + "," +
                AttributeRule("overwrite-low", "Phase", "Set", 5, ",\"priority\":1,\"phase\":\"WakeUp\"") + "," +
                AttributeRule("overwrite-high", "Phase", "Set", 10, ",\"priority\":2,\"phase\":\"WakeUp\"") + "," +
                AttributeRule("temporary", "Temporary", "Add", 3, ",\"durationTicks\":1") + "," + FeatureRule("feature") + "]";
            string day = Refs(Refs(First, "ruleIds", "multiply", "overwrite-high", "overwrite-low", "temporary", "feature"), "eventIds", "remove");
            string events = "[" + Event("remove", "PlayingEntered", Handler("remove", "")) + "]";
            var definition = GameDaysLoader.Parse(Json(day, events, rules, "[\"add\"]"), balance, behaviors);
            using var simulation = new MarbleSimulation(balance);
            var physics = new PhysicsStub();
            const GameAttribute attribute = GameAttribute.MACHINE_MULT;
            Start(simulation, definition, physics);
            Assert.That(simulation.GetGlobalAttribute(attribute), Is.EqualTo(24));
            Assert.That(created[0].Active, Is.True);
            Assert.That(simulation.TryCompleteWakeUp(simulation.Day.Version, out _), Is.True);
            Assert.That(simulation.GetGlobalAttribute(attribute), Is.EqualTo(12));
            Assert.That(simulation.BeginRound(), Is.True);
            Assert.That(removed, Is.EqualTo(2));
            Assert.That(created[0].Disposed, Is.True);
            Assert.That(simulation.GetGlobalAttribute(attribute), Is.EqualTo(6));
            Step(simulation, physics);
            Assert.That(simulation.GetGlobalAttribute(attribute), Is.EqualTo(3));
            var player = simulation.Context.Player;
            player.Blood = 0;
            simulation.Context.Player = player;
            Step(simulation, physics);
            Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
            Assert.That(simulation.GetGlobalAttribute(attribute), Is.EqualTo(24));
            Assert.That(created, Has.Count.EqualTo(2));
            Assert.That(created[1].Active, Is.True);
            simulation.Dispose();
            Assert.That(created[1].Disposed, Is.True);
            Assert.That(created[1].Active, Is.False);
        }

        private static void ExpectInvalid(string json, GameBalance balance, DayBehaviorRegistry behaviors, string expected)
        {
            StringAssert.Contains(expected, Assert.Throws<ArgumentException>(() => GameDaysLoader.Parse(json, balance, behaviors)).Message);
        }

        private static string Json(string days, string events = "[]", string rules = "[]", string campaignRules = "[]") =>
            $"{{\"schemaVersion\":2,\"sequenceId\":\"fixture\",\"days\":[{days}]," +
            $"\"events\":{events},\"rules\":{rules},\"campaignRuleIds\":{campaignRules}}}";

        private static string Refs(string day, string field, params string[] ids) =>
            day.Substring(0, day.Length - 1) + ",\"" + field + "\":[\"" + string.Join("\",\"", ids) + "\"]}";

        private static string Event(string id, string trigger, string actions, int priority = 0,
            string policy = "OncePerAttempt", string condition = null) =>
            $"{{\"eventId\":\"{id}\",\"trigger\":\"{trigger}\",\"actions\":[{actions}],\"priority\":{priority}," +
            $"\"executionPolicy\":\"{policy}\"" + (condition == null ? "}" : ",\"condition\":" + condition + "}");

        private static string Handler(string type, string value) => $"{{\"type\":\"{type}\",\"parameters\":\"{value}\"}}";
        private static string FeatureRule(string id) => $"{{\"ruleId\":\"{id}\",\"type\":\"fixture-feature\",\"scope\":\"Day\"}}";
        private static string AttributeRule(string id, string scope, string operation, int value, string extra = "") =>
            $"{{\"ruleId\":\"{id}\",\"type\":\"Attribute\",\"scope\":\"{scope}\",\"attribute\":\"MACHINE_MULT\"," +
            $"\"operation\":\"{operation}\",\"value\":{value}{extra}}}";

        private static DayBehaviorRegistry Recording(Action<DayLifecycleNotice, string> record)
        {
            var registry = new DayBehaviorRegistry();
            registry.RegisterAction("record", raw => raw, (context, value, _) => { record(context.Notice, value); return Task.CompletedTask; });
            return registry;
        }

        private static void Start(MarbleSimulation simulation, DayCampaignDefinition definition, PhysicsStub physics,
            DayRetryRandomPolicy policy = null)
        {
            Assert.That(simulation.TryStartDayCampaign(definition, physics, out var error, 17, policy), Is.True, error);
        }

        private static long CompleteSettlement(MarbleSimulation simulation)
        {
            long version = simulation.Day.Version;
            Assert.That(simulation.TryCompleteDaySettlement(version, out _), Is.True);
            Assert.That(simulation.TryCompleteDaySettlement(version, out _), Is.False);
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.Rest));
            Assert.That(simulation.Day.SettlementCommitted, Is.True);
            return simulation.Day.Version;
        }

        private static void ScoreRound(MarbleSimulation simulation, PhysicsStub physics, long score)
        {
            Assert.That(simulation.BeginRound(), Is.True);
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Playing));
            simulation.FireOnce();
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            simulation.EnqueueContact(new MarbleContact
            {
                Key = physics.Last, TargetId = 1, Kind = MarbleContactKind.Score, FlatScore = score, Multiplier = 1
            });
            simulation.AfterPhysics(physics);
            Assert.That(simulation.CashOut(), Is.True);
            DrainRushDrops(simulation, physics);
        }

        private static void Step(MarbleSimulation simulation, PhysicsStub physics, params MarbleContact[] contacts)
        {
            simulation.BeforePhysics(.01f, physics, Vector3.zero, Quaternion.identity);
            foreach (var contact in contacts) simulation.EnqueueContact(contact);
            simulation.AfterPhysics(physics);
        }

        private sealed class PhysicsStub : IMarbleDayPhysics, IMarbleDayPhysicsCheckpoint, IMarbleBoardLayoutPhysics,
            IMarblePhysicsCommands, IMarblePhysicsSuspension, IMarbleDevicePhysics, IMarbleDeviceRotation
        {
            private readonly Dictionary<MarbleKey, Vector3> live = new Dictionary<MarbleKey, Vector3>();
            private readonly Dictionary<int, DevicePose> devices = new Dictionary<int, DevicePose>();
            private int spawnCount;
            internal int RejectSpawnNumber { get; set; }
            internal bool RejectDevicePlacement { get; set; }
            internal MarbleKey Last { get; private set; }
            internal BoardLayoutDefinition CurrentLayout { get; private set; }
            internal int LayoutChanges { get; private set; }
            internal Action<int> DevicePoseRead { get; set; }
            internal Action<int> DeviceYaw { get; set; }
            internal Action<MarbleKey> BallVelocity { get; set; }
            public void ValidateBoardLayout(BoardLayoutDefinition layout) => BoardPlacementSurface.DefaultLayoutProjection.Validate(layout);
            public void ApplyBoardLayout(BoardLayoutDefinition layout) { CurrentLayout = layout; LayoutChanges++; }
            public bool TrySpawn(MarbleSpawnData data)
            {
                if (++spawnCount == RejectSpawnNumber) return false;
                Last = data.Key;
                live.Add(data.Key, data.Position);
                return true;
            }
            public bool TryGetPosition(MarbleKey key, out Vector3 position) => live.TryGetValue(key, out position);
            public void Remove(MarbleKey key) => live.Remove(key);
            public void ResetDayPhysics() => live.Clear();
            public IMarbleDayPhysicsCheckpoint CaptureDayCheckpoint() => this;
            public void Restore() => ResetDayPhysics();
            public bool TryMove(MarbleKey key, Vector3 position, Vector3 velocity)
            {
                if (!live.ContainsKey(key)) return false;
                live[key] = position;
                return true;
            }
            public bool TrySetVelocity(MarbleKey key, Vector3 velocity)
            {
                if (!live.ContainsKey(key)) return false;
                BallVelocity?.Invoke(key);
                return true;
            }
            public bool TrySetSuspended(MarbleKey key, bool suspended) => live.ContainsKey(key);
            public void SetProperties(MarbleKey key, MarblePhysicalSettings settings) { }
            public bool CanPlaceDevice(DevicePlacement placement, float clearance, bool avoidMarbles) => true;

            public bool TrySetDevicePlacement(DevicePlacement placement, Func<int, uint, DeviceLuaScript> getScript)
            {
                if (RejectDevicePlacement) return false;
                devices[placement.InstanceId] = new DevicePose
                {
                    Position = new Vector3(placement.X, 0, placement.Z), Up = Vector3.up,
                    Forward = Quaternion.Euler(0, placement.Angle, 0) * Vector3.back, Radius = placement.Definition.PlacementRadius
                };
                return true;
            }

            public bool TryReplaceDevicePlacements(IReadOnlyList<DevicePlacement> placements, Func<int, uint, DeviceLuaScript> getScript)
            {
                if (RejectDevicePlacement) return false;
                ClearDevices();
                foreach (var placement in placements) TrySetDevicePlacement(placement, getScript);
                return true;
            }
            public void RemoveDevice(int id) => devices.Remove(id);
            public void ClearDevices() => devices.Clear();
            public bool TryGetDevicePose(int instanceId, out DevicePose pose)
            {
                DevicePoseRead?.Invoke(instanceId);
                return devices.TryGetValue(instanceId, out pose);
            }
            public bool TrySetDeviceYaw(int instanceId, float degrees)
            {
                if (!devices.ContainsKey(instanceId)) return false;
                DeviceYaw?.Invoke(instanceId);
                return true;
            }
            public void BreakPinsOnCross(int instanceId) { }
        }

        private sealed class FeatureProbe : IDayFeature
        {
            internal bool Active { get; private set; }
            internal bool Disposed { get; private set; }
            public void Activate(DayProgressSnapshot day) => Active = true;
            public void Deactivate() => Active = false;
            public void Dispose() => Disposed = true;
        }
    }
}
