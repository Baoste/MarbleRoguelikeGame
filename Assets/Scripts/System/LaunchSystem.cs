using System;
using Unity.Entities;
using UnityEngine;

namespace MarblesECS
{
    internal static class LaunchSystem
    {
        internal static void Execute(SimulationContext context, IMarblePhysics physics, Vector3 position, Quaternion rotation)
        {
            if (!LauncherFireSystem.TryConsumeInput(context)) return;
            if (AttributeRuntime.Enabled(context)) { ContentSpawnSystem.Launch(context, position, rotation); return; }
            var round = context.Round;
            if (round.Phase != (byte)RoundPhase.Playing) return;
            var launcher = context.Launcher;
            if (round.ActiveMarbleCount >= context.Tuning.MaxActiveMarbles) return;
            var quote = MarbleRules.Quote(context.Tuning, launcher.Flow);
            double cost = PlayerBloodSystem.ShotCost(context, quote.Cost);
            if (context.Player.Blood < cost) return;

            Quaternion launchRotation = rotation.normalized;
            Vector3 launchVelocity = launchRotation * Vector3.down * context.Tuning.LaunchSpeed;
            if (!TryCreate(context, quote, position, launchRotation, launchVelocity, default, false)) return;
            PlayerBloodSystem.SpendOnLaunch(context, cost);
            LauncherFireSystem.RecordShot(context);
        }

        // Standalone simulations without the attribute catalog still share one physics spawn path.
        internal static bool TryCreate(SimulationContext context, ShotQuote quote, Vector3 position,
            Quaternion launchRotation, Vector3 launchVelocity, MarbleShell shell, bool isRushSource)
        {
            var physics = context.Physics;
            var round = context.Round;
            var key = new MarbleKey(round.RoundId, checked(context.NextSpawnSequence + 1));
            Entity entity = Entity.Null;
            bool committed = false;
            try
            {
                entity = MarbleFactory.Create(context, key, quote, isRushSource);
                context.Manager.SetComponentData(entity, shell);
                if (!physics.TrySpawn(new MarbleSpawnData
                {
                    Key = key, Position = position, Rotation = launchRotation, Quote = quote,
                    LinearVelocity = launchVelocity, HasRestitution = true,
                    Restitution = context.Manager.GetComponentData<MarblePhysicsProperties>(entity).Restitution
                })) return false;

                context.Manager.SetComponentData(entity, new Transform3D { Position = position, Rotation = launchRotation });
                context.Manager.SetComponentData(entity, new Motion3D { LinearVelocity = launchVelocity });
                // Publish the mapping before committing resources. A failed bridge never consumes blood or cooldown.
                context.RegisterMarble(key, entity);
                round.ActiveMarbleCount++;
                context.Round = round;
                context.NextSpawnSequence = key.Sequence;
                committed = true;
                MarbleAppearanceSystem.Spawn(context, entity);
                return true;
            }
            finally
            {
                if (!committed)
                {
                    context.UnregisterMarble(key, entity);
                    try { physics.Remove(key); }
                    finally
                    {
                        if (entity != Entity.Null && context.Manager.Exists(entity)) context.Manager.DestroyEntity(entity);
                    }
                }
            }
        }
    }
}
