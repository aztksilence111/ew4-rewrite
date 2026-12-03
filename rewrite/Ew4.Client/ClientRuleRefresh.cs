using System.Text.Json;
using Ew4.Core;

namespace Ew4.Client;

public sealed partial class ClientGame
{
    private PlayerAccount RefreshAccountDefinitions(PlayerAccount account)
    {
        account.Validate();
        var definitions = content.Catalogs.Accounts.Rules().Definitions;
        var roster = account.Roster.Select(owned =>
        {
            if (account.CommanderBases == null || !account.CommanderBases.TryGetValue(owned.DefinitionId, out var old)
                || !definitions.TryGetValue(owned.DefinitionId, out var current)) return owned;
            var abilities = owned.Learning.Abilities.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            if (abilities.TryGetValue("movement", out int movement)) abilities["movement"] = checked(movement + current.Movement - old.Movement);
            foreach (var (key, value) in current.Stars)
                abilities[key] = abilities.TryGetValue(key, out int learned) && old.Stars.TryGetValue(key, out int previous)
                    ? checked(learned + value - previous) : value;
            var next = owned with { Learning = owned.Learning with { Abilities = abilities } };
            next.Validate(); return next;
        }).ToArray();
        return account with { Roster = roster, CommanderBases = roster.Select(p => p.DefinitionId).Distinct(StringComparer.Ordinal)
            .Where(definitions.ContainsKey).ToDictionary(id => id,
                id => new CommanderAbilityBase(definitions[id].Movement, definitions[id].Stars.ToDictionary(p => p.Key, p => p.Value)), StringComparer.Ordinal) };
    }
    private IReadOnlyDictionary<string, UnitProfile> RuleProfiles(WorldState world) => world.Units
        .Select(u => u.Combatant.Profile.Id).Distinct(StringComparer.Ordinal)
        .Where(content.Catalogs.Runtime.Profiles.ContainsKey)
        .ToDictionary(id => id, id => content.Catalogs.Runtime.Profiles[id].Profile, StringComparer.Ordinal);

    // A saved raw template is the reference for deltas. Resolved unit values may
    // also include technology, veterancy, commander effects and scenario bonuses.
    // Never guess this reference for old saves that did not record it.
    private GameSession RefreshSavedProfiles(GameSession state, IReadOnlyDictionary<string, UnitProfile>? previous)
    {
        if (previous == null) return state;
        bool changed = false;
        bool Equal<T>(T a, T b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json);
        UnitProfile Refresh(UnitProfile profile)
        {
            if (!previous.TryGetValue(profile.Id, out var old)
                || !content.Catalogs.Runtime.Profiles.TryGetValue(profile.Id, out var current)) return profile;
            var next = current.Profile;
            if (Equal(old, next)) return profile;
            if (old.Category != next.Category || profile.Category != old.Category)
                throw new RuleViolation("save.unit_category", "兵种物理类别改变，不能直接更新旧战局：" + profile.Id);
            changed = true;
            T Merge<T>(T saved, T before, T after) => Equal(saved, before) ? after : saved;
            var result = profile with {
                MaxHealth = checked(profile.MaxHealth + next.MaxHealth - old.MaxHealth),
                Movement = checked(profile.Movement + next.Movement - old.Movement),
                MinimumAttack = checked(profile.MinimumAttack + next.MinimumAttack - old.MinimumAttack),
                MaximumAttack = checked(profile.MaximumAttack + next.MaximumAttack - old.MaximumAttack),
                MinimumRange = checked(profile.MinimumRange + next.MinimumRange - old.MinimumRange),
                MaximumRange = checked(profile.MaximumRange + next.MaximumRange - old.MaximumRange),
                CommanderAbility = Merge(profile.CommanderAbility, old.CommanderAbility, next.CommanderAbility),
                TypeRules = Merge(profile.TypeRules, old.TypeRules, next.TypeRules),
                DamageMultipliers = Merge(profile.DamageMultipliers, old.DamageMultipliers, next.DamageMultipliers),
                AttackBands = Merge(profile.AttackBands, old.AttackBands, next.AttackBands),
                Traits = Merge(profile.Traits, old.Traits, next.Traits),
                SkillSlots = Merge(profile.SkillSlots, old.SkillSlots, next.SkillSlots),
                LegacySkillOverrides = Merge(profile.LegacySkillOverrides, old.LegacySkillOverrides, next.LegacySkillOverrides),
                KillExperience = checked(profile.KillExperience + next.KillExperience - old.KillExperience),
                IgnitionNumerator = Merge(profile.IgnitionNumerator, old.IgnitionNumerator, next.IgnitionNumerator),
                IgnitionDenominator = Merge(profile.IgnitionDenominator, old.IgnitionDenominator, next.IgnitionDenominator)
            };
            result.Validate(); return result;
        }
        Combatant Rebase(Combatant unit)
        {
            var profile = Refresh(unit.Profile);
            if (ReferenceEquals(profile, unit.Profile)) return unit;
            var next = content.Extensions.Bus.RefreshAttributes(unit with { Profile = profile });
            return next with { Health = unit.Health == 0 ? 0 : Math.Max(1, Math.Min(next.MaximumHealth,
                checked(next.MaximumHealth - (unit.MaximumHealth - unit.Health)))) };
        }
        var units = state.World.Units.Select(unit =>
        {
            var combatant = Rebase(unit.Combatant);
            var basis = unit.CommanderBase;
            if (basis != null)
            {
                var rebased = Rebase(basis.Combatant);
                if (!ReferenceEquals(rebased, basis.Combatant)) basis = basis with { Combatant = rebased };
            }
            if (ReferenceEquals(combatant, unit.Combatant) && ReferenceEquals(basis, unit.CommanderBase)) return unit;
            int oldBudget = unit.ExtensionMovementLimit ?? unit.Combatant.Profile.Movement;
            int newBudget = content.Extensions.Bus.MovementBudget(combatant);
            return unit with { Combatant = combatant, CommanderBase = basis,
                RemainingMovement = CommanderAttachment.RebaseMovement(unit.RemainingMovement, oldBudget, newBudget, false),
                ExtensionMovementLimit = unit.ExtensionMovementLimit == null ? null : newBudget };
        }).ToArray();
        if (!changed) return state;
        var result = state with { World = state.World with { Units = units } };
        result.Validate(); return result;
    }
}
