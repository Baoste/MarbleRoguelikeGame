using System;
using System.Collections.Generic;
using Unity.Entities;

namespace MarblesECS
{
    internal static class AttributeRuntime
    {
        internal static bool Enabled(SimulationContext c) => c.Content != null;
        internal static double Get(SimulationContext c, Entity entity, GameAttribute id) =>
            c.Manager.GetBuffer<AttributeValue>(entity)[(int)id].Current;
        internal static double Global(SimulationContext c, GameAttribute id) => Get(c, c.PlayerEntity, id);
        internal static double Device(SimulationContext c, Entity device, GameAttribute id)
        {
            using var effects = c.AttributeEffects.Rent();
            long tick = c.Round.Tick;
            CollectEffects(c, c.PlayerEntity, tick, effects.Items);
            CollectEffects(c, device, tick, effects.Items);
            return AttributeMath.Evaluate(c.Content.Definition(id), c.Manager.GetBuffer<AttributeValue>(device)[(int)id].Base, effects.Items);
        }

        private static void CollectEffects(SimulationContext c, Entity entity, long tick, List<AttributeEffect> effects)
        {
            var source = c.Manager.GetBuffer<AttributeModifierData>(entity);
            for (int i = 0; i < source.Length; i++)
                if (source[i].ExpireTick == 0 || source[i].ExpireTick > tick) effects.Add(source[i].Effect);
        }

        internal static void Initialize(SimulationContext c, Entity entity, double[] values = null)
        {
            var buffer = c.Manager.HasBuffer<AttributeValue>(entity) ? c.Manager.GetBuffer<AttributeValue>(entity) : c.Manager.AddBuffer<AttributeValue>(entity);
            buffer.Clear();
            for (int i = 0; i < (int)GameAttribute.Count; i++)
            {
                double value = values == null ? c.Content.Definition((GameAttribute)i).DefaultValue : values[i];
                buffer.Add(new AttributeValue { Base = value, Current = value });
            }
            if (!c.Manager.HasBuffer<AttributeModifierData>(entity)) c.Manager.AddBuffer<AttributeModifierData>(entity);
        }

        internal static void Recompute(SimulationContext c, Entity entity)
        {
            var effects = c.Manager.GetBuffer<AttributeModifierData>(entity);
            if (effects.Length == 0)
            {
                var plain = c.Manager.GetBuffer<AttributeValue>(entity);
                for (int i = 0; i < plain.Length; i++)
                {
                    var value = plain[i]; value.Current = c.Content.Definition((GameAttribute)i).Clamp(value.Base); plain[i] = value;
                }
                return;
            }
            using var list = c.AttributeEffects.Rent();
            long tick = c.Round.Tick;
            for (int i = effects.Length - 1; i >= 0; i--)
                if (effects[i].ExpireTick != 0 && effects[i].ExpireTick <= tick) effects.RemoveAt(i);
            for (int i = 0; i < effects.Length; i++) list.Items.Add(effects[i].Effect);
            var values = c.Manager.GetBuffer<AttributeValue>(entity);
            for (int i = 0; i < values.Length; i++)
            {
                var value = values[i];
                value.Current = AttributeMath.Evaluate(c.Content.Definition((GameAttribute)i), value.Base, list.Items);
                values[i] = value;
            }
        }

        internal static void SetBase(SimulationContext c, Entity entity, GameAttribute id, double value)
        {
            var buffer = c.Manager.GetBuffer<AttributeValue>(entity);
            var entry = buffer[(int)id];
            entry.Base = c.Content.Definition(id).Clamp(value);
            buffer[(int)id] = entry;
            Recompute(c, entity);
        }

        internal sealed class Spawn
        {
            internal double[] Values;
            internal BallFeatures Features;
            internal MarbleShell Shell;
            internal bool IsRushSource;
            internal TimedPassiveBounce? PassiveBounce;
            internal ShotQuote Quote;
            internal int Count;
            internal int BloodValueStage;
            internal double? SuppliedBaseValue;
        }

        // The round guard only needs the two price inputs. Match Prepare's investment,
        // modifier order and float rounding without constructing a spawn on every fixed step.
        internal static float MinimumShotCost(SimulationContext c)
        {
            if (c.HasMarbleSupply) return 1;
            var bases = c.Manager.GetBuffer<AttributeValue>(c.PlayerEntity);
            using var effects = c.AttributeEffects.Rent();
            CollectEffects(c, c.PlayerEntity, c.Round.Tick, effects.Items);
            double Evaluate(GameAttribute id, double basis)
            {
                var definition = c.Content.Definition(id);
                return effects.Items.Count == 0 ? definition.Clamp(basis) : AttributeMath.Evaluate(definition, basis, effects.Items);
            }

            double cost = bases[(int)GameAttribute.BLOOD_COST].Base * MarbleRules.Investment(c.Tuning, 0);
            double count = bases[(int)GameAttribute.BALL_SPAWN_COUNT].Base;
            return (float)Evaluate(GameAttribute.BLOOD_COST, cost) * (int)Evaluate(GameAttribute.BALL_SPAWN_COUNT, count);
        }

        internal static Spawn Prepare(SimulationContext c, float flow, bool useSupply = true)
        {
            bool fixedSupply = c.HasMarbleSupply;
            int originalIndex = c.Round.OriginalMarblesLaunched;
            var supplied = useSupply && originalIndex < c.OriginalMarbleSupply.Length
                ? c.OriginalMarbleSupply[originalIndex] : default;
            float investment = MarbleRules.Investment(c.Tuning, fixedSupply ? 0 : flow);
            var values = new double[(int)GameAttribute.Count];
            var bases = c.Manager.GetBuffer<AttributeValue>(c.PlayerEntity);
            for (int i = 0; i < values.Length; i++) values[i] = bases[i].Base;
            var progression = useSupply ? c.BloodProgression : null;
            int stage = supplied.BaseValue.HasValue ? -1 : progression?.StageAt(c.Player.BloodSpent) ?? -1;
            if (supplied.BaseValue.HasValue) values[(int)GameAttribute.BALL_BASE_VALUE] = supplied.BaseValue.Value;
            else if (stage >= 0) values[(int)GameAttribute.BALL_BASE_VALUE] = progression.Stages[stage].BaseValue;
            // Flow is a burst lever: larger shots are physically larger/heavier and gain a
            // small efficiency premium.
            double investmentScale = investment / c.Tuning.MinInvestment;
            values[(int)GameAttribute.BLOOD_COST] *= investment;
            values[(int)GameAttribute.BALL_BASE_VALUE] *= Math.Pow(investmentScale, c.Content.FlowValueExponent);
            values[(int)GameAttribute.BALL_RADIUS] *= Math.Pow(investmentScale, 1d / 3d);
            values[(int)GameAttribute.BALL_MASS] *= investmentScale;
            var features = new BallFeatures();
            using var effects = c.AttributeEffects.Rent();
            CollectEffects(c, c.PlayerEntity, c.Round.Tick, effects.Items);
            for (int i = 0; i < values.Length; i++) values[i] = AttributeMath.Evaluate(c.Content.Definition((GameAttribute)i), values[i], effects.Items);
            if (fixedSupply)
            {
                values[(int)GameAttribute.BLOOD_COST] = 1;
                values[(int)GameAttribute.BALL_SPAWN_COUNT] = 1;
            }
            return new Spawn
            {
                Values = values, Features = features, Count = (int)values[(int)GameAttribute.BALL_SPAWN_COUNT],
                Shell = supplied.Shell, SuppliedBaseValue = supplied.BaseValue, BloodValueStage = stage,
                Quote = new ShotQuote(investment, (float)values[(int)GameAttribute.BLOOD_COST],
                    (float)values[(int)GameAttribute.BALL_RADIUS],
                    (float)values[(int)GameAttribute.BALL_MASS], values[(int)GameAttribute.BALL_BASE_VALUE], 1)
            };
        }

        internal static void Tick(SimulationContext c)
        {
            if (!Enabled(c)) return;
            Recompute(c, c.PlayerEntity);
            using (var entities = c.SnapshotMarbles())
                foreach (var entity in entities.Items)
                {
                    Recompute(c, entity);
                    var lifeFeatures = c.Manager.GetComponentData<BallFeatures>(entity);
                    c.Manager.SetComponentData(entity, new Lifetime { ExpireTick = lifeFeatures.BirthTick +
                        (long)Math.Ceiling(Get(c, entity, GameAttribute.BALL_LIFETIME) / c.StepSeconds) });
                    if (c.Physics is IMarblePhysicsCommands commands)
                    {
                        var shot = c.Manager.GetComponentData<ShotOrigin>(entity);
                        commands.SetProperties(new MarbleKey(shot.RoundId, shot.SpawnSequence), Properties(c, entity));
                    }
                }
        }

        internal static MarblePhysicalSettings Properties(SimulationContext c, Entity entity)
        {
            var f = c.Manager.GetComponentData<BallFeatures>(entity);
            return new MarblePhysicalSettings
            {
                Radius = (float)Get(c, entity, GameAttribute.BALL_RADIUS),
                Mass = (float)Get(c, entity, GameAttribute.BALL_MASS), Bounce = (float)Get(c, entity, GameAttribute.BALL_BOUNCE),
                PassiveBounceScale = TimedPassiveBounceSystem.Scale(c, entity),
                Friction = (float)Get(c, entity, GameAttribute.BALL_FRICTION),
                Gravity = (float)Get(c, entity, GameAttribute.BALL_GRAVITY_MOD) * TimedGravitySystem.Scale(c, entity),
                MaxSpeed = (float)Get(c, entity, GameAttribute.BALL_MAX_SPEED), MagnetResponse = (float)Get(c, entity, GameAttribute.BALL_MAGNET_RESPONSE),
                PierceCount = Math.Max(0, (int)Get(c, entity, GameAttribute.BALL_PIERCE_COUNT) - f.PiercesUsed), PierceChance = f.PierceChance,
                Magnetic = f.Magnetic, MagneticRadius = f.MagneticRadius
            };
        }
    }
}
