using Unity.Entities;

namespace MarblesECS
{
    internal struct TimedPassiveBounce : IComponentData
    {
        internal float Scale;
        internal double EndsAt;
        internal int SourceId;
    }

    internal static class TimedPassiveBounceSystem
    {
        internal static TimedPassiveBounce? Get(SimulationContext c, Entity ball) =>
            c.Manager.HasComponent<TimedPassiveBounce>(ball) ? c.Manager.GetComponentData<TimedPassiveBounce>(ball) : (TimedPassiveBounce?)null;

        internal static float Scale(SimulationContext c, Entity ball) =>
            Get(c, ball)?.Scale ?? c.Manager.GetComponentData<MarbleShell>(ball).PassiveBounceScale;

        internal static bool Set(SimulationContext c, Entity ball, int sourceId, float scale, float seconds)
        {
            if (!BallInteractionSystem.Finite(scale) || scale < 0 || scale > 1 ||
                !BallInteractionSystem.Finite(seconds) || seconds <= 0 || seconds > 60 ||
                !(c.Physics is IMarblePhysicsCommands commands) ||
                !c.TryGetDevice(sourceId, out _, out var source) || !source.Placed ||
                !commands.TryGetDevicePose(sourceId, out _) ||
                c.Manager.HasComponent<HeldMotion>(ball)) return false;
            var key = Key(c, ball);
            if (!c.TryGetFlying(key, out var flying) || flying != ball || !c.Physics.TryGetPosition(key, out _)) return false;

            var effect = new TimedPassiveBounce { Scale = scale, EndsAt = c.Round.Time + seconds, SourceId = sourceId };
            if (c.Manager.HasComponent<TimedPassiveBounce>(ball)) c.Manager.SetComponentData(ball, effect);
            else c.Manager.AddComponentData(ball, effect);
            commands.SetProperties(key, AttributeRuntime.Properties(c, ball));
            MarbleAppearanceSystem.PassiveBounceChanged(c, key, seconds);
            return true;
        }

        internal static void Expire(SimulationContext c)
        {
            using var marbles = c.SnapshotMarbles();
            foreach (var ball in marbles.Items)
                if (Get(c, ball) is TimedPassiveBounce effect && c.Round.Time + 1e-7 >= effect.EndsAt)
                    Clear(c, ball);
        }

        internal static void RemoveSource(SimulationContext c, int? sourceId = null)
        {
            using var marbles = c.SnapshotMarbles();
            foreach (var ball in marbles.Items)
                if (Get(c, ball) is TimedPassiveBounce effect && (!sourceId.HasValue || effect.SourceId == sourceId.Value))
                    Clear(c, ball);
        }

        private static void Clear(SimulationContext c, Entity ball)
        {
            c.Manager.RemoveComponent<TimedPassiveBounce>(ball);
            var key = Key(c, ball);
            if (c.Physics is IMarblePhysicsCommands commands)
                commands.SetProperties(key, AttributeRuntime.Properties(c, ball));
            MarbleAppearanceSystem.PassiveBounceChanged(c, key, 0);
        }

        private static MarbleKey Key(SimulationContext c, Entity ball)
        {
            var shot = c.Manager.GetComponentData<ShotOrigin>(ball);
            return new MarbleKey(shot.RoundId, shot.SpawnSequence);
        }
    }
}
