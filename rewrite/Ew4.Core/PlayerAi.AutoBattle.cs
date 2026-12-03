using System;
using System.Linq;

namespace Ew4.Core;

public static partial class PlayerAi
{
    // Zero is the explicit unlimited option; null is retained for old saves.
    public static WorldChange StartAutoBattle(WorldState world, long revision, int turns)
    {
        Ready(world, revision);
        world = Reconcile(world);
        var control = Control(world);
        if (turns is not (0 or 1 or 2 or 5 or 10))
            throw new RuleViolation("player_ai.duration", "请选择1、2、5、10回合或永久自动");
        if (control.EndingTurn)
            throw new RuleViolation("player_ai.ending", "请等待当前托管行动完成");
        return Change(world, control with { AutoBattle = true, AutoBattleTurnsRemaining = turns == 0 ? null : turns, AutoBattleTurnInProgress = false });
    }

    public static WorldChange StopAutoBattle(WorldState world, long revision, string factionId)
    {
        world.Validate();
        if (world.Revision != revision) throw new RuleViolation("action.stale", "State changed before stopping AI");
        var faction = world.Factions.Single(f => f.Id == factionId);
        if (!faction.Human) throw new RuleViolation("player_ai.owner", "Not a human faction");
        var control = faction.PlayerAi ?? new();
        var stopped = control with { AutoBattle = false, AutoBattleTurnsRemaining = null, AutoBattleTurnInProgress = false,
            EndingTurn = false, Queue = Array.Empty<string>(), Steps = 0 };
        var next = world with { Revision = checked(world.Revision + 1),
            Factions = world.Factions.Select(f => f.Id == factionId ? f with { PlayerAi = stopped } : f).ToArray() };
        next.Validate();
        return new(next, Array.Empty<WorldNotice>());
    }

    internal static PlayerAiControl CompleteAutoBattleTurn(PlayerAiControl control)
    {
        if (!control.AutoBattleTurnInProgress) return control;
        if (!control.AutoBattle || !control.AutoBattleTurnsRemaining.HasValue) return control with { AutoBattleTurnInProgress = false };
        int remaining = Math.Max(0, control.AutoBattleTurnsRemaining.Value - 1);
        return control with { AutoBattle = remaining > 0, AutoBattleTurnsRemaining = remaining, AutoBattleTurnInProgress = false };
    }
}
