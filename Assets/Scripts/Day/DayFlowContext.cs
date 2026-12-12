namespace MarblesECS.Day
{
    internal sealed class DayFlowContext
    {
        private readonly SimulationContext simulation;
        private long occurrence;

        internal readonly DayFlowSystem Days;
        internal readonly DayRuleSystem Rules;
        internal readonly DayEventSystem Events;

        internal DayFlowContext(SimulationContext simulation, DayFlowSystem days)
        {
            this.simulation = simulation;
            Days = days;
            Rules = new DayRuleSystem(simulation);
            Events = new DayEventSystem(simulation, Rules);
        }

        internal DayRuntimeData State
        {
            get => simulation.Manager.GetComponentData<DayRuntimeData>(simulation.RoundEntity);
            set => simulation.Manager.SetComponentData(simulation.RoundEntity, value);
        }

        internal void Install(DayRuleScope scope) => Rules.Install(Days.Current.Rules, scope, Days.Snapshot);

        internal void Publish(DayTrigger trigger, RoundPhase? phase = null)
        {
            var round = simulation.Round;
            Events.Publish(new DayLifecycleNotice(Days.Snapshot, trigger, checked(++occurrence),
                phase ?? (RoundPhase)round.Phase, round.RoundId));
        }
    }
}
