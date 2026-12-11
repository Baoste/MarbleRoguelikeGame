using System;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Scripting;

namespace MarblesECS
{
    /// <summary>Generic game operations exposed to device callbacks. Valid for that callback only.</summary>
    [Preserve]
    public sealed class DeviceContactContext
    {
        private SimulationContext c;
        private readonly Entity ball, deviceEntity;
        private readonly MarbleContact contact;
        private readonly DevicePose pose;
        private readonly int sourceId, pairId;
        private readonly DeviceDefinition definition;
        private readonly DeviceHoldInfo hold;
        private readonly DeviceImpactInfo impact;
        private readonly bool shellContact;
        private bool triggered;
        private bool usageGranted;
        private bool rushGranted, allowRushContribution;
        internal DeviceContactContext(SimulationContext c, Entity ball, Entity device, MarbleContact contact, DevicePose pose,
            HeldMotion? completedHold = null, bool allowRushContribution = true, bool shellContact = false)
        {
            this.c = c; this.ball = ball; deviceEntity = device; this.contact = contact; this.pose = pose;
            this.allowRushContribution = allowRushContribution && !completedHold.HasValue;
            this.shellContact = shellContact;
            var owned = c.Manager.GetComponentData<OwnedDeviceData>(device);
            definition = CampaignStateUtility.Device(c, owned.DefinitionId);
            sourceId = owned.InstanceId;
            pairId = owned.PairId;
            Motion = new DeviceMotionApi(this, ball, device, sourceId, pose);
            Vectors = new DeviceVectorApi(this);
            Board = new DeviceBoardApi(() => C, sourceId);
            if (completedHold.HasValue) hold = new DeviceHoldInfo(this, completedHold.Value, c.Round.Time);
            else if (contact.HasImpact) impact = new DeviceImpactInfo(this, contact);
        }
        internal void Close() { c = null; }
        private SimulationContext C => c ?? throw new InvalidOperationException("The Lua device callback has ended.");
        internal SimulationContext Context => C;
        internal MarbleContact Contact { get { _ = C; return contact; } }
        public DeviceMotionApi Motion { get; }
        public DeviceHoldInfo Hold { get { _ = C; return hold; } }
        public DeviceImpactInfo Impact { get { _ = C; return impact; } }
        public DeviceVectorApi Vectors { get; }
        public DeviceBoardApi Board { get; }
        public double EffectiveDeviceScoreMultiplier => C.BoardScores.DeviceMultiplier(C, C.Manager.GetComponentData<MarbleScore>(ball));
        private OwnedDeviceData Device => C.Manager.GetComponentData<OwnedDeviceData>(deviceEntity);
        private BallFeatures Features => C.Manager.GetComponentData<BallFeatures>(ball);
        public double Value => Get("BALL_BASE_VALUE");
        public double EffectiveValue => RushSystem.BallValue(C, ball);
        public bool RushActive => RushSystem.Active(C);
        public void SetAppearance(string label, float red, float green, float blue) => MarbleAppearanceSystem.Set(C, ball, label, red, green, blue);
        public double RushContribution => C.Manager.GetComponentData<MarbleRush>(ball).Contribution;
        public void AddRushContribution(double amount)
        { RushSystem.AddContribution(C, ball, amount); if (amount > 0) MarkTriggered(); }
        public void SetScoreRushContribution(double amount)
        {
            var context = C;
            if (!MarbleRules.IsFinite(amount) || Math.Abs(amount) > 1000000) throw new ArgumentOutOfRangeException(nameof(amount));
            var rush = context.Manager.GetComponentData<MarbleRush>(ball);
            rush.HasScoreContribution = true; rush.ScoreContribution = amount;
            context.Manager.SetComponentData(ball, rush);
        }
        public void ClearScoreRushContribution()
        {
            var context = C; var rush = context.Manager.GetComponentData<MarbleRush>(ball);
            rush.HasScoreContribution = false; rush.ScoreContribution = 0; context.Manager.SetComponentData(ball, rush);
        }
        /// <summary>The ball's own product of device factors.</summary>
        public double DeviceScoreMultiplier => C.Manager.GetComponentData<MarbleScore>(ball).DeviceMultiplier.Value;
        /// <summary>Replaces the ball's own product of device factors.</summary>
        public void SetDeviceScoreMultiplier(double amount)
        {
            var context = C;
            var score = context.Manager.GetComponentData<MarbleScore>(ball);
            if (!score.SetDeviceMultiplier(amount)) return;
            context.Manager.SetComponentData(ball, score);
            MarkTriggered();
            EmitNumber(context, FloatingTextType.Multiplier, amount);
        }
        /// <summary>Successful effects from any other placed device instance during this ball's lifetime.</summary>
        public bool HasTriggeredOtherDevice
        {
            get
            {
                var f = Features;
                return f.TriggeredMultipleDevices || (f.FirstTriggeredDeviceId != 0 && f.FirstTriggeredDeviceId != InstanceId);
            }
        }
        /// <summary>Records Lua-only effects; independent of visit limits, cooldown and durability.</summary>
        public void MarkTriggered()
        {
            BallInteractionSystem.RecordDeviceEffect(C, ball, InstanceId);
            RecordRushTrigger();
        }
        private void RecordRushTrigger()
        {
            if (allowRushContribution && !rushGranted)
            { RushSystem.RecordTrigger(C, ball, ContactTargetKey.ForDevice(sourceId)); rushGranted = true; }
        }
        internal bool RecordEffect(bool success) { if (success) MarkTriggered(); return success; }
        /// <summary>Current wallet balance as a Lua number; read only and exact through the wallet cap.</summary>
        public double BiomassScrapBalance => C.Player.BiomassScrapBalance;
        public double Blood => C.Player.Blood;
        public double BloodCapacity => C.BloodCapacity;
        public double RestoreBlood(double amount)
        {
            double restored = PlayerBloodSystem.Restore(C, amount);
            if (restored > 0)
            {
                MarkTriggered();
                EmitNumber(C, FloatingTextType.Blood, restored);
            }
            return restored;
        }
        public double Parameter => definition.Value;
        public double Strength => definition.Strength;
        public double ScoreMultiplier => definition.ScoreMultiplier;
        public double RushChanceAdd => definition.RushChanceAdd;
        public float Speed => Motion.Speed;
        public long LinkKey => contact.LinkKey;
        public int PairId => Device.PairId;
        public int InstanceId => Device.InstanceId;
        public uint DefinitionId { get { _ = C; return definition.Id; } }
        public int CountPlacedDevices(int excludedInstanceId = 0) => CampaignStateUtility.CountPlacedDevices(C, excludedInstanceId);
        public int CountPlacedDevicesWithRoundValue(uint definitionId, string key, double value)
            => DeviceRoundState.CountPlaced(C, definitionId, key, value);
        public int CountPlacedDevicesOfDefinition(uint definitionId) => CampaignStateUtility.CountPlacedDevicesOfDefinition(C, definitionId);
        public int ForEachPlacedDevice(uint definitionId, string callback, double value)
            => DeviceScriptSystem.ForEachPlacedDevice(C, InstanceId, definitionId, callback, value);
        public int SpawnSourceId => Features.SpawnSourceId;
        public DeviceSpawnBatch CreateSpawnBatch() => new DeviceSpawnBatch(() => C, InstanceId);
        public DeviceCopy CreateCopy() => CreateCopy(1);
        public DeviceCopy CreateCopy(int count) => new DeviceCopy(() => C, ball, InstanceId, count, allowRushContribution);
        public DevicePortion CreatePortion(double value) => new DevicePortion(() => C, ball, InstanceId, value, allowRushContribution);
        public bool HasCopiedFrom(int instanceId)
        {
            var sources = C.Manager.GetBuffer<DeviceCopySource>(ball);
            foreach (var source in sources) if (source.InstanceId == instanceId) return true;
            return false;
        }
        public DeviceSplitBatch CreateSplitBatch(int count) => CreateSplitBatch(count, true);
        public DeviceSplitBatch CreateSplitBatch(int count, bool inheritVisits) =>
            new DeviceSplitBatch(() => C, ball, InstanceId, count, inheritVisits, allowRushContribution);
        public bool HasSplitFrom(int instanceId)
        {
            var sources = C.Manager.GetBuffer<DeviceSplitSource>(ball);
            foreach (var source in sources) if (source.InstanceId == instanceId) return true;
            return false;
        }
        public double Time => C.Round.Time;
        public int RoundId => C.Round.RoundId;
        public double GetRoundValue(string key) => DeviceRoundState.Get(C, deviceEntity, key);
        public void SetRoundValue(string key, double value) => DeviceRoundState.Set(C, deviceEntity, key, value);
        public double GetInstanceValue(string key) => DeviceInstanceState.Get(C, deviceEntity, key);
        public void SetInstanceValue(string key, double value) => DeviceInstanceState.Set(C, deviceEntity, key, value);
        public int DurabilityLimit => DeviceDurabilitySystem.Limit(C, Device);
        public void SetDurabilityLimit(int maximum) => DeviceDurabilitySystem.SetLimit(C, deviceEntity, maximum);
        public void RestoreDurability() => DeviceDurabilitySystem.Restore(C, deviceEntity);
        public string BallId
        {
            get
            {
                var shot = C.Manager.GetComponentData<ShotOrigin>(ball);
                return new MarbleKey(shot.RoundId, shot.SpawnSequence).ToString();
            }
        }
        public float DeltaTime => C.StepSeconds;
        public float Radius => (float)Get("BALL_RADIUS");
        public float Range { get { _ = C; return definition.Range; } }
        public int RemainingDurability => DeviceDurabilitySystem.Remaining(C, Device);
        public int ShellRemaining => C.Manager.GetComponentData<MarbleShell>(ball).RemainingPoints;
        public string MarbleTypeId => C.Manager.GetComponentData<MarbleShell>(ball).TypeId;

        /// <summary>Returns a live, unshielded marble to its ordinary type while preserving its carried state.</summary>
        public bool TryResetMarbleType()
        {
            var context = C;
            if (!context.TryGetFlying(contact.Key, out var live) || live != ball) return false;
            var shell = context.Manager.GetComponentData<MarbleShell>(ball);
            if (shell.RemainingPoints > 0 || shell.TypeId == MarbleShell.NormalTypeId) return false;
            context.Manager.SetComponentData(ball, default(MarbleShell));
            if (shell.PassiveBounceScale != 1 && context.Physics is IMarblePhysicsCommands commands)
                commands.SetProperties(contact.Key, AttributeRuntime.Properties(context, ball));
            MarbleAppearanceSystem.TypeChanged(context, contact.Key, default);
            MarkTriggered();
            return true;
        }

        /// <summary>Shows a stationary transient from an authored prefab node at a world position.</summary>
        public int TrySpawnVisual(string nodePath, Vector3 position, float seconds) =>
            C.Transients.Spawn(C, sourceId, nodePath, position, Vector3.zero, seconds, null);

        // Run after the device's contact eligibility checks and before its ordinary visit or reward.
        public bool BlockRewardWithShell()
        {
            if (ShellRemaining <= 0)
                return shellContact && BallInteractionSystem.VisitedThisStep(C, ball, DeviceVisitKey.ForShellContact(sourceId));
            TryDamageShell(1);
            return true;
        }

        /// <summary>Commits at most one shell hit for this device, ball and simulation step.</summary>
        public int TryDamageShell(int points)
        {
            var context = C;
            if (!shellContact || points <= 0 || usageGranted || !context.TryGetFlying(contact.Key, out var current) ||
                current != ball || !context.IsDeviceEntity(deviceEntity) || RemainingDurability == 0 ||
                Device.NextTriggerAt > Time) return 0;
            var shell = context.Manager.GetComponentData<MarbleShell>(ball);
            if (shell.RemainingPoints == 0 || !BallInteractionSystem.MarkVisit(context, ball,
                DeviceVisitKey.ForShellContact(sourceId), 0) || !DeviceDurabilitySystem.TryUse(context, deviceEntity, ball)) return 0;

            int before = shell.RemainingPoints;
            int removed = Math.Min(points, before);
            shell.RemainingPoints -= removed;
            context.Manager.SetComponentData(ball, shell);
            usageGranted = true;
            MarbleAppearanceSystem.ShellChanged(context, contact.Key, shell, before);
            return removed;
        }

        public int HeldCount => HeldMotionSystem.Count(C, Device.InstanceId);
        /// <summary>Can this device reserve one more individually paid release after its current holds?</summary>
        public bool CanReserveHeldUse() => HeldMotionSystem.CanReserveUse(C, sourceId, RemainingDurability);
        public bool CanUseOnce(string key) => DeviceDurabilitySystem.CanUseOnce(C, deviceEntity, key);
        public bool TryUseOnce(string key)
        { bool success = DeviceDurabilitySystem.TryUseOnce(C, deviceEntity, key, ball); if (success) RecordRushTrigger(); return success; }
        public bool TryKeepActive(float seconds) => DeviceDurabilitySystem.KeepActive(C, deviceEntity, seconds);
        /// <summary>Accept one use for this callback. Trigger/Consume/TrySettle share the same use.</summary>
        public bool TryUse()
        {
            _ = C;
            if (hold != null) return true; // Completion of a previously accepted effect is not another use.
            bool success = usageGranted || (usageGranted = DeviceDurabilitySystem.TryUse(C, deviceEntity, ball));
            if (success) RecordRushTrigger(); return success;
        }
        public double TransportLockedUntil { get => Features.PortalLockedUntil; set { var f = Features; f.PortalLockedUntil = value; C.Manager.SetComponentData(ball, f); } }
        public bool ExitDown { get => Features.ExitDown; set { var f = Features; f.ExitDown = value; C.Manager.SetComponentData(ball, f); } }
        public double StoredValue { get => Device.StoredValue; set { var d = Device; d.StoredValue = value; C.Manager.SetComponentData(deviceEntity, d); } }
        public double RushOnSettlement { get => Features.CloverChance; set { var f = Features; f.CloverChance = (float)value; C.Manager.SetComponentData(ball, f); } }
        /// <summary>Extra seconds applied only when this marble actually starts or refreshes Rush.</summary>
        public double RushDurationBonus
        {
            get => C.Manager.GetComponentData<MarbleRush>(ball).DurationBonus;
            set
            {
                var context = C;
                if (!MarbleRules.IsFinite(value) || value < 0 || value > 3600) throw new ArgumentOutOfRangeException(nameof(value));
                var rush = context.Manager.GetComponentData<MarbleRush>(ball);
                bool changed = rush.DurationBonus != value; rush.DurationBonus = value;
                context.Manager.SetComponentData(ball, rush); if (changed) MarkTriggered();
            }
        }
        public bool RefundOnDespawn { get => Features.Revive; set { var f = Features; f.Revive = value; C.Manager.SetComponentData(ball, f); } }
        public double Get(string attribute) => AttributeRuntime.Get(C, ball, Parse(attribute));
        public double Global(string attribute) => AttributeRuntime.Global(C, Parse(attribute));
        public void Set(string attribute, double value)
        {
            var context = C;
            var id = Parse(attribute); double before = AttributeRuntime.Get(context, ball, id);
            AttributeRuntime.SetBase(context, ball, id, value);
            double after = AttributeRuntime.Get(context, ball, id);
            if (after != before) MarkTriggered();
            RecordAttributeChange(context, id, before, after);
        }
        /// <summary>Adds to the stored base attribute, then evaluates current modifiers once.</summary>
        public void AddBase(string attribute, double amount)
        {
            var context = C;
            var id = Parse(attribute);
            double value = context.Manager.GetBuffer<AttributeValue>(ball)[(int)id].Base + amount;
            if (!MarbleRules.IsFinite(amount) || !MarbleRules.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(amount));
            double before = AttributeRuntime.Get(context, ball, id);
            AttributeRuntime.SetBase(context, ball, id, value);
            double after = AttributeRuntime.Get(context, ball, id);
            if (after != before) MarkTriggered();
            RecordAttributeChange(context, id, before, after);
        }
        private static GameAttribute Parse(string name) => (GameAttribute)Enum.Parse(typeof(GameAttribute), name, false);
        /// <summary>Replace this attribute's current value and basis, removing its existing per-ball modifiers.</summary>
        public void SetCurrent(string attribute, double value)
        {
            var context = C; var id = Parse(attribute);
            if (!MarbleRules.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            double replacement = context.Content.Definition(id).Clamp(value);
            double before = AttributeRuntime.Get(context, ball, id);
            var effects = context.Manager.GetBuffer<AttributeModifierData>(ball);
            bool removed = false;
            for (int i = effects.Length - 1; i >= 0; i--)
                if (effects[i].Effect.Attribute == id) { effects.RemoveAt(i); removed = true; }
            AttributeRuntime.SetBase(context, ball, id, replacement);
            if (removed || replacement != before) MarkTriggered();
            RecordAttributeChange(context, id, before, replacement);
        }

        private void RecordAttributeChange(SimulationContext context, GameAttribute id, double before, double after)
        {
            if (before == after) return;
            if (id == GameAttribute.BALL_BASE_VALUE)
            {
                if (after > before) CampaignSettlementSystem.RecordDeviceBenefit(context, DefinitionId, DeviceBenefit.MarbleValueIncreased);
                EmitNumber(context, FloatingTextType.Additive, after - before);
            }
            else if (id == GameAttribute.MACHINE_MULT) EmitNumber(context, FloatingTextType.Multiplier, after);
        }
        /// <summary>Per-ball visit tracking without a device-wide cooldown.</summary>
        public bool Visit(long visitKey, int maximum) => Visit(visitKey, maximum, false);
        /// <summary>Opt in to retaining this record on copied balls, for effects whose state is also inherited.</summary>
        public bool Visit(long visitKey, int maximum, bool inheritOnCopy) =>
            MarkVisit(DeviceVisitKey.FromLuaArgument(visitKey, sourceId, pairId, contact.LinkKey), maximum, inheritOnCopy);

        /// <summary>Use a shared Lua key even when its value matches the current pair or link alias.</summary>
        public bool VisitShared(long visitKey, int maximum, bool inheritOnCopy = false) =>
            MarkVisit(DeviceVisitKey.ForSharedLua(visitKey), maximum, inheritOnCopy);

        private bool MarkVisit(DeviceVisitKey key, int maximum, bool inheritOnCopy)
        {
            bool success = BallInteractionSystem.MarkVisit(C, ball, key, maximum, inheritOnCopy);
            if (success && hold == null) allowRushContribution = true;
            return success;
        }
        /// <summary>Rate, cooldown, per-ball visit limit and generic trigger modifiers.</summary>
        public bool Trigger(long visitKey = 0) => PrepareTrigger(visitKey, true);
        /// <summary>Trigger checks/modifiers without spending durability; the script charges the later effect explicitly.</summary>
        public bool TryPrepareTrigger(long visitKey = 0) => PrepareTrigger(visitKey, false);
        private bool PrepareTrigger(long visitKey, bool spendUse)
        {
            if (triggered || hold != null || (!usageGranted && RemainingDurability == 0)) return false;
            AttributeRuntime.Recompute(C, deviceEntity);
            double rate = Get("DEVICE_TRIGGER_RATE") * AttributeRuntime.Get(C, deviceEntity, GameAttribute.DEVICE_TRIGGER_RATE);
            var d = Device;
            if (rate <= 0 || d.NextTriggerAt > Time) return false;
            if (!Visit(visitKey, definition.MaxTriggersPerBall)) return false;
            if (spendUse && !TryUse()) return false;
            d = Device; // TryUse updates the same component; preserve its durability counters.
            d.NextTriggerAt = Time + Math.Max(C.StepSeconds, AttributeRuntime.Device(C, deviceEntity, GameAttribute.DEVICE_COOLDOWN) / rate);
            C.Manager.SetComponentData(deviceEntity, d); triggered = true;
            double multiplier = AttributeRuntime.Get(C, deviceEntity, GameAttribute.MACHINE_MULT);
            if (multiplier != 1) MultiplyScore(multiplier);
            return true;
        }
        public void Consume(bool refund)
        { if (TryUse()) BallInteractionSystem.Consume(C, ball, refund); }
        /// <summary>Consumes only; composing a charge or settlement batch does not implicitly spend durability.</summary>
        public bool TryConsume(bool refund)
        {
            if (C.Manager.GetComponentData<SettlementState>(ball).IsSettled || C.Manager.GetComponentData<DespawnState>(ball).PendingDespawn) return false;
            MarkTriggered(); BallInteractionSystem.Consume(C, ball, refund); return true;
        }
        /// <summary>Finalize this ball for an explicit score amount, without implicit multipliers or Rush rolls.</summary>
        public bool TrySettle(double score)
        {
            _ = C;
            if (!MarbleRules.IsFinite(score) || score < 0 || C.Manager.GetComponentData<SettlementState>(ball).IsSettled ||
                C.Manager.GetComponentData<DespawnState>(ball).PendingDespawn || !TryUse()) return false;
            return ContentSettlementSystem.TrySettleAmount(C, ball, contact, score);
        }
        /// <summary>Exact settlement only. The script registers the owning effect's durability separately.</summary>
        public bool TrySettleAmount(double score)
        {
            if (!MarbleRules.IsFinite(score) || score < 0 || C.Manager.GetComponentData<SettlementState>(ball).IsSettled ||
                C.Manager.GetComponentData<DespawnState>(ball).PendingDespawn) return false;
            return ContentSettlementSystem.TrySettleAmount(C, ball, contact, score);
        }
        public void SetStatus(string text) => C.DeviceScripts.SetStatus(Device.InstanceId, RoundId, text);
        public double AddBiomassScrap(double value)
        {
            var context = C;
            long amount = MarbleRules.RoundScore(value, CampaignWalletSystem.MaxBalance);
            if (amount == 0) return 0;
            long credited = CampaignWalletSystem.Credit(context, GameCurrency.BiomassScrap, amount);
            if (credited == 0) return 0;
            CampaignSettlementSystem.RecordDeviceBenefit(context, DefinitionId, DeviceBenefit.BiomassScrapCredited);
            MarkTriggered();
            context.FloatingText?.Enqueue(FloatingTextEvent.FromInteger(TextPosition, FloatingTextSource.Device, sourceId,
                FloatingTextType.Currency, credited, contact.Key));
            return credited;
        }
        // Compatibility aliases for previously authored packages. New Lua uses Motion directly.
        public bool ScaleVelocity(float scale) => Motion.TryScaleSpeed(scale);
        public bool Exit(string direction, float speed, float angle = 0) => ExitAt(Motion.Source, direction, speed, angle);
        private bool ExitAt(DeviceEndpoint target, string direction, float speed, float angle)
        {
            if (target == null) return false;
            var heading = direction == "down" ? target.Down : target.Forward;
            return Motion.TryLaunch(target, target.Rotate(heading, angle), speed);
        }
        public bool ExitPartner(string direction, float speed) => ExitAt(Motion.FindPartner(), direction, speed, 0);
        public void Children(int count, bool replace) => ContentSpawnSystem.Children(C, ball, count, replace, BallInteractionSystem.Down(pose), pose.Up);
        public bool Roll(double probability)
        { var round = C.Round; bool result = MarbleRules.Roll(ref round.RandomState, probability); C.Round = round; return result; }
        /// <summary>Uniform [minimum, maximum) using the round's RNG; equal bounds return without consuming RNG.</summary>
        public double RandomRange(double minimum, double maximum)
        {
            var context = C;
            if (!MarbleRules.IsFinite(minimum) || !MarbleRules.IsFinite(maximum) || minimum > maximum ||
                !MarbleRules.IsFinite(maximum - minimum)) throw new ArgumentOutOfRangeException(nameof(maximum));
            if (minimum == maximum) return minimum;
            var round = context.Round;
            double result = minimum + (maximum - minimum) * MarbleRules.NextRandom(ref round.RandomState);
            context.Round = round;
            return result;
        }
        public void BreakPinsOnCross() => ((IMarblePhysicsCommands)C.Physics).BreakPinsOnCross(Device.InstanceId);
        public void RemoveDevice() => CampaignStateUtility.DestroyDevice(C, deviceEntity);
        /// <summary>Applies a factor to the carried multiplier and reports whether the product changed.</summary>
        public bool TryMultiplyScore(double factor)
        {
            var context = C;
            var score = context.Manager.GetComponentData<MarbleScore>(ball);
            if (!score.MultiplyDeviceMultiplier(factor)) return false;
            context.Manager.SetComponentData(ball, score);
            MarkTriggered();
            EmitNumber(context, FloatingTextType.Multiplier, Math.Min(1000, factor));
            return true;
        }

        /// <summary>Emits optional visual feedback after a Lua-composed effect succeeds.</summary>
        [Preserve]
        public void EmitFloatingText(string kind, double value, int styleId = 0)
        {
            var context = C;
            if (context.FloatingText != null && FloatingTextFeedback.TryParseDeviceType(kind, out var type))
                EmitNumber(context, type, value, styleId);
        }

        private Vector3 TextPosition => hold == null ? contact.Position : pose.Position;

        private void EmitNumber(SimulationContext context, FloatingTextType type, double value, int styleId = 0) =>
            context.FloatingText?.Enqueue(new FloatingTextEvent(TextPosition, FloatingTextSource.Device, sourceId,
                type, value, contact.Key, styleId));

        public void MultiplyScore(double factor) => TryMultiplyScore(factor);
        /// <summary>Compatibility name for applying a multiplicative factor.</summary>
        public void AddScoreMultiplier(double amount) => MultiplyScore(amount);
        public void AddRushChance(double amount)
        { var r = C.Manager.GetComponentData<MarbleRush>(ball); r.RushChanceBonus = Math.Min(1, r.RushChanceBonus + amount); C.Manager.SetComponentData(ball, r); }
    }
}
