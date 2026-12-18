using System.Diagnostics;
using System.Text.Json;
using Ew4.Core;

internal sealed class MovementFixture
{
    private const string Own = "survey", Other = "boundary", Rover = "rover";
    private static readonly WorldMoveRules Rules = new() { SpendAllMovement = false };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private WorldState state = Create(false);
    private bool optimized = true;
    private IReadOnlyDictionary<int, ReachableCell>? range;

    private static WorldState Create(bool large)
    {
        int width = large ? 160 : 18, height = large ? 136 : 14;
        int x = width / 2, y = height / 2;
        return new()
        {
            ScenarioId = "movement-lab", ContentRevision = "fixture-1",
            Width = width, Height = height, ActiveFaction = Own, ScenarioPlayerFaction = Own,
            RandomState = 1, AiRandomState = 2,
            Factions = [new() { Id = Own, Name = "Survey", Camp = Own, Human = true },
                new() { Id = Other, Name = "Boundary", Camp = Other }],
            Cells = Enumerable.Range(0, width * height).Select(cell => new CellState
            {
                Owner = cell % width <= x + 1 ? Own : Other
            }).ToArray(),
            Units = [new() { Id = Rover, Owner = Own, Cell = x + y * width, RemainingMovement = 8,
                Combatant = new() { Profile = new() { Id = Rover, Category = "infantry", Movement = 8,
                    MaxHealth = 20 }, Health = 20 } },
                new() { Id = Other, Owner = Other, Cell = width * height - 1, RemainingMovement = 8,
                    Combatant = new() { Profile = new() { Id = Rover, Category = "infantry", Movement = 8,
                        MaxHealth = 20 }, Health = 20 } }]
        };
    }

    internal string Dispatch(string action, int destination, bool large, bool reuse)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            if (action == "reset")
            {
                state = Create(large);
                state.Validate();
                optimized = reuse;
                range = null;
                return JsonSerializer.Serialize(new { state.Width, state.Height, cell = state.Units[0].Cell, boundary = state.Width / 2 + 1 }, Json);
            }
            using var validation = PlanningScope.BeginValidation(optimized);
            var rover = state.Units[0];
            if (action == "select")
            {
                range = WorldActions.Reachable(state, Rover, Rules);
                var cells = range.Keys.Where(cell => cell != rover.Cell && state.Units.All(unit => unit.Cell != cell)).ToArray();
                return JsonSerializer.Serialize(new { cells, coreMs = clock.Elapsed.TotalMilliseconds }, Json);
            }
            if (action != "move")
                throw new RuleViolation("fixture.command", "Unknown command");
            var previous = state;
            var change = WorldActions.MoveWithRange(state, state.Revision, Rover, destination, Rules, optimized ? range : null);
            state = change.State;
            range = null;
            int[] captured = Enumerable.Range(0, state.Cells.Count).Where(i => previous.Cells[i].Owner != state.Cells[i].Owner).ToArray();
            return JsonSerializer.Serialize(new { path = change.Movements.Single().Path, captured, coreMs = clock.Elapsed.TotalMilliseconds }, Json);
        }
        catch (RuleViolation error)
        {
            return JsonSerializer.Serialize(new { error = error.Message }, Json);
        }
    }
}
