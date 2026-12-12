using System;
using UnityEngine;

namespace MarblesECS
{
    /// <summary>
    /// Owns an isolated Entities World. A main-thread controller calls BeforePhysics,
    /// simulates PhysX once, then calls AfterPhysics. This World has no PlayerLoop entry.
    /// </summary>
    public sealed partial class MarbleSimulation : IDisposable
    {
        private readonly SimulationContext context;
        internal SimulationContext Context => context;
        private bool disposed;
        private bool insidePhysicsStep;
        private bool started;
        public bool IsAlive => !disposed && context.World.IsCreated;

        public MarbleSimulation(MarbleTuning tuning)
        {
            if (tuning == null) throw new ArgumentNullException(nameof(tuning));
            var ownedTuning = tuning.Copy();
            ownedTuning.Validate();
            context = new SimulationContext(ownedTuning);
        }

        /// <summary>Standalone rounds use the same content attributes without starting a campaign.</summary>
        public MarbleSimulation(MarbleTuning tuning, GameContent content)
        {
            if (tuning == null) throw new ArgumentNullException(nameof(tuning));
            if (content == null) throw new ArgumentNullException(nameof(content));
            var ownedTuning = tuning.Copy();
            var ownedContent = content.Copy();
            ownedTuning.Validate(); ownedContent.Validate();
            context = new SimulationContext(ownedTuning, content: ownedContent);
        }

        public MarbleSimulation(GameBalance balance)
        {
            if (balance == null) throw new ArgumentNullException(nameof(balance));
            var owned = balance.Copy();
            owned.Validate();
            context = new SimulationContext(owned.Marble, owned);
        }

        public void StartRound(IMarblePhysics physics, uint? randomSeed = null)
        {
            if (context.Balance != null) StartSession(physics, randomSeed);
            else ResetRound(physics, RoundTransitionReason.RoundStarted, randomSeed: randomSeed);
        }

        private void ResetRound(IMarblePhysics physics, RoundTransitionReason reason, bool resetRandom = true, uint? randomSeed = null)
        {
            ThrowIfDisposed();
            if (physics == null) throw new ArgumentNullException(nameof(physics));
            if (insidePhysicsStep) throw new InvalidOperationException("Cannot reset during a physics step.");
            int newRoundId = checked(context.Round.RoundId + 1);
            CancelMarbleRequest("回合已重置。");
            context.RemoveAllMarbles();
            if (!ReferenceEquals(context.Physics, physics))
            {
                (context.Physics as IMarbleDevicePhysics)?.ClearDevices();
                (context.Physics as IMarbleDeviceScriptBinding)?.BindDeviceCallbacks(null);
            }
            context.Physics = physics;
            context.Contacts.Clear();
            context.ScoreEvents.Clear();
            context.FloatingText?.Reset();
            context.RefundedFamilies.Clear();
            if (AttributeRuntime.Enabled(context))
            {
                var globalEffects = context.Manager.GetBuffer<AttributeModifierData>(context.PlayerEntity);
                for (int i = globalEffects.Length - 1; i >= 0; i--) if (globalEffects[i].ExpireTick != 0) globalEffects.RemoveAt(i);
                using (var devices = context.SnapshotDevices())
                    foreach (var entity in devices.Items)
                    {
                        var device = context.Manager.GetComponentData<OwnedDeviceData>(entity);
                        device.NextTriggerAt = 0; device.StoredValue = 0; context.Manager.SetComponentData(entity, device);
                    }
            }
            context.RoundFlow.StartRound(new RoundData
            {
                RoundId = newRoundId,
                TargetScore = context.Tuning.TargetScore,
                RandomState = resetRandom ? (randomSeed ?? context.Tuning.RandomSeed) : context.Round.RandomState
            }, reason);
            context.Player = new PlayerData
            {
                Blood = context.Tuning.InitialBlood,
                BloodCostMultiplier = context.Tuning.BloodCostMultiplier
            };
            context.Launcher = new LauncherData();
            LauncherMovementSystem.Reset(context);
            context.StepSeconds = 0;
            if (physics is IMarbleDeviceScriptBinding binding) binding.BindDeviceCallbacks(context.DeviceScripts);
            if (physics is IMarbleDeviceUsageSink usage)
                usage.BindDeviceUsage(id => DeviceDurabilitySystem.CanRun(context, id),
                    (id, key) => DeviceDurabilitySystem.TryUse(context, id, key));
            if (physics is IMarbleDeviceInteractionSink interaction)
                interaction.BindDeviceInteraction(id => DeviceScriptSystem.CanComplete(context, id));
            if (physics is IMarbleDeviceEffectSink effects)
                effects.BindDeviceEffect((key, id) =>
                {
                    if (IsAlive && context.TryGetFlying(key, out var ball))
                        BallInteractionSystem.RecordDeviceEffect(context, ball, id);
                });
            started = true;
        }

        public void BeforePhysics(float dt, IMarblePhysics physics, Vector3 launchPosition, Quaternion launchRotation)
        {
            RequirePhysics(physics);
            if (insidePhysicsStep) throw new InvalidOperationException("AfterPhysics must complete the previous step.");
            if (!ProductionCommandsAvailable) throw new InvalidOperationException("Day production is suspended.");
            if (!MarbleRules.IsFinite(dt) || dt <= 0) throw new ArgumentOutOfRangeException(nameof(dt));
            if (context.StepSeconds > 0 && dt != context.StepSeconds)
                throw new ArgumentException("Fixed step cannot change within a round; restart to change it.", nameof(dt));
            if (!SimulationContext.IsFinite(launchPosition) || !SimulationContext.IsFinite(launchRotation))
                throw new ArgumentException("Launch pose must be finite and rotation must not be zero.");
            if (context.IsRunning)
            {
                context.StepSeconds = dt;
                if (context.HasProductionFeature(ProductionFeature.DevicePlacement)) DeviceScriptSystem.Tick(context);
                var round = context.Round;
                round.Time += dt;
                round.Tick = checked(round.Tick + 1);
                context.Round = round;
                context.Rush.Tick();
                ScoreStackSystem.Tick(context);
                GamblingWheelSystem.Tick(context);
                TimedGravitySystem.Tick(context, false);
                AttributeRuntime.Tick(context);
                EffectLifecycleSystem.Execute(context);
                ProcessMarbleRequest(launchPosition, launchRotation);
                LaunchSystem.Execute(context, physics, launchPosition, launchRotation);
                context.BoardScores.Tick(context);
            }
            // Set only after pre-physics succeeds, so a failed spawn can be inspected/retried safely.
            insidePhysicsStep = true;
        }

        public void AfterPhysics(IMarblePhysics physics)
        {
            RequirePhysics(physics);
            if (!insidePhysicsStep) throw new InvalidOperationException("BeforePhysics must precede AfterPhysics.");
            var before = dayFlow != null ? context.Round : default;
            long previousTotalScore = dayFlow != null ? context.Campaign.TotalScore : 0;
            try
            {
                if (!context.IsRunning) return;
                PhysicsReadbackSystem.Execute(context, physics);
                TimedGravitySystem.Tick(context, true);
                TimedPassiveBounceSystem.Expire(context);
                HeldMotionSystem.Execute(context);
                ContactResolutionSystem.Execute(context);
                context.Transients.Tick(context);
                if (context.HasProductionFeature(ProductionFeature.DevicePlacement)) DeviceScriptSystem.BallUpdate(context);
                LostMarbleSystem.Execute(context, physics);
                DespawnSystem.Execute(context, physics);
                DeviceDurabilitySystem.RemoveExhausted(context, brokenDevices);
                context.RoundFlow.Advance();
            }
            finally
            {
                context.Contacts.Clear();
                insidePhysicsStep = false;
            }
            try
            {
                dayFlow?.ObserveRound(before, context.Round, previousTotalScore, stepped: true);
                foreach (var broken in brokenDevices) DeviceBroken?.Invoke(broken);
            }
            finally { brokenDevices.Clear(); }
        }

        private readonly System.Collections.Generic.List<DeviceBrokenEvent> brokenDevices = new System.Collections.Generic.List<DeviceBrokenEvent>();
        public event Action<DeviceBrokenEvent> DeviceBroken;

        /// <summary>Recover the step boundary after a failed PhysX step; restart the round before resuming.</summary>
        public void AbortPhysicsStep()
        {
            ThrowIfDisposed();
            CancelMarbleRequest("物理步异常。");
            context.Contacts.Clear();
            context.FloatingText?.Reset();
            context.ClearFireInput();
            brokenDevices.Clear();
            insidePhysicsStep = false;
        }

        /// <summary>Presentation drains this queue; another fixed step never discards unread scores.</summary>
        public bool TryDequeueScore(out MarbleScoreEvent scoreEvent)
        {
            ThrowIfDisposed();
            if (context.ScoreEvents.Count == 0) { scoreEvent = default; return false; }
            scoreEvent = context.ScoreEvents.Dequeue();
            return true;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            context.Rush.Shutdown();
            CancelMarbleRequest("模拟已销毁。");
            context.FloatingText?.Reset();
            context.FloatingText = null;
            dayFlow?.Dispose();
            (context.Physics as IMarbleDevicePhysics)?.ClearDevices();
            (context.Physics as IMarbleDeviceScriptBinding)?.BindDeviceCallbacks(null);
            context.Transients.Clear();
            context.DeviceScripts.Clear();
            context.ClearDeviceIndex();
            // Entities' global shutdown also disposes manually owned worlds before some MB callbacks.
            if (!context.World.IsCreated)
            {
                foreach (var key in context.MarbleKeys) context.Physics?.Remove(key);
                context.ClearMarbleIndex();
                context.Contacts.Clear();
                context.ScoreEvents.Clear();
                return;
            }
            try { context.RemoveAllMarbles(); }
            finally { if (context.World.IsCreated) context.World.Dispose(); }
        }

        private bool CanAcceptInput => started && ProductionCommandsAvailable && context.Round.Phase == (byte)RoundPhase.Playing;

        private void RequirePhysics(IMarblePhysics physics)
        {
            ThrowIfDisposed();
            if (!started) throw new InvalidOperationException("Call StartRound before advancing the simulation.");
            if (physics == null || !ReferenceEquals(physics, context.Physics))
                throw new ArgumentException("Use the same physics adapter passed to StartRound.", nameof(physics));
        }

        private void ThrowIfDisposed()
        {
            if (!IsAlive) throw new ObjectDisposedException(nameof(MarbleSimulation));
        }
    }
}
