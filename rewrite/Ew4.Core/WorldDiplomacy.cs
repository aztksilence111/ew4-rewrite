using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public sealed record NeutralHostility(string First, string Second);
public sealed record DiplomaticRelation(string First, string Second, string Relation);

public static class WorldDiplomacy
{
    public static string? Override(WorldState state, string first, string second) => PlanningScope.ExistingQueries(state) is { } queries
        ? queries.Relation(first, second) : state.DiplomaticRelations
            .FirstOrDefault(p => p.First == first && p.Second == second || p.First == second && p.Second == first)?.Relation;

    private static string Camp(WorldState state, string id) => PlanningScope.ExistingQueries(state)?.Factions.GetValueOrDefault(id)?.Camp
        ?? state.Factions.Single(f => f.Id == id).Camp;

    public static bool Allied(WorldState state, string first, string second) => first == second
        || (Override(state, first, second) is string relation ? relation == "allied"
            : Camp(state, first) == Camp(state, second));

    public static string Relation(WorldState state, string first, string second, IReadOnlyCollection<string>? camps = null)
    {
        if (first == second) return "allied";
        if (Override(state, first, second) is string relation) return relation;
        if (Allied(state, first, second)) return "allied";
        return Hostile(state, first, second, camps ?? state.DiplomacyNeutralCamps) ? "hostile" : "neutral";
    }

    public static Resources? AidLimit(WorldState state, string actor, string? target)
    {
        if (actor == target || state.ActiveFaction != actor || state.Phase != TurnPhase.Active
            || state.Outcome != BattleOutcome.Continue || state.PendingDialogue != null || state.PendingOrderAction != null
            || StoryPlayback.Current(state) != null || PlayerAi.Pending(state))
            return null;
        var sender = state.Factions.SingleOrDefault(f => f.Id == actor);
        var recipient = state.Factions.SingleOrDefault(f => f.Id == target);
        if (sender is not { Human: true, Defeated: false } || recipient is not { Defeated: false }
            || !Allied(state, actor, recipient.Id))
            return null;

        static long Limit(long available, long balance) => Math.Min(Math.Max(available, 0), long.MaxValue - Math.Max(balance, 0));
        return new(Limit(sender.Resources.Money, recipient.Resources.Money),
            Limit(sender.Resources.Industry, recipient.Resources.Industry), Limit(sender.Resources.Food, recipient.Resources.Food));
    }

    public static WorldChange SendAid(WorldState state, long revision, string actor, string? target, Resources? amount)
    {
        if (state.Revision != revision) throw new RuleViolation("world.stale", "外交局势已变化");
        var limit = AidLimit(state, actor, target)
            ?? throw new RuleViolation("diplomacy.aid_target", "只能在己方回合援助仍在作战的盟友");
        if (amount == null || amount.Money < 0 || amount.Industry < 0 || amount.Food < 0 || amount == new Resources(0, 0, 0))
            throw new RuleViolation("diplomacy.aid_amount", "请输入至少一项大于零的援助数量");
        if (amount.Money > limit.Money || amount.Industry > limit.Industry || amount.Food > limit.Food)
            throw new RuleViolation("diplomacy.aid_limit", "援助数量超过可转出的上限");

        Resources Transfer(Resources balance, long direction) => new(balance.Money + direction * amount.Money,
            balance.Industry + direction * amount.Industry, balance.Food + direction * amount.Food);
        var next = state with
        {
            Revision = checked(revision + 1),
            Factions = state.Factions.Select(f => f.Id == actor ? f with { Resources = Transfer(f.Resources, -1) }
                : f.Id == target ? f with { Resources = Transfer(f.Resources, 1) } : f).ToArray()
        };
        return new(next, new[] { new WorldNotice("diplomacy.aid", actor) { Target = target } });
    }

    public static WorldState Set(WorldState state, string first, string second, string relation)
    {
        if (first == second || !state.Factions.Any(f => f.Id == first) || !state.Factions.Any(f => f.Id == second)
            || relation is not ("allied" or "neutral" or "hostile" or "default"))
            throw new RuleViolation("world.diplomacy", "Invalid bilateral relation");
        if (string.CompareOrdinal(first, second) > 0) (first, second) = (second, first);
        var pairs = state.DiplomaticRelations.Where(p => p.First != first || p.Second != second);
        return state with { DiplomaticRelations = (relation == "default" ? pairs : pairs.Append(new(first, second, relation))).ToArray(),
            NeutralHostilities = state.NeutralHostilities.Where(p => p.First != first || p.Second != second).ToArray() };
    }

    public static bool IsNeutral(WorldState state, string faction, IReadOnlyCollection<string> camps) =>
        camps.Contains(Camp(state, faction));

    public static bool Provoked(WorldState state, string first, string second) =>
        state.NeutralHostilities.Any(h => h.First == first && h.Second == second || h.Second == first && h.First == second);

    public static bool NeutralTo(WorldState state, string faction, string observer, IReadOnlyCollection<string> camps) =>
        Override(state, faction, observer) is string relation ? relation == "neutral"
            : IsNeutral(state, faction, camps) && !Provoked(state, faction, observer);

    public static bool Dormant(WorldState state, string faction, IReadOnlyCollection<string> camps) =>
        IsNeutral(state, faction, camps) && (state.DiplomaticRelations.Count == 0
            ? !state.NeutralHostilities.Any(h => h.First == faction || h.Second == faction)
            : !state.Factions.Any(f => f.Id != faction && !f.Defeated && Hostile(state, faction, f.Id, camps)));

    public static bool Hostile(WorldState state, string first, string second, IReadOnlyCollection<string> camps) =>
        first != second && (Override(state, first, second) is string relation ? relation == "hostile"
            : !Allied(state, first, second) && (!(IsNeutral(state, first, camps) || IsNeutral(state, second, camps)) || Provoked(state, first, second)));

    public static WorldState Attacked(WorldState state, string attacker, string defender, IReadOnlyCollection<string> camps)
    {
        if (Override(state, attacker, defender) is string relation)
            return relation == "neutral" ? Set(state, attacker, defender, "hostile") : state;
        if (!(IsNeutral(state, attacker, camps) || IsNeutral(state, defender, camps)) || attacker == defender || Provoked(state, attacker, defender)) return state;
        var pair = string.CompareOrdinal(attacker, defender) < 0 ? new NeutralHostility(attacker, defender) : new NeutralHostility(defender, attacker);
        return state with { NeutralHostilities = state.NeutralHostilities.Append(pair).ToArray() };
    }
}
