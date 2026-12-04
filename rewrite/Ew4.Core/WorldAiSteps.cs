using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public sealed record AiStepPlan(AiProductionPlan Production, AiUnitPlan? Unit, AiDeployCommand? Commander = null);

public static partial class WorldAi
{
    public static WorldChange ExecuteNextStep(WorldState state, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle)
    {
        using var step = PlanningScope.Begin(ai, production, turns, battle, snapshots: true);
        using var diagnostic = RuleMetrics.Measure("ai.step");
        WorldActions.Ready(state, state.Revision);
        ai.Validate(); production.Validate(); turns.Validate();
        // Skills already take precedence over production and movement. Resolve them before
        // doing ordinary planning whose result would otherwise be discarded.
        return TrySkillAction(state, ai, battle)
            ?? ExecutePlannedStep(state, PlanStep(state, ai, production, turns), ai, production, turns, battle);
    }

    public static AiStepPlan PlanStep(WorldState state, WorldAiRules ai, WorldProductionRules production, WorldTurnRules turns)
    {
        using var planning = PlanningScope.Begin(ai, production, turns, snapshots: true);
        using var diagnostic = RuleMetrics.Measure("ai.planning");
        RuleMetrics.Count("ai.normalPlans");
        using var work = new StepWork(state, ai, production, turns);
        while (!work.Advance()) { }
        return work.Result!;
    }

    internal sealed class StepWork(WorldState source, WorldAiRules ai, WorldProductionRules production, WorldTurnRules turns,
        PlanningInputOwnership ownership = PlanningInputOwnership.Caller) : PlanningWork<AiStepPlan>(source, ownership)
    {
        private WorldState state => State;
        private int stage;
        private AiProductionPlan? attempt;
        private WorldState? projected;
        private UnitState[]? units;
        private int unitIndex;
        private UnitWork? unitWork;
        private IEnumerator<AiProductionPlan?>? productionWork;
        protected override void Release()
        {
            try { productionWork?.Dispose(); }
            finally { productionWork = null; unitWork?.Dispose(); unitWork = null; }
        }
        internal bool Matches(WorldState world, WorldAiRules nextAi, WorldProductionRules nextProduction, WorldTurnRules nextTurns) =>
            MatchesSource(world) && ReferenceEquals(ai, nextAi) && ReferenceEquals(production, nextProduction) && ReferenceEquals(turns, nextTurns);
        protected override bool AdvanceCore()
        {
            if (Result != null) return true;
            PlanningScope.ReadyForPlanning(state);
            if (productionWork == null) ai.Validate();
            if (stage == 0)
            {
                if (WorldDiplomacy.Dormant(state, state.ActiveFaction, ai.NeutralCamps))
                { Result = new(new(state.Revision, state.AiRandomState, state.AiRandomState, null, null), null); return true; }
                productionWork ??= ProductionSequence(state, ai, production, turns).GetEnumerator();
                bool more;
                using (RuleMetrics.Measure("ai.productionPlan")) more = productionWork.MoveNext();
                RuleMetrics.Count("ai.productionSlices");
                if (more && productionWork.Current == null) return false;
                attempt = (more ? productionWork.Current : null)
                    ?? throw new InvalidOperationException("Production sequence did not complete");
                productionWork.Dispose(); productionWork = null;
                if (attempt.Command != null) { Result = new(attempt, null); return true; }
                // Failed production consumed private draws; subsequent planning starts from that state.
                projected = PlanningScope.WithAiRandomState(state, attempt.FinalRandomState);
                stage = 1; return false;
            }
            if (stage == 1)
            {
                AiDeployCommand? commander;
                using (RuleMetrics.Measure("ai.commanderPlan"))
                    commander = production.Commanders == null ? null : PlanCommander(projected!, production.Commanders, production.CommanderScoring);
                if (commander != null) { Result = new(attempt!, null, commander); return true; }
                units = state.Units.Where(u => u.Owner == state.ActiveFaction).OrderBy(u => u.Cell).ThenBy(u => u.Id, StringComparer.Ordinal).ToArray();
                stage = 2; return false;
            }
            if (unitWork == null)
            {
                while (unitIndex < units!.Length)
                {
                    var unit = units[unitIndex++];
                    if (ai.Behaviors.TryGetValue(unit.Behavior, out var behavior)
                        && !AiPlanning.Requests(behavior, new(unit.RemainingMovement, unit.Morale.Effective, unit.Combatant.ConstructionTurns, unit.Acted)).Eligible) continue;
                    unitWork = new UnitWork(projected!, unit.Id, ai); break;
                }
                if (unitWork == null) { Result = new(attempt!, null); return true; }
            }
            bool complete;
            using (RuleMetrics.Measure("ai.unitWork")) complete = unitWork.Advance();
            if (!complete) return false;
            if (unitWork.Result!.Candidates.Count > 0) { Result = new(attempt!, unitWork.Result); return true; }
            unitWork.Dispose(); unitWork = null; return false;
        }
    }

    public static WorldChange ExecuteStep(WorldState state, AiStepPlan plan, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle) => ExecuteStepCore(state, plan, ai, production, turns, battle, false);

    internal static WorldChange? ExecuteSkillStep(WorldState state, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle)
    {
        WorldActions.Ready(state, state.Revision);
        ai.Validate(); production.Validate(); turns.Validate();
        return TrySkillAction(state, ai, battle);
    }
    internal static WorldChange ExecutePreparedStep(WorldState state, AiStepPlan plan, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle) => ExecuteStepCore(state, plan, ai, production, turns, battle, true);

    private static WorldChange ExecuteStepCore(WorldState state, AiStepPlan plan, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle, bool skillsChecked)
    {
        using var execution = PlanningScope.Begin(ai, production, turns, battle, snapshots: true);
        using var diagnostic = RuleMetrics.Measure("ai.step");
        WorldActions.Ready(state, plan.Production.ExpectedRevision);
        ai.Validate(); production.Validate(); turns.Validate();
        if (state.AiRandomState != plan.Production.InitialRandomState)
            throw new RuleViolation("ai.step_stale_random", "AI random state changed after planning");
        return (!skillsChecked ? TrySkillAction(state, ai, battle) : null) ?? ExecutePlannedStep(state, plan, ai, production, turns, battle);
    }

    // Filter actual unit bindings, including traits/equipment and pending passive followups.
    // This enumeration lives only for this step; ownership, cooldowns and bindings may change next step.
    internal static IEnumerable<(UnitState Source, ExtensionSkill Skill, SkillSlot Slot)> SkillCandidates(WorldState state, RuleEventBus bus) =>
        state.Units.Where(u => u.Owner == state.ActiveFaction)
            .SelectMany(u => BoundAiSkills(state, bus, u))
            .OrderBy(p => p.Source.Id, StringComparer.Ordinal);

    private static IEnumerable<(UnitState Source, ExtensionSkill Skill, SkillSlot Slot)> BoundAiSkills(WorldState state, RuleEventBus bus, UnitState unit)
    {
        RuleMetrics.Count("ai.skillUnits");
        foreach (var (skill, slot) in bus.Bound(unit.Combatant))
        {
            RuleMetrics.Count("ai.boundSkills");
            if (skill.Maneuver != null || skill.Order != null && (skill.Kind == "active" || CommandOrders.HasPending(state, unit, skill)))
                yield return (unit, skill, slot);
        }
    }

    private static WorldChange? TrySkillAction(WorldState state, WorldAiRules ai, WorldBattleRules battle)
    {
        var bus = battle.Combat.Extensions;
        if (bus == null || !bus.OrdersEnabled && !bus.TacticalEnabled
            || WorldDiplomacy.Dormant(state, state.ActiveFaction, ai.NeutralCamps)) return null;
        (UnitState Source, ExtensionSkill Skill, SkillSlot Slot)[] candidates;
        using (RuleMetrics.Measure("ai.skillScan")) candidates = SkillCandidates(state, bus).ToArray();
        RuleMetrics.Count("ai.skillCandidates", candidates.Length);
        if (candidates.Length == 0) { RuleMetrics.Count("ai.skillSkipped"); return null; }
        if (bus.OrdersEnabled)
        {
            WorldChange? orderChange;
            using (RuleMetrics.Measure("ai.orders"))
                orderChange = CommandOrders.AiAction(state, bus, ai.Movement, battle, candidates.Where(p => p.Skill.Order != null));
            if (orderChange != null) { RuleMetrics.Count("ai.skillsExecuted"); return orderChange; }
        }
        using var maneuverDiagnostic = RuleMetrics.Measure("ai.maneuvers");
        var map = new HexMap(state.Width, state.Height);
        var money = state.Factions.Single(f => f.Id == state.ActiveFaction).Resources;
        foreach (var (source, skill, slot) in candidates.Where(p => p.Skill.Maneuver != null))
        {
            if (state.ExtensionState.TryGetValue(TacticalSkills.CooldownKey(source, skill, slot.InstanceId), out long ready) && ready > state.Round
                || skill.Cost.Money > 0 && money.Money < skill.Cost.Money || skill.Cost.Industry > 0 && money.Industry < skill.Cost.Industry || skill.Cost.Food > 0 && money.Food < skill.Cost.Food
                || !TacticalSkills.CanActivate(state, source)
                || !state.Units.Any(e => !WorldDiplomacy.Allied(state, e.Owner, source.Owner) && map.Distance(e.Cell, source.Cell) <= skill.Range + 2)) continue;
            var targets = state.Units.Where(t => TacticalSkills.Eligible(state, source, t, skill))
                .OrderBy(t => (double)t.Combatant.Health / t.Combatant.MaximumHealth).ThenBy(t => t.Id, StringComparer.Ordinal)
                .Take(skill.Maneuver!.MaximumOthers).Select(t => t.Id).ToArray();
            var change = WorldSkillActions.Execute(state, state.Revision, source.Id, slot.InstanceId, null, bus, ai.Movement, targets: targets);
            RuleMetrics.Count("ai.skillsExecuted");
            return change;
        }
        return null;
    }

    private static WorldChange ExecutePlannedStep(WorldState state, AiStepPlan plan, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle)
    {
        using var diagnostic = RuleMetrics.Measure("ai.execute");
        if (plan.Production.Command != null)
        {
            if (plan.Unit != null || plan.Commander != null) throw new RuleViolation("ai.step_selection", "Step cannot execute production and a fallback command");
            return ExecuteProduction(state, plan.Production, production, ai);
        }
        var projected = PlanningScope.WithAiRandomState(state, plan.Production.FinalRandomState);
        if (plan.Commander != null)
        {
            if (plan.Unit != null || plan.Commander.ExpectedRevision != state.Revision || production.Commanders == null)
                throw new RuleViolation("ai.step_selection", "Invalid commander fallback command");
            return WorldCommanders.Deploy(projected, state.Revision, plan.Commander.UnitId, plan.Commander.OfferId, production.Commanders);
        }
        if (plan.Unit != null)
        {
            if (plan.Unit.ExpectedRevision != state.Revision || plan.Unit.InitialRandomState != projected.AiRandomState)
                throw new RuleViolation("ai.step_selection", "Fallback unit plan does not follow the production attempt");
            return ExecuteUnit(projected, plan.Unit, ai, battle);
        }
        using var turnDiagnostic = RuleMetrics.Measure("ai.endFaction");
        return WorldTurns.EndTurn(projected, state.Revision, turns);
    }
}
