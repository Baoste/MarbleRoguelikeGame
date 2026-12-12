using System;
using System.Collections.Generic;
using System.Linq;
using MarblesECS.PhysX;
using NUnit.Framework;
using UnityEngine;

namespace MarblesECS.Tests
{
    public sealed partial class DayFrameworkTests
    {
        [TestCase(.01f)]
        [TestCase(1f / 60)]
        [TestCase(.125f)]
        [TestCase(.375f)]
        public void RushCountsCommittedCreditsAndDropsExactlyOneBurst(float dt)
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            var physics = new PhysicsStub();
            using var sim = new MarbleSimulation(balance);
            sim.StartSession(physics);
            var c = sim.Context;
            c.OriginalMarbleSupply = new[] { new OriginalMarble(default, 1),
                new OriginalMarble(new MarbleShell("corrupted", 0, 1, 1), 2), new OriginalMarble(default, 3) };
            Assert.That(sim.BeginRound(), Is.True);
            var changes = new List<(RushState, RushState)>();
            sim.RushStateChanged += (before, next) => changes.Add((before, next.CurrentState));
            void Advance()
            {
                sim.BeforePhysics(dt, physics, Vector3.zero, Quaternion.identity);
                sim.AfterPhysics(physics);
            }
            sim.FireOnce();
            sim.BeforePhysics(dt, physics, Vector3.zero, Quaternion.identity);
            sim.EnqueueContact(SupplyScore(physics.Last, 99));
            sim.AfterPhysics(physics);
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.True);
            Assert.That(sim.Rush.CurrentScore, Is.Zero);
            Assert.That(sim.Rush.RemainingDuration, Is.EqualTo(3).Within(1e-6));
            Assert.That(sim.Snapshot.Score, Is.EqualTo(100));
            var speed = sim.Snapshot.ShotsPerSecond;
            var blood = sim.Snapshot.Blood;
            physics.RejectSpawnNumber = dt >= 1f / balance.Rush.SpawnRate ? 2 : 3;
            sim.FireOnce();
            Advance();
            Assert.That(sim.TryGetMarble(physics.Last, out var second), Is.True);
            Assert.That(second.TypeId, Is.EqualTo("corrupted"));
            Assert.That(second.BaseScore, Is.EqualTo(2));
            Assert.That(second.IsRushSource, Is.False);
            c.Rush.RecordScore(1000);
            int steps = Mathf.RoundToInt(3 / dt);
            for (int i = 1; i < steps; i++) Advance();
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.False);
            Assert.That(sim.Rush.RemainingCooldown, Is.EqualTo(3).Within(1e-6));
            Assert.That(sim.Snapshot.OriginalMarblesLaunched, Is.EqualTo(2));
            Assert.That(sim.Snapshot.Blood, Is.EqualTo(blood - 1));
            Assert.That(sim.Snapshot.NextMarbleBaseValue, Is.EqualTo(3));
            Assert.That(sim.Snapshot.ShotsPerSecond, Is.EqualTo(speed));
            var drops = c.Marbles.Keys.Where(k => !k.Equals(second.Key)).ToArray();
            Assert.That(drops.Length, Is.EqualTo(45));
            var positions = new HashSet<float>();
            foreach (var key in drops)
            {
                Assert.That(sim.TryGetMarble(key, out var drop) && drop.IsRushSource, Is.True);
                Assert.That(drop.TypeId, Is.EqualTo("rush"));
                Assert.That(drop.BaseScore, Is.EqualTo(1));
                Assert.That(drop.BloodInvestment, Is.Zero);
                Assert.That(physics.TryGetPosition(key, out var position), Is.True);
                Assert.That(position.x, Is.Positive);
                Assert.That(Math.Abs(position.z), Is.LessThan(BoardPlacementSurface.DefaultLayoutProjection.TopWidth / 2));
                positions.Add(position.z);
            }
            Assert.That(positions.Count, Is.GreaterThan(1));
            c.Rush.RecordScore(1000);
            for (int i = 0; i < steps; i++) Advance();
            Assert.That(sim.Rush.CurrentState, Is.EqualTo(RushState.Accumulating));
            Assert.That(sim.Rush.CurrentScore, Is.Zero);
            Assert.That(changes, Is.EqualTo(new[] { (RushState.Accumulating, RushState.Active),
                (RushState.Active, RushState.Cooldown), (RushState.Cooldown, RushState.Accumulating) }));
            sim.BeforePhysics(dt, physics, Vector3.zero, Quaternion.identity);
            foreach (var key in drops) sim.EnqueueContact(SupplyScore(key, 100));
            sim.AfterPhysics(physics);
            Assert.That(sim.Rush.CurrentScore, Is.Zero);
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.False);
            Assert.That(sim.Snapshot.Score, Is.EqualTo(100 + 45 * 101));
        }

        [Test]
        public void RushExpiresIndividualScoresAndUsesRealCappedDirectSettlements()
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxFireIntervalSeconds = .005f;
            balance.Marble.MaxRoundScore = balance.Marble.MaxPerMarbleScore = balance.Marble.TargetScore = 100;
            balance.Rush.ScoreThreshold = 101;
            var physics = new PhysicsStub();
            using var sim = new MarbleSimulation(balance);
            sim.StartSession(physics);
            sim.BeginRound();
            var changes = new List<long>();
            sim.RushProgressChanged += snapshot => changes.Add(snapshot.CurrentScore);
            void Score(int amount)
            {
                sim.FireOnce();
                Step(sim, physics);
                var contact = SupplyScore(physics.Last, 0);
                Assert.That(ContentSettlementSystem.TrySettleAmount(sim.Context, sim.Context.Marbles[physics.Last], contact, amount), Is.True);
            }
            Score(41);
            for (int i = 0; i < 249; i++) Step(sim, physics);
            Score(9);
            Assert.That(sim.Rush.Progress, Is.EqualTo(50d / 101));
            for (int i = 0; i < 249; i++) Step(sim, physics);
            Assert.That(sim.Rush.CurrentScore, Is.EqualTo(50));
            Step(sim, physics);
            Assert.That(sim.Rush.CurrentScore, Is.EqualTo(9));
            Score(90);
            Score(100);
            Assert.That(sim.Snapshot.Score, Is.EqualTo(100));
            Assert.That(sim.Rush.CurrentScore, Is.EqualTo(59));
            Assert.That(changes, Is.EqualTo(new long[] { 41, 50, 9, 59 }));
            sim.StartSession(physics);
            Assert.That(sim.Rush.Progress, Is.Zero);
            Assert.That(changes.Last(), Is.Zero);
        }

        [Test]
        public void RushSourceSurvivesCopiesPortionsSplitsAndTypeReset()
        {
            var balance = GameBalanceLoader.Load();
            balance.Rush.DurationSeconds = .1;
            balance.Rush.CooldownSeconds = .1;
            balance.Rush.SpawnRate = 10;
            var physics = new PhysicsStub();
            using var sim = new MarbleSimulation(balance);
            sim.StartSession(physics);
            var c = sim.Context;
            var definition = CampaignStateUtility.Device(c, 9034);
            var device = CampaignStateUtility.CreateDevice(c, definition, definition.InstallPrice);
            int id = c.Campaign.NextDeviceId;
            Assert.That(sim.PlaceDevice(id, 0, 0), Is.True);
            Assert.That(sim.BeginRound(), Is.True);
            c.Rush.RecordScore(sim.Rush.ScoreThreshold);
            for (int i = 0; i < 20; i++) Step(sim, physics);
            Assert.That(sim.Rush.CurrentState, Is.EqualTo(RushState.Accumulating));
            var key = c.Marbles.Keys.Single();
            Assert.That(physics.TryGetDevicePose(id, out var pose), Is.True);
            var api = new DeviceContactContext(c, c.Marbles[key], device, DeviceHit(key, id), pose);
            try
            {
                Assert.That(api.IsRushSource, Is.True);
                Assert.That(api.CreateCopy().TrySpawn(Vector3.left, Vector3.down), Is.True);
                Assert.That(api.CreatePortion(.25).TrySpawn(Vector3.right, Vector3.down), Is.True);
                Assert.That(api.TryResetMarbleType(), Is.True);
                Assert.That(api.MarbleTypeId, Is.EqualTo("normal"));
                Assert.That(api.IsRushSource, Is.True);
                var split = api.CreateSplitBatch(2);
                Assert.That(split.TryAdd(Vector3.forward, Vector3.down), Is.True);
                Assert.That(split.TryAdd(Vector3.back, Vector3.down), Is.True);
                Assert.That(split.TryCommit(), Is.True);
            }
            finally { api.Close(); }
            Step(sim, physics);
            var keys = c.Marbles.Keys.ToArray();
            Assert.That(keys.Length, Is.EqualTo(4));
            var types = new List<string>();
            foreach (var child in keys)
            {
                Assert.That(sim.TryGetMarble(child, out var state) && state.IsRushSource, Is.True);
                types.Add(state.TypeId);
            }
            Assert.That(types, Is.EquivalentTo(new[] { "rush", "rush", "normal", "normal" }));
            Step(sim, physics, keys.Select(child => SupplyScore(child, 100)).ToArray());
            Assert.That(sim.Snapshot.Score, Is.GreaterThanOrEqualTo(400));
            Assert.That(sim.Rush.CurrentScore, Is.Zero);
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.False);
        }

        [Test]
        public void RushWaivesWearWithoutRevivingDevicesOrChargingRetries()
        {
            var balance = GameBalanceLoader.Load();
            balance.Rush.DurationSeconds = .1;
            balance.Rush.SpawnRate = 10;
            var physics = new PhysicsStub();
            using var sim = new MarbleSimulation(balance);
            sim.StartSession(physics);
            var c = sim.Context;
            var definition = CampaignStateUtility.Device(c, 9034);
            var device = CampaignStateUtility.CreateDevice(c, definition, definition.InstallPrice);
            int id = c.Campaign.NextDeviceId;
            Assert.That(sim.PlaceDevice(id, 0, 0), Is.True);
            Assert.That(sim.BeginRound(), Is.True);
            c.OriginalMarbleSupply = new[] { new OriginalMarble(new MarbleShell("corrupted", 0, 1, 1)), new OriginalMarble(default) };
            sim.FireOnce();
            Step(sim, physics);
            var key = physics.Last;
            var ball = c.Marbles[key];
            Assert.That(DeviceDurabilitySystem.TryUse(c, device, ball), Is.True);
            int Wear() => sim.GetOwnedDevices().Single(d => d.InstanceId == id).RemainingDurability;
            int before = Wear();
            Assert.That(before, Is.EqualTo(definition.Durability - 2));
            c.Rush.RecordScore(sim.Rush.ScoreThreshold);
            Step(sim, physics, DeviceHit(key, id));
            Assert.That(sim.GetMarbleAttribute(key, GameAttribute.BALL_BASE_VALUE), Is.GreaterThan(1));
            Assert.That(DeviceDurabilitySystem.TryUseOnce(c, device, "batch"), Is.True);
            Assert.That(DeviceDurabilitySystem.TryUseOnce(c, device, "batch", ball), Is.True);
            Assert.That(Wear(), Is.EqualTo(before));
            var later = CampaignStateUtility.CreateDevice(c, definition, definition.InstallPrice);
            var placed = c.Manager.GetComponentData<OwnedDeviceData>(later);
            placed.Placed = true;
            c.Manager.SetComponentData(later, placed);
            Assert.That(DeviceDurabilitySystem.TryUse(c, later, ball), Is.True);
            Assert.That(c.Manager.GetComponentData<OwnedDeviceData>(later).UsesThisRound, Is.Zero);
            DeviceDurabilitySystem.SetLimit(c, later, 0);
            Assert.That(DeviceDurabilitySystem.TryUse(c, later), Is.False);
            DeviceDurabilitySystem.Restore(c, device);
            Assert.That(Wear(), Is.EqualTo(definition.Durability));
            for (int i = 1; i < 10; i++) Step(sim, physics);
            Assert.That(sim.Rush.CurrentState, Is.EqualTo(RushState.Cooldown));
            Assert.That(DeviceDurabilitySystem.TryUseOnce(c, device, "batch", ball), Is.True);
            Assert.That(Wear(), Is.EqualTo(definition.Durability));
            Assert.That(DeviceDurabilitySystem.TryUse(c, device, c.Marbles[physics.Last]), Is.True);
            Assert.That(DeviceDurabilitySystem.TryUse(c, device, ball), Is.True);
            Assert.That(Wear(), Is.EqualTo(definition.Durability - 3));
        }

        [Test]
        public void RushRespectsCapacityAndDoesNotSpawnBacklogInCooldown()
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MaxActiveMarbles = 2;
            balance.Rush.DurationSeconds = .4;
            balance.Rush.SpawnRate = 10;
            var physics = new PhysicsStub();
            using var sim = new MarbleSimulation(balance);
            sim.StartSession(physics);
            sim.BeginRound();
            sim.Context.Rush.RecordScore(sim.Rush.ScoreThreshold);
            for (int i = 0; i < 30; i++) Step(sim, physics);
            Assert.That(sim.Snapshot.ActiveMarbles, Is.EqualTo(2));
            var first = sim.Context.Marbles.Keys.First();
            Step(sim, physics, SupplyScore(first, 0));
            Assert.That(sim.Snapshot.ActiveMarbles, Is.EqualTo(1));
            Step(sim, physics);
            Assert.That(sim.Snapshot.ActiveMarbles, Is.EqualTo(2), "the blocked third drop retries while active");
            for (int i = 32; i < 40; i++) Step(sim, physics);
            Assert.That(sim.Rush.CurrentState, Is.EqualTo(RushState.Cooldown));
            Assert.That(sim.TryClearMarbles(out var cleared) && cleared == 2, Is.True);
            for (int i = 0; i < 10; i++) Step(sim, physics);
            Assert.That(sim.Snapshot.ActiveMarbles, Is.Zero);
        }

        [Test]
        public void FinalWheelBurstGetsTimeToDrainAndDisposalDetachesListeners()
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.DrainTimeoutSeconds = .05f;
            balance.Rush.DurationSeconds = .1;
            balance.Rush.SpawnRate = 10;
            var physics = new PhysicsStub();
            using var sim = new MarbleSimulation(balance);
            sim.StartSession(physics, 12345);
            var c = sim.Context;
            c.OriginalMarbleSupply = new[] { new OriginalMarble(default) };
            sim.BeginRound();
            sim.FireOnce();
            Step(sim, physics);
            Assert.That(sim.Snapshot.Phase, Is.EqualTo(RoundPhase.Draining));
            for (int i = 0; i < 3; i++) Step(sim, physics);
            var wheel = SupplyScore(physics.Last, 100);
            wheel.Kind = MarbleContactKind.RandomScore;
            Step(sim, physics, wheel);
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.True, "final draw starts a burst");
            for (int i = 0; i < 10; i++) Step(sim, physics);
            Assert.That(sim.Rush.CurrentState, Is.EqualTo(RushState.Cooldown));
            Assert.That(sim.Snapshot.ActiveMarbles, Is.EqualTo(1), "a late drop must not time out on arrival");
            sim.RushStateChanged += (_, _) => Assert.Fail("Disposed simulations must not call scene listeners.");
            sim.Dispose();
            Assert.That(sim.IsAlive, Is.False);
        }

        [Test]
        public void WheelCountsOnlyPaidOrdinaryShareAndLastOriginalCanStartRush()
        {
            var physics = new PhysicsStub();
            using var sim = new MarbleSimulation(GameBalanceLoader.Load());
            sim.StartSession(physics);
            var c = sim.Context;
            c.OriginalMarbleSupply = new[] { new OriginalMarble(default) };
            sim.BeginRound();
            var round = c.Round;
            round.RandomState = 12345;
            c.Round = round;
            GamblingWheelSystem.Deposit(c, 2);
            GamblingWheelSystem.Deposit(c, 8, isRushSource: true);
            Assert.That(sim.Rush.CurrentScore, Is.Zero);
            Assert.That(GamblingWheelSystem.Draw(c), Is.True);
            Assert.That(sim.GamblingWheel.LastMultiplier, Is.Positive);
            Assert.That(sim.Rush.CurrentScore, Is.EqualTo(2 * sim.GamblingWheel.LastMultiplier));
            Assert.That(sim.Snapshot.Score, Is.EqualTo(10 * sim.GamblingWheel.LastMultiplier));
            sim.FireOnce();
            Step(sim, physics);
            Step(sim, physics, SupplyScore(physics.Last, 100));
            Assert.That(sim.Snapshot.Phase, Is.EqualTo(RoundPhase.Draining));
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.True);
            DrainRushDrops(sim, physics);
            Assert.That(sim.Snapshot.ActiveMarbles, Is.Zero);
            Assert.That(sim.Rush.CurrentState, Is.EqualTo(RushState.Accumulating));
            Assert.That(sim.Rush.IsDurabilityFrozen, Is.False);
        }
    }
}
