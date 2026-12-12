using System;
using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MarblesECS
{
    internal static class ContentSpawnSystem
    {
        // Use ordinary baseline attributes, independently of the next daily batch and launcher flow.
        internal static bool TryDrop(SimulationContext c, MarbleShell shell)
        {
            if (c.Round.ActiveMarbleCount >= c.Tuning.MaxActiveMarbles) return false;
            var spawn = AttributeRuntime.Enabled(c) ? AttributeRuntime.Prepare(c, 0, useSupply: false) : null;
            var basis = spawn?.Quote ?? MarbleRules.Quote(c.Tuning, 0);
            var quote = new ShotQuote(0, 0, basis.Radius, basis.Mass, basis.BaseValue, basis.LauncherMultiplier);
            if (spawn != null)
            {
                spawn.Quote = quote;
                spawn.Count = 1;
                spawn.Shell = shell;
                spawn.IsRushSource = true;
            }

            // Spread retries across the full width without consuming more random samples for collisions.
            var round = c.Round;
            double sample = MarbleRules.NextRandom(ref round.RandomState);
            c.Round = round;
            const int attempts = 8;
            for (int i = 0; i < attempts; i++)
            {
                float x = (float)((sample + (double)i / attempts) % 1);
                Vector3 position;
                bool valid = c.Physics is IMarbleDropSurface surface
                    ? surface.TryGetDropPosition(quote.Radius, x, out position)
                    : PhysX.BoardPlacementSurface.TryDefaultDrop(quote.Radius, x, out position);
                if (!valid) return false;
                if (spawn == null)
                {
                    if (LaunchSystem.TryCreate(c, quote, position, Quaternion.identity, Vector3.zero, shell, true)) return true;
                }
                else if (Create(c, spawn, position, Quaternion.identity, Vector3.zero, out var entity))
                {
                    MarbleAppearanceSystem.Spawn(c, entity);
                    return true;
                }
            }
            return false;
        }

        // An independent marble inherits launch attributes but reserves no original supply.
        internal static bool TryLaunchExtra(SimulationContext c, MarbleShell shell, Vector3 position, Quaternion rotation)
        {
            if (c.Round.ActiveMarbleCount >= c.Tuning.MaxActiveMarbles) return false;
            var spawn = AttributeRuntime.Prepare(c, c.Launcher.Flow);
            spawn.Shell = shell;
            spawn.IsRushSource = shell.Type.Equals(c.RushShell.Type);
            spawn.Count = 1;
            var quote = spawn.Quote;
            spawn.Quote = new ShotQuote(0, 0, quote.Radius, quote.Mass, quote.BaseValue, quote.LauncherMultiplier);
            var velocity = rotation * Vector3.down * (float)spawn.Values[(int)GameAttribute.BALL_LAUNCH_SPEED];
            if (!Create(c, spawn, position, rotation, velocity, out var entity)) return false;
            MarbleAppearanceSystem.Spawn(c, entity);
            return true;
        }

        internal static void Launch(SimulationContext c, Vector3 position, Quaternion rotation)
        {
            var round = c.Round;
            var launcher = c.Launcher;
            if (round.Phase != (byte)RoundPhase.Playing) return;
            if (c.HasMarbleSupply && round.OriginalMarblesLaunched >= c.OriginalMarbleSupply.Length) return;
            var spawn = AttributeRuntime.Prepare(c, launcher.Flow);
            double cost = PlayerBloodSystem.ShotCost(c, spawn.Count * spawn.Quote.Cost);
            if (round.ActiveMarbleCount + spawn.Count > c.Tuning.MaxActiveMarbles || c.Player.Blood < cost) return;
            var created = new List<Entity>();
            bool committed = false;
            try
            {
                for (int i = 0; i < spawn.Count; i++)
                {
                    Vector3 offset = rotation * Vector3.right * ((i - (spawn.Count - 1) * .5f) * (spawn.Quote.Radius * 2 + .01f));
                    Vector3 velocity = rotation * Vector3.down * (float)spawn.Values[(int)GameAttribute.BALL_LAUNCH_SPEED];
                    if (!Create(c, spawn, position + offset, rotation, velocity, out var entity)) return;
                    created.Add(entity);
                }
                PlayerBloodSystem.SpendOnLaunch(c, cost);
                if (c.HasMarbleSupply)
                {
                    round = c.Round;
                    round.OriginalMarblesLaunched += spawn.Count;
                    c.Round = round;
                }
                LauncherFireSystem.RecordShot(c);
                committed = true;
                foreach (var entity in created) MarbleAppearanceSystem.Spawn(c, entity);
            }
            finally { if (!committed) foreach (var entity in created) Rollback(c, entity); }
        }

        internal static bool Create(SimulationContext c, AttributeRuntime.Spawn spawn, Vector3 position,
            Quaternion rotation, Vector3 velocity, out Entity entity, Entity replacement = default)
        {
            entity = Entity.Null;
            int replacementCredit = replacement != Entity.Null && c.Manager.Exists(replacement) &&
                !c.Manager.GetComponentData<SettlementState>(replacement).IsSettled &&
                !c.Manager.GetComponentData<DespawnState>(replacement).PendingDespawn ? 1 : 0;
            int pendingCredit = replacementCredit > 0 ? PendingCount(c) : 0;
            if (c.Round.ActiveMarbleCount - pendingCredit >= c.Tuning.MaxActiveMarbles + replacementCredit) return false;
            var key = new MarbleKey(c.Round.RoundId, checked(++c.NextSpawnSequence));
            Entity candidate = MarbleFactory.Create(c, key, spawn.Quote, spawn.IsRushSource);
            bool committed = false;
            try
            {
                AttributeRuntime.Initialize(c, candidate, spawn.Values);
                var features = spawn.Features;
                if (features.Family == 0) { features.Family = key.Sequence; features.RefundBlood = (float)PlayerBloodSystem.ShotCost(c, spawn.Quote.Cost); features.BirthTick = c.Round.Tick; }
                c.Manager.AddComponentData(candidate, features);
                c.Manager.SetComponentData(candidate, spawn.Shell);
                if (spawn.PassiveBounce.HasValue) c.Manager.AddComponentData(candidate, spawn.PassiveBounce.Value);
                c.Manager.AddBuffer<DeviceVisit>(candidate);
                c.Manager.AddBuffer<DeviceSplitSource>(candidate);
                c.Manager.AddBuffer<DeviceCopySource>(candidate);
                c.Manager.SetComponentData(candidate, new Lifetime { ExpireTick = c.Round.Tick + (long)Math.Ceiling(
                    spawn.Values[(int)GameAttribute.BALL_LIFETIME] / c.StepSeconds) });
                var settings = AttributeRuntime.Properties(c, candidate);
                velocity = Vector3.ClampMagnitude(velocity, settings.MaxSpeed);
                if (!c.Physics.TrySpawn(new MarbleSpawnData { Key = key, Position = position, Rotation = rotation,
                    Quote = spawn.Quote, LinearVelocity = velocity, HasRestitution = true, Restitution = Mathf.Min(1, settings.Bounce),
                    HasSettings = true, Settings = settings })) return false;
                c.Manager.SetComponentData(candidate, new Transform3D { Position = position, Rotation = rotation });
                c.Manager.SetComponentData(candidate, new Motion3D { LinearVelocity = velocity });
                c.RegisterMarble(key, candidate);
                var round = c.Round; round.ActiveMarbleCount++; c.Round = round;
                entity = candidate;
                committed = true;
                return true;
            }
            finally
            {
                if (!committed)
                {
                    c.UnregisterMarble(key, candidate);
                    try { c.Physics.Remove(key); }
                    finally { c.Manager.DestroyEntity(candidate); }
                }
            }
        }

        // A synchronous area effect may have already replaced other parents in this same step.
        // Their ordinary cleanup is deferred, but they no longer reserve surviving-ball capacity.
        internal static int PendingCount(SimulationContext c)
        {
            int result = 0;
            foreach (var entity in c.MarbleEntities)
                if (c.Manager.GetComponentData<SettlementState>(entity).IsSettled || c.Manager.GetComponentData<DespawnState>(entity).PendingDespawn) result++;
            return result;
        }
        internal static void Rollback(SimulationContext c, Entity entity)
        {
            var shot = c.Manager.GetComponentData<ShotOrigin>(entity);
            var key = new MarbleKey(shot.RoundId, shot.SpawnSequence);
            c.Physics.Remove(key); c.UnregisterMarble(key, entity); c.Manager.DestroyEntity(entity);
            var round = c.Round; round.ActiveMarbleCount--; c.Round = round;
        }

        internal static bool Children(SimulationContext c, Entity parent, int count, bool replace, Vector3 direction, Vector3 normal)
        {
            var features = c.Manager.GetComponentData<BallFeatures>(parent);
            var shell = c.Manager.GetComponentData<MarbleShell>(parent);
            if (count < 1 || c.Round.ActiveMarbleCount + count > c.Tuning.MaxActiveMarbles ||
                shell.RemainingPoints > 0 || (replace && features.Generation >= c.Content.MaxSplitGeneration)) return false;
            var attributes = c.Manager.GetBuffer<AttributeValue>(parent);
            var values = new double[attributes.Length];
            for (int i = 0; i < values.Length; i++) values[i] = attributes[i].Current;
            var state = c.Manager.GetComponentData<Transform3D>(parent);
            var motion = c.Manager.GetComponentData<Motion3D>(parent);
            double retained = replace ? values[(int)GameAttribute.BALL_CLONE_VALUE_RETENTION] : 1;
            values[(int)GameAttribute.BALL_BASE_VALUE] *= retained;
            if (replace)
            {
                values[(int)GameAttribute.BALL_RADIUS] *= Math.Pow(1d / count, 1d / 3d);
                values[(int)GameAttribute.BALL_MASS] /= count;
                features.Generation++;
                features.SplitConsumed = true;
            }
            float radius = (float)values[(int)GameAttribute.BALL_RADIUS];
            var origin = c.Manager.GetComponentData<ShotOrigin>(parent);
            var quote = new ShotQuote(origin.BloodInvestment, 0, radius, (float)values[(int)GameAttribute.BALL_MASS],
                values[(int)GameAttribute.BALL_BASE_VALUE], c.Manager.GetComponentData<MarbleScore>(parent).ScoreMultiplier);
            var spawn = new AttributeRuntime.Spawn { Values = values, Features = features, Quote = quote,
                Shell = shell.WithoutShell(), PassiveBounce = TimedPassiveBounceSystem.Get(c, parent), Count = 1 };
            var children = new List<Entity>();
            var visits = c.Manager.GetBuffer<DeviceVisit>(parent).ToNativeArray(Unity.Collections.Allocator.Temp);
            var splitSources = c.Manager.GetBuffer<DeviceSplitSource>(parent).ToNativeArray(Unity.Collections.Allocator.Temp);
            using var copySources = c.Manager.GetBuffer<DeviceCopySource>(parent).ToNativeArray(Unity.Collections.Allocator.Temp);
            var legacyVisits = c.Manager.GetBuffer<VisitedDeviceData>(parent).ToNativeArray(Unity.Collections.Allocator.Temp);
            var attributeCopy = c.Manager.GetBuffer<AttributeValue>(parent).ToNativeArray(Unity.Collections.Allocator.Temp);
            var effectCopy = c.Manager.GetBuffer<AttributeModifierData>(parent).ToNativeArray(Unity.Collections.Allocator.Temp);
            var modifierCopy = c.Manager.GetBuffer<MarbleModifier>(parent).ToNativeArray(Unity.Collections.Allocator.Temp);
            var parentScore = c.Manager.GetComponentData<MarbleScore>(parent);
            spawn.IsRushSource = origin.IsRushSource;
            long expiry = c.Manager.GetComponentData<Lifetime>(parent).ExpireTick;
            bool success = false;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    float angle = count == 1 ? 55 : Mathf.Lerp(-45, 45, (float)i / Math.Max(1, count - 1));
                    Vector3 output = Quaternion.AngleAxis(angle, normal) * direction.normalized;
                    float parentRadius = (float)AttributeRuntime.Get(c, parent, GameAttribute.BALL_RADIUS);
                    Vector3 position = state.Position + output * (radius + parentRadius + .02f);
                    if (!Create(c, spawn, position, state.Rotation, output * Mathf.Max(1, motion.LinearVelocity.magnitude), out var child)) return false;
                    children.Add(child);
                    c.Manager.GetBuffer<DeviceVisit>(child).CopyFrom(visits);
                    c.Manager.GetBuffer<DeviceSplitSource>(child).CopyFrom(splitSources);
                    c.Manager.GetBuffer<DeviceCopySource>(child).CopyFrom(copySources);
                    c.Manager.GetBuffer<VisitedDeviceData>(child).CopyFrom(legacyVisits);
                    c.Manager.GetBuffer<MarbleModifier>(child).CopyFrom(modifierCopy);
                    MarbleAppearanceSystem.Copy(c, parent, child);
                    var childScore = parentScore;
                    childScore.BaseScore = values[(int)GameAttribute.BALL_BASE_VALUE];
                    childScore.ScoreBonus *= retained;
                    c.Manager.SetComponentData(child, childScore);
                    if (!replace)
                    {
                        c.Manager.GetBuffer<AttributeValue>(child).CopyFrom(attributeCopy);
                        c.Manager.GetBuffer<AttributeModifierData>(child).CopyFrom(effectCopy);
                    }
                    c.Manager.SetComponentData(child, new Lifetime { ExpireTick = expiry });
                }
                success = true;
                if (replace) BallInteractionSystem.Consume(c, parent, false);
                foreach (var child in children) MarbleAppearanceSystem.Spawn(c, child);
                return true;
            }
            finally
            {
                visits.Dispose(); splitSources.Dispose(); legacyVisits.Dispose(); attributeCopy.Dispose(); effectCopy.Dispose(); modifierCopy.Dispose();
                if (!success) foreach (var child in children) Rollback(c, child);
            }
        }
    }
}
