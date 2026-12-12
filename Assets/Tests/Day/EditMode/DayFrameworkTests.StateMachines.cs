using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MarblesECS.Tests
{
    public sealed partial class DayFrameworkTests
    {
        [Test]
        public void ExitWaitsOnceAndRejectsReentrantAndStaleCommands()
        {
            var balance = GameBalance.Default();
            using var simulation = new MarbleSimulation(balance);
            var gate = new TaskCompletionSource<bool>();
            var seen = new List<DayTrigger>();
            bool nestedAccepted = false;
            var behaviors = Recording((notice, _) => seen.Add(notice.Trigger));
            behaviors.RegisterAction("wait", raw => raw, (action, value, token) =>
            {
                seen.Add(action.Notice.Trigger);
                simulation.PumpDayLifecycle();
                nestedAccepted = simulation.TryCompleteWakeUp(action.Notice.Day.Version, out _);
                return gate.Task;
            });
            string events = "[" + Event("leave", "WakeUpExited", Handler("wait", "")) + "," +
                Event("enter", "ProductionEntered", Handler("record", "")) + "," +
                Event("build", "BuildEntered", Handler("record", "")) + "]";
            var config = GameDaysLoader.Parse(Json(Refs(First, "eventIds", "leave", "enter", "build"), events), balance, behaviors);
            Start(simulation, config, new PhysicsStub());
            var wake = simulation.Day;
            Assert.That(simulation.TryCompleteWakeUp(wake.Version, out _), Is.True);
            Assert.That(nestedAccepted, Is.False);
            Assert.That(simulation.TryCompleteWakeUp(wake.Version, out _), Is.False);
            simulation.PumpDayLifecycle();
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.WakeUp));
            Assert.That(simulation.Day.Version, Is.EqualTo(wake.Version));
            Assert.That(simulation.Day.PhaseElapsedSeconds, Is.GreaterThanOrEqualTo(wake.PhaseElapsedSeconds));
            Assert.That(simulation.Day.LifecyclePending, Is.True);
            Assert.That(simulation.BeginRound(), Is.False);
            gate.SetResult(true);
            simulation.PumpDayLifecycle();
            simulation.PumpDayLifecycle();
            Assert.That(simulation.Day.LastTransition, Is.EqualTo(DayTransitionReason.WakeUpCompleted));
            Assert.That(simulation.Day.Version, Is.EqualTo(wake.Version + 1));
            Assert.That(simulation.Day.LifecyclePending, Is.False);
            Assert.That(simulation.TryCompleteWakeUp(wake.Version, out _), Is.False);
            Assert.That(seen, Is.EqualTo(new[] { DayTrigger.WakeUpExited, DayTrigger.ProductionEntered, DayTrigger.BuildEntered }));
        }

        [Test]
        public void FailedProductionWaitsForOutcomeThenExitBeforeAutomaticRetry()
        {
            var balance = GameBalance.Default();
            var physics = new PhysicsStub();
            var outcome = new TaskCompletionSource<bool>();
            var exit = new TaskCompletionSource<bool>();
            var seen = new List<DayTrigger>();
            var behaviors = Recording((notice, _) => seen.Add(notice.Trigger));
            behaviors.RegisterAction("wait", raw => raw, (action, value, token) =>
            {
                seen.Add(action.Notice.Trigger);
                return action.Notice.Trigger == DayTrigger.ProductionFailed ? outcome.Task : exit.Task;
            });
            string day = First.TrimEnd('}') + ",\"skipMorningPrep\":true}";
            string events = "[" + Event("failed", "ProductionFailed", Handler("wait", "")) + "," +
                Event("exit", "ProductionExited", Handler("wait", "")) + "," +
                Event("retry", "DayRetried", Handler("record", "")) + "," +
                Event("build", "BuildEntered", Handler("record", "")) + "]";
            var config = GameDaysLoader.Parse(Json(Refs(day, "eventIds", "failed", "exit", "retry", "build"), events), balance, behaviors);
            using var simulation = new MarbleSimulation(balance);
            Start(simulation, config, physics);
            long version = simulation.Day.Version;
            Assert.That(simulation.BeginRound(), Is.True);
            var player = simulation.Context.Player;
            player.Blood = 0;
            simulation.Context.Player = player;
            Step(simulation, physics);
            Assert.That(simulation.Day.Result, Is.EqualTo(DayResult.Failed));
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Lost));
            Assert.That(seen, Is.EqualTo(new[] { DayTrigger.BuildEntered, DayTrigger.ProductionFailed }));
            outcome.SetResult(true);
            simulation.PumpDayLifecycle();
            Assert.That(seen[seen.Count - 1], Is.EqualTo(DayTrigger.ProductionExited));
            Assert.That(simulation.Day.Attempt, Is.EqualTo(1));
            Assert.That(simulation.Day.Version, Is.EqualTo(version));
            Assert.That(simulation.ProductionCommandsAvailable, Is.False);
            exit.SetResult(true);
            simulation.PumpDayLifecycle();
            Assert.That(simulation.Day.Attempt, Is.EqualTo(2));
            Assert.That(simulation.Day.Version, Is.EqualTo(version + 2));
            Assert.That(simulation.Day.Phase, Is.EqualTo(DayPhase.Production));
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Build));
            Assert.That(simulation.Snapshot.LastTransition, Is.EqualTo(RoundTransitionReason.CheckpointRestored));
            Assert.That(seen, Is.EqualTo(new[] { DayTrigger.BuildEntered, DayTrigger.ProductionFailed,
                DayTrigger.ProductionExited, DayTrigger.DayRetried, DayTrigger.BuildEntered }));
        }

        [Test]
        public void DrainingResumesOnlyWhenAffordableAndDoesNotReplayHeldInput()
        {
            using var simulation = new MarbleSimulation(new MarbleTuning { InitialBlood = 1 });
            var physics = new PhysicsStub();
            simulation.StartRound(physics);
            simulation.SetFireHeld(true);
            Step(simulation, physics);
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Draining));
            Assert.That(simulation.Snapshot.LastTransition, Is.EqualTo(RoundTransitionReason.SupplyExhausted));
            PlayerBloodSystem.Restore(simulation.Context, .5);
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Draining));
            PlayerBloodSystem.Restore(simulation.Context, .5);
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Playing));
            Assert.That(simulation.Snapshot.LastTransition, Is.EqualTo(RoundTransitionReason.BloodRestored));
            Assert.That(simulation.Context.Launcher.FireHeld, Is.Zero);
            simulation.EndFiring();
            var first = simulation.Snapshot;
            simulation.EndFiring();
            Assert.That(first.LastTransition, Is.EqualTo(RoundTransitionReason.FiringEnded));
            Assert.That(simulation.Snapshot.PhaseElapsedSeconds, Is.GreaterThanOrEqualTo(first.PhaseElapsedSeconds));
            Step(simulation, physics, new MarbleContact { Key = physics.Last, TargetId = 1, Kind = MarbleContactKind.Drain });
            Assert.That(simulation.Snapshot.Phase, Is.EqualTo(RoundPhase.Lost));
            Assert.That(simulation.Snapshot.LastTransition, Is.EqualTo(RoundTransitionReason.RoundSettled));
        }

        [Test]
        public void SupplyGuardUsesTheSameCostAsTheMinimumFlowShot()
        {
            var balance = GameBalanceLoader.Load();
            balance.Marble.MinInvestment = .75f;
            balance.Marble.MaxInvestment = 2;
            using var simulation = new MarbleSimulation(balance.Marble, balance.Content);
            simulation.StartRound(new PhysicsStub());
            var context = simulation.Context;
            void CheckCost()
            {
                var shot = AttributeRuntime.Prepare(context, 0);
                Assert.That(AttributeRuntime.MinimumShotCost(context), Is.EqualTo(shot.Quote.Cost * shot.Count));
            }

            CheckCost();
            simulation.ApplyGlobalAttribute(1, GameAttribute.BLOOD_COST, AttributeOperation.Add, .33);
            simulation.ApplyGlobalAttribute(2, GameAttribute.BALL_SPAWN_COUNT, AttributeOperation.Set, 3);
            CheckCost();
            simulation.ApplyGlobalAttribute(3, GameAttribute.BLOOD_COST, AttributeOperation.Multiply, 1.75);
            CheckCost();
        }

        [Test]
        public void RejectedCashOutLeavesTheRoundAndBloodUntouched()
        {
            using var simulation = new MarbleSimulation(GameBalance.Default());
            simulation.StartSession(new PhysicsStub());
            Assert.That(simulation.BeginRound(), Is.True);
            var before = simulation.Snapshot;
            Assert.That(simulation.CashOut(), Is.False);
            Assert.That(simulation.BeginRound(), Is.False);
            var after = simulation.Snapshot;
            Assert.That(after.Phase, Is.EqualTo(RoundPhase.Playing));
            Assert.That(after.RoundId, Is.EqualTo(before.RoundId));
            Assert.That(after.LastTransition, Is.EqualTo(RoundTransitionReason.RoundStarted));
            Assert.That(after.Blood, Is.EqualTo(before.Blood));
            Assert.That(simulation.Context.Round.CashoutRequested, Is.False);
        }

        [Test]
        public void RepeatSessionSettlesAnEmptyBoardOnceAndReusesBuild()
        {
            using var simulation = new MarbleSimulation(GameBalance.Default());
            var physics = new PhysicsStub();
            simulation.StartSession(physics);
            for (int i = 0; i < 2; ++i)
            {
                long before = simulation.Session.TotalScore;
                ScoreRound(simulation, physics, simulation.Snapshot.TargetScore);
                var settled = simulation.Snapshot;
                Assert.That(settled.Phase, Is.EqualTo(RoundPhase.Build));
                Assert.That(settled.LastTransition, Is.EqualTo(RoundTransitionReason.RoundSettled));
                Assert.That(simulation.CashOut(), Is.False);
                simulation.Context.RoundFlow.Advance();
                Assert.That(simulation.Session.TotalScore, Is.EqualTo(before + settled.Score));
            }
        }
    }
}
