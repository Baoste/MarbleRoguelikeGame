namespace MarblesECS
{
    internal static class ContactResolutionSystem
    {
        internal static void Execute(SimulationContext context)
        {
            if (context.Contacts.Count > 1)
                context.Contacts.Sort((a, b) =>
                {
                    int order = a.Key.Sequence.CompareTo(b.Key.Sequence);
                    if (order != 0) return order;
                    bool aEffect = IsDevice(a.Kind), bEffect = IsDevice(b.Kind);
                    if (aEffect != bEffect) return aEffect ? -1 : 1;
                    if (aEffect) order = a.PhysicsSubstep.CompareTo(b.PhysicsSubstep);
                    if (order == 0) order = b.Priority.CompareTo(a.Priority);
                    return order != 0 ? order : a.TargetId.CompareTo(b.TargetId);
                });
            // Resolve effects in physics order. Every terminal still settles after the non-terminal pass.
            foreach (var contact in context.Contacts)
            {
                if (!IsDevice(contact.Kind) || !context.TryGetFlying(contact.Key, out var entity)) continue;
                if (context.Manager.HasComponent<HeldMotion>(entity)) continue;
                if (AttributeRuntime.Enabled(context) && (contact.Kind == MarbleContactKind.Device ||
                    contact.Kind == MarbleContactKind.Pin || contact.Kind == MarbleContactKind.Pierced))
                { BallInteractionSystem.Execute(context, entity, contact); continue; }
                if (contact.Kind == MarbleContactKind.Device || contact.Kind == MarbleContactKind.Pin || contact.Kind == MarbleContactKind.Pierced) continue;
                var target = ContactTargetKey.FromContact(contact);
                var visits = context.Manager.GetBuffer<VisitedDeviceData>(entity);
                bool visited = false;
                for (int i = 0; i < visits.Length; i++)
                    if (visits[i].Key.Equals(target)) { visited = true; break; }
                if (visited) continue;
                var score = context.Manager.GetComponentData<MarbleScore>(entity);
                bool multiplierApplied = contact.Kind == MarbleContactKind.Multiplier &&
                    score.MultiplyDeviceMultiplier(contact.Multiplier);
                if (multiplierApplied) context.Manager.SetComponentData(entity, score);
                var rush = context.Manager.GetComponentData<MarbleRush>(entity);
                rush.RushChanceBonus = System.Math.Min(1, rush.RushChanceBonus + contact.RushChanceAdd);
                context.Manager.SetComponentData(entity, rush);
                visits.Add(new VisitedDeviceData { Key = target });
                RushSystem.RecordTrigger(context, entity, target);
                if (context.FloatingText == null) continue;
                var source = contact.IsPin ? FloatingTextSource.Pin : FloatingTextSource.Zone;
                if (multiplierApplied)
                    context.FloatingText.Enqueue(new FloatingTextEvent(contact.Position, source, contact.TargetId,
                        FloatingTextType.Multiplier, contact.Multiplier, contact.Key));
                else if (contact.IsPin)
                    context.FloatingText.Enqueue(new FloatingTextEvent(contact.Position, source, contact.TargetId,
                        FloatingTextType.PinContact, 0, contact.Key));
            }
            foreach (var contact in context.Contacts)
            {
                if (IsDevice(contact.Kind) || !context.TryGetFlying(contact.Key, out var entity)) continue;
                if (context.Manager.HasComponent<HeldMotion>(entity)) continue;
                if (AttributeRuntime.Enabled(context) && context.Manager.GetComponentData<BallFeatures>(entity).MovedTick == context.Round.Tick) continue;
                var terminal = contact;
                if (terminal.Kind == MarbleContactKind.RandomScore && !context.HasProductionFeature(ProductionFeature.GamblingWheel))
                    terminal.Kind = MarbleContactKind.Score;
                SettlementSystem.Settle(context, entity, terminal);
            }
        }

        private static bool IsDevice(MarbleContactKind kind) =>
            kind == MarbleContactKind.Multiplier || kind == MarbleContactKind.RushPin || kind == MarbleContactKind.Device ||
            kind == MarbleContactKind.Pin || kind == MarbleContactKind.Pierced;
    }
}
