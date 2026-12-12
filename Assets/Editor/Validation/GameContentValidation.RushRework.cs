using System.Linq;
using UnityEngine;

namespace MarblesECS.Editor
{
    public static partial class GameContentValidation
    {
        private static void RushReworkValidation()
        {
            using var f = new Fixture();
            var simulation = f.Simulation;
            var tuning = f.C.Balance.Rush;
            Check(f.C.Balance.Devices.All(d => d.Id < 9029 || d.Id > 9032), "retired RUSH devices are disabled");
            var key = f.Launch();
            f.Step(new MarbleContact { Key = key, Kind = MarbleContactKind.Score, TargetId = 1,
                Multiplier = 1, FlatScore = tuning.ScoreThreshold });
            Check(simulation.Rush.IsDurabilityFrozen && simulation.Rush.CurrentScore == 0, "actual score starts a fresh burst");
            float blood = f.C.Player.Blood;
            f.StepUntil(f.C.Round.Time + tuning.DurationSeconds);
            Check(simulation.Rush.CurrentState == RushState.Cooldown, "cooldown begins at the configured deadline");
            Near(tuning.DurationSeconds * tuning.SpawnRate, f.Physics.Spawns.Count, "complete burst uses simulation time");
            Near(blood, f.C.Player.Blood, "automatic drops spend no blood");
            foreach (var spawn in f.Physics.Spawns.Values)
            {
                Check(spawn.LinearVelocity == Vector3.zero && spawn.Quote.Cost == 0, "drop is free and starts at rest");
                Check(simulation.TryGetMarble(spawn.Key, out var marble) && marble.IsRushSource &&
                    marble.TypeId == tuning.MarbleTypeId, "drop has a type and independent origin");
            }
            f.StepUntil(f.C.Round.Time + tuning.CooldownSeconds);
            Check(simulation.Rush.CurrentState == RushState.Accumulating, "cooldown ends on schedule");
            long before = simulation.Snapshot.Score;
            f.Step(f.Physics.Spawns.Keys.Select(k => new MarbleContact { Key = k, TargetId = 2,
                Kind = MarbleContactKind.Score, Multiplier = 1 }).ToArray());
            Check(simulation.Snapshot.Score > before && simulation.Rush.CurrentScore == 0 && !f.C.Rush.IsActive,
                "late burst settlements count toward production only");
        }
    }
}
