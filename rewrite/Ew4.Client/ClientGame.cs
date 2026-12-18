using System.Text.Json;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

namespace Ew4.Client;

public sealed record ClientCommand(string Op = "", long Revision = -1, string? Scenario = null, string? Country = null,
    string? Unit = null, string? Target = null, int Cell = -1, string? Offer = null, string? Commander = null, string? Item = null, JsonElement? Tutorial = null, int Group = 0, int Slot = 0, int Mode = 0,
    IReadOnlyList<string>? LocalPlayers = null, string? Tag = null, IReadOnlyList<string>? TaggedCommanders = null, bool Delta = false,
    string? KnownVersion = null, string[]? Units = null, string? Policy = null, bool? AutoBattle = null, int[]? Goals = null,
    int? TaskId = null, string? Kind = null, int? Radius = null, int[]? Line = null, bool? DeployFirst = null, bool Compact = false, string? SecondaryTarget = null,
    string? Portrait = null, string? Marker = null, string? Texture = null, bool DeferMoveNavigation = false, ClientAidAmounts? Aid = null,
    string? ViewToken = null, int? AutoBattleTurns = null);
public sealed record ClientSlot(string Scenario, string? Country,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(SlotSessionJsonConverter))] byte[] Session, MovementHistoryState? MovementHistory = null, JsonElement? Tutorial = null,
    int Round = 0, DateTimeOffset? SavedAt = null, IReadOnlyList<string>? LocalPlayers = null, string? DisplayCountry = null,
    IReadOnlyList<int>? TechnologySnapshot = null, string? ModName = null, string? SaveIdentity = null,
    IReadOnlyDictionary<string, UnitProfile>? RuleProfiles = null);

// Both hosts serialize commands here, so rendering cannot bypass turn ownership or stale-state checks.
public sealed partial class ClientGame(ClientContent content, string saveDirectory, Func<DateTimeOffset>? clock = null,
    string modName = "原版", string? saveIdentity = null)
{
    // The inline slot adds an envelope around the session, which still applies
    // its own original 64-level read limit during checksum/rule validation.
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };
    private readonly object gate = new();
    private LegacyScenarioStart? game;
    private string? country;
    private JsonElement? tutorialCheckpoint;
    private bool storyRestored;
    private IReadOnlyDictionary<string, UnitProfile>? savedRuleProfiles;
    private readonly MovementHistory movementHistory = new();
    private WorldState? deliveredWorld, deltaBase;
    private IReadOnlyList<CellState>? deliveredCells;
    private long deliveredRevision = -1;
    private string? deliveredViewToken, pendingViewToken;
    private readonly record struct UnitViewFlags(string? Layer, bool Managed, bool CanAttack, bool? CanNavigateMove,
        int ObjectiveMarker, int Facing, string? CommanderDefinitionId, string? CommanderImage);
    private sealed record UnitView(UnitState Unit, UnitViewFlags Flags, IReadOnlyList<string>? OccupiedLayers, JsonElement Data);
    private Dictionary<string, UnitView> deliveredUnits = new(StringComparer.Ordinal);
    private Dictionary<string, UnitView>? pendingUnits;
    private bool viewBuilt;
    private WorldState? movementBase;
    private (WorldState World, string Unit, WorldMoveRules Rules, IReadOnlyDictionary<int, ReachableCell> Range)? movementPreview;
    private IReadOnlyList<WorldMovement> executedMovements = [];
    private readonly Dictionary<string, LegacyBattle> requestBattles = new(StringComparer.Ordinal);
    private LegacyBattle RequestBattle(string scenario)
    {
        if (!requestBattles.TryGetValue(scenario, out var battle))
            requestBattles.Add(scenario, battle = content.Battle(scenario));
        return battle;
    }
    private string Slot => Path.Combine(saveDirectory, "session.json");
    public string Dispatch(string path, string body)
    {
        using var queue = ClientRequestMetrics.Measure("clientQueue");
        lock (gate)
        {
            queue?.Dispose();
            using var execution = new WorldExecutionContext();
            try
            {
                deltaBase = null; pendingUnits = null; pendingViewToken = null; viewBuilt = false;
                if (path == "/api/action")
                {
                    var request = Command(body);
                    if (request.Op != "ai_batch" || !request.Compact) ClearPendingAiStep();
                    if (request.Delta && request.Op != "state"
                        && (request.ViewToken != null ? request.ViewToken == deliveredViewToken : request.Revision == deliveredRevision)
                        && game?.Session.World.ScenarioId == deliveredWorld?.ScenarioId) deltaBase = deliveredWorld;
                }
                else if (path != "/api/unit-navigation") ClearPendingAiStep();
                object result;
                using (ClientRequestMetrics.Measure("command"))
                result = path switch
                {
                    "/api/catalog" => new { build = typeof(ClientGame).Assembly.ManifestModule.ModuleVersionId.ToString("N"),
                        buildVariant = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Ew4.Android")
                            ?.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.FullName == "System.Reflection.AssemblyMetadataAttribute"
                                && a.ConstructorArguments[0].Value as string == "Ew4RuntimeAot")?.ConstructorArguments[1].Value as string is { } aot
                                ? aot == "true" ? "android-aot" : "android-jit" : "web-jit",
                        scenarios = content.Scenarios,
                        chapters = content.Chapters.Select(c => c with { Countries = c.Countries.Select(content.Countries.Canonical).ToArray() }),
                        presentations = content.Presentations.ToDictionary(p => p.Key, p => p.Value with {
                            Countries = p.Value.Countries.Select(content.Countries.Canonical).ToArray() }),
                        unlockedCampaigns = Account().UnlockedCampaigns, campaignStars = Account().CampaignStars,
                        conquestVictories = ConquestVictoryFlags(localMultiplayer: false),
                        localMultiplayerConquestVictories = ConquestVictoryFlags(localMultiplayer: true),
                        hasSave = File.Exists(Slot), extensionLayouts = content.Extensions.Layouts,
                        headquartersPresentation = content.Extensions.HeadquartersPresentation,
                        diplomacyPresentation = content.Diplomacy.Presentation,
                        commanderDialogues = content.Extensions.CommanderDialogues, countries = content.Countries.Countries,
                        countryAliases = content.Countries.Aliases, formationCounts = content.Extensions.FormationCounts },
                    "/api/country-registry" => new { schema = 1, countries = content.Countries.Countries, aliases = content.Countries.Aliases },
                    "/api/countries" => Countries(Command(body)),
                    "/api/conquest-preview" => content.ConquestPreview(Command(body).Scenario!),
                    "/api/local-players" => LocalPlayers(Command(body)),
                    "/api/headquarters" => Headquarters(),
                    "/api/commander-records" => CommanderRecordsView(),
                    "/api/portraits" => PortraitGallery(Command(body)),
                    "/api/item-textures" => ItemTextureGallery(Command(body)),
                    "/api/technology" => Technology(Command(body)),
                    "/api/objectives" => Objectives(Command(body)),
                    "/api/pause-objectives" => PauseObjectives(Command(body)),
                    "/api/diplomacy" => DiplomacyView(Command(body)),
                    "/api/deployment" => Deployment(Command(body)),
                    "/api/unit-info" => UnitInfo(Command(body)),
                    "/api/commander" => CommanderAction(Command(body)),
                    "/api/commerce" => Commerce(Command(body)),
                    "/api/items" => Consumables(Command(body)),
                    "/api/exchange" => Exchange(Command(body)),
                    "/api/start" => Start(Command(body)),
                    "/api/leave" => Leave(Command(body)),
                    "/api/action" => Action(Command(body)),
                    "/api/unit-navigation" => UnitNavigation(Command(body).Revision),
                    "/api/save" => Save(JsonSerializer.Deserialize<ClientCommand>(body, Json) ?? new()),
                    "/api/saves" => Saves(Command(body)),
                    "/api/load" => Load(JsonSerializer.Deserialize<ClientCommand>(body, Json) ?? new()),
                    _ => throw new RuleViolation("client.route", "Unknown command")
                };
                string response;
                using (ClientRequestMetrics.Measure("serialize"))
                    response = JsonSerializer.Serialize(new { ok = true, data = result, viewToken = viewBuilt ? pendingViewToken : null }, Json);
                if (viewBuilt)
                {
                    var presentedCells = WorldExecutionContext.CaptureCells(Require().Session.World.Cells);
                    deliveredWorld = Require().Session.World;
                    deliveredCells = presentedCells;
                    deliveredRevision = Require().Session.Revision;
                    deliveredViewToken = pendingViewToken;
                    deliveredUnits = pendingUnits!;
                    if (!ReferenceEquals(movementPreview?.World, deliveredWorld)) movementPreview = null;
                }
                return response;
            }
            catch (Exception error) when (error is RuleViolation or IOException or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or OverflowException)
            {
                if (path != "/api/unit-navigation") ClearPendingAiStep();
                return JsonSerializer.Serialize(new { ok = false, code = error is RuleViolation rule ? rule.Code : "client.failure", message = error.Message }, Json);
            }
            finally { requestBattles.Clear(); }
        }
    }
    private static ClientCommand Command(string body) => JsonSerializer.Deserialize<ClientCommand>(body, Json)
        ?? throw new RuleViolation("client.command", "Missing command payload");
    private object Countries(ClientCommand command) => content.Battle(command.Scenario!).Factions
        .Where(f => content.ConquestCountrySelectable(command.Scenario!, f)).Select(f => new { id = content.Countries.Canonical(f.CountryId), name = content.CountryName(f.CountryId), camp = f.Camp,
            flag = content.Country(f.CountryId)?.Flag ?? f.Variant, flagImage = content.Country(f.CountryId)?.FlagImage }).ToArray();
    private object Leave(ClientCommand command)
    {
        if (game != null && command.Revision != game.Session.Revision)
            throw new RuleViolation("client.stale", "State changed; refresh the command");
        game = null;
        country = null;
        tutorialCheckpoint = null;
        movementHistory.Clear();
        return new { left = true };
    }
    private object Start(ClientCommand command)
    {
        // Selection is a new-game rule. Loading an existing slot must keep its
        // recorded player even if the author later narrows the selection list.
        content.ValidateConquestCountrySelection(command.Scenario!, command.Country);
        ValidateLocalSelection(command);
        if (!CampaignProgress.Accessible(content, Account(), command.Scenario!))
            throw new RuleViolation("campaign.locked", "请先完成对应黄圈目标并赢得战役，解锁此隐藏关卡");
        var next = content.Start(command.Scenario!, command.Country, Account(), command.LocalPlayers);
        next = next with { Session = SettleBattle(next.Session with { BattleId = Guid.NewGuid().ToString("N") }, turnRules: next.Rules.Turns) };
        StoreAccount(next.Session.Account);
        game = next; country = command.Country;
        savedRuleProfiles = RuleProfiles(next.Session.World);
        storyRestored = false;
        tutorialCheckpoint = null;
        movementHistory.Reset(next.Session.World);
        AutoSave();
        return View();
    }
    private object Load(ClientCommand command)
    {
        ClientSlot slot;
        using (ClientRequestMetrics.Measure("load.readSlot")) slot = ReadSlot(SavePath(command.Slot, command.Mode, true));
        if (slot.SaveIdentity != null && slot.SaveIdentity != saveIdentity)
            throw new RuleViolation("save.mod", "此存档属于其他Mod或逻辑版本，请先切换对应Mod");
        LegacyScenarioStart start;
        using (ClientRequestMetrics.Measure("load.prepareScenario"))
            start = content.Start(slot.Scenario, slot.Country, localPlayers: slot.LocalPlayers, technologySnapshot: slot.TechnologySnapshot);
        GameSession state;
        bool migratedContent = false;
        using var decodeDiagnostic = ClientRequestMetrics.Measure("load.decodeSession");
        try
        {
            state = SessionSave.Decode(slot.Session, new(start.Session.ContentRevision, start.Session.World.ContentRevision, start.Session.Account.ContentRevision));
        }
        catch (RuleViolation error) when (error.Code == "save.content_revision")
        {
            state = ReadCompatibleSession(slot, start);
            migratedContent = true;
        }
        decodeDiagnostic?.Dispose();
        using var restoreDiagnostic = ClientRequestMetrics.Measure("load.restoreRules");
        state = RefreshSavedProfiles(state, slot.RuleProfiles);
        savedRuleProfiles = slot.RuleProfiles == null && migratedContent ? null : RuleProfiles(state.World);
        bool upgradedCapacity = JsonSerializer.Serialize(state.World.ArmyCapacity, Json)
            != JsonSerializer.Serialize(start.Session.World.ArmyCapacity, Json);
        if (JsonSerializer.Serialize(state.World.UnitLayers, Json) != JsonSerializer.Serialize(start.Session.World.UnitLayers, Json))
            throw new RuleViolation("layers.save", "Saved unit layers do not match the active Mod");
        if (JsonSerializer.Serialize(state.World.Construction, Json) != JsonSerializer.Serialize(start.Session.World.Construction, Json))
            throw new RuleViolation("construction.save", "Saved construction rules do not match the active Mod");
        state = state with { World = ScenarioArmyContent.Prepare(content,
            state.World with { ArmyCapacity = start.Session.World.ArmyCapacity?.Copy() }, start.Rules.Commanders) };
        state = state with { World = content.PrepareRuntimeContent(state.World, start.Rules) };
        if (content.Scenarios.Single(s => s.Id == slot.Scenario).Mode == 2 && state.World.Demands == null)
            state = state with { World = state.World with { Demands = new DemandState { Legacy = true,
                Rules = (start.Session.World.Demands?.Rules ?? new DemandRules()) with { } } } };
        if (start.Session.World.Jurisdictions != null)
        {
            if (state.World.Jurisdictions == null)
                state = state with { World = state.World with { Jurisdictions = start.Session.World.Jurisdictions.Copy() with { CenterCaptureVersion = 0 } } };
            state = state with { World = JurisdictionClaims.UpgradeCapturedDistricts(state.World, start.Session.World) };
        }
        if (state.World.Provocations == null && state.World.Outcome == BattleOutcome.Continue)
            state = state with { World = state.World with { Provocations = start.Session.World.Provocations,
                DiplomacyNeutralCamps = start.Rules.Turns.NeutralCamps.ToArray() } };
        if (state.World.LocalMultiplayer is { WinnerFaction: null, ShareAlliedVictory: false } local
            && start.Session.World.LocalMultiplayer?.ShareAlliedVictory == true)
        {
            state = state with { World = state.World with { LocalMultiplayer = local with {
                ShareAlliedVictory = true,
                InitialObjectiveOwner = local.InitialObjectiveOwner == null ? null : start.Session.World.LocalMultiplayer.InitialObjectiveOwner } } };
            state = state with { World = LocalMultiplayerGame.Resolve(state.World, start.Rules.Turns.Victory) };
        }
        var installationRepair = WorldSupportActions.RemoveIllegalSeaInstallations(state.World, start.Rules.Installations.Values);
        bool repairedInstallations = !ReferenceEquals(installationRepair.State, state.World);
        if (repairedInstallations) state = SessionActions.CommitWorld(state, state.Revision, installationRepair).State;
        var recovery = WorldTurns.RecoverDefeatedFaction(state.World, start.Rules.Turns);
        bool recovered = !ReferenceEquals(recovery.State, state.World);
        if (recovered) state = SessionActions.CommitWorld(state, state.Revision, recovery).State;
        var profile = Account();
        var unlocks = profile.UnlockedCampaigns.Union(state.Account.UnlockedCampaigns, StringComparer.Ordinal).ToArray();
        bool refreshedAccount = profile.Revision > state.Account.Revision;
        var technologyAccount = refreshedAccount ? profile : state.Account;
        var technology = content.CampaignTechnologySnapshot(slot.Scenario, technologyAccount);
        bool refreshedTechnology = technology != null && !technology.SequenceEqual(start.TechnologySnapshot!);
        if (refreshedTechnology)
        {
            var updatedStart = content.Start(slot.Scenario, slot.Country, technologyAccount, slot.LocalPlayers);
            state = CampaignRecruitmentMigration.Refresh(state, start.Session, updatedStart.Session);
            state = state with { ContentRevision = updatedStart.Session.ContentRevision,
                World = state.World with { ContentRevision = updatedStart.Session.World.ContentRevision } };
            start = updatedStart;
        }
        if (refreshedAccount) state = BattleEquipment.SynchronizeAccount(state, profile, start.Rules.Roster);
        if (!state.Account.UnlockedCampaigns.SequenceEqual(unlocks))
            state = state with { Account = state.Account with { Revision = checked(Math.Max(profile.Revision, state.Account.Revision) + 1), UnlockedCampaigns = unlocks } };
        state = SettleBattle(state, turnRules: start.Rules.Turns);
        restoreDiagnostic?.Dispose();
        using (ClientRequestMetrics.Measure("load.validate")) state.Validate();
        using (ClientRequestMetrics.Measure("load.storeAccount")) StoreAccount(state.Account);
        game = start with { Session = state, Notices = (recovered ? recovery.Notices : start.Notices).Concat(installationRepair.Notices).ToArray() }; country = slot.Country;
        storyRestored = StoryPlayback.Current(state.World) != null;
        tutorialCheckpoint = slot.Tutorial;
        if (migratedContent || recovered || upgradedCapacity || repairedInstallations || refreshedAccount || refreshedTechnology) movementHistory.Reset(state.World);
        else movementHistory.Load(slot.MovementHistory, state.World);
        using (ClientRequestMetrics.Measure("load.autoSave")) AutoSave();
        using (ClientRequestMetrics.Measure("load.view")) return View();
    }
    private object Save(ClientCommand command)
    {
        var current = Require();
        string path = SavePath(command.Slot, command.Mode);
        if(command.Mode != 0 && content.Scenarios.Single(s => s.Id == current.Session.World.ScenarioId).Mode != command.Mode)
            throw new RuleViolation("save.mode", "Save mode does not match the current game");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        tutorialCheckpoint = command.Tutorial;
        SessionSave.Prepared prepared;
        using (ClientRequestMetrics.Measure("save.encodeSession")) prepared = SessionSave.Prepare(current.Session);
        using var encoded = prepared;
        var slot = new ClientSlot(current.Session.World.ScenarioId, country, [], movementHistory.Save(), tutorialCheckpoint,
            current.Session.World.Round, DateTimeOffset.Now, current.Session.World.LocalMultiplayer?.HumanFactions,
            FactionCountries(current.Session.World).GetValueOrDefault(current.Session.PlayerFaction), current.TechnologySnapshot, modName, saveIdentity,
            savedRuleProfiles == null ? null : RuleProfiles(current.Session.World));
        string temporary = path + ".tmp";
        using (ClientRequestMetrics.Measure("save.writeAndFlush"))
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None)) { WriteGeneratedSlot(stream, slot, encoded.WriteTo); stream.Flush(true); }
        using (ClientRequestMetrics.Measure("save.replace"))
        { if (File.Exists(path)) File.Replace(temporary, path, path + ".bak"); else File.Move(temporary, path); }
        return new { saved = true };
    }
    private LegacyScenarioStart Require() => game ?? throw new RuleViolation("client.no_session", "No game is open");
    private object Action(ClientCommand command)
    {
        var current = Require(); var session = current.Session; var world = session.World; var rules = current.Rules;
        // A progress query reads only the job's published record. Do not rebuild
        // script capability/world proofs or planning scopes for an owned job.
        if (command.Op == "ai_batch" && command.Compact && !RoundLegacyCompact && pendingFactionBatch?.IsFrom(world) == true)
        {
            if (command.Revision != session.Revision) throw new RuleViolation("client.stale", "State changed; refresh the command");
            return AiBatch(true);
        }
        using var isolated = PlanningScope.BeginIsolatedExecution(world, content.Extensions.Bus, rules.Ai,
            rules.Production[world.ActiveFaction], rules.Turns, rules.Battle);
        if (command.Op == "state") return View();
        if (command.Revision != session.Revision) throw new RuleViolation("client.stale", "State changed; refresh the command");
        // Story/event confirmation can resume a turn and reconcile conditions
        // during Commit. Include branches returning before ordinary unit actions.
        using var actionConditions = content.Extensions.Bus.Scripts is ExtensionScriptRuntime
            ? content.Extensions.Bus.Scripts.BeginScenarioConditionBatch() : null;
        if (command.Op is "story_next" or "story_choice" or "story_skip")
        {
            var advanced = StoryPlayback.Advance(world, command.Offer!, command.Tag!, command.Op == "story_choice" ? command.Target : null,
                command.Op == "story_skip", content.Extensions.Bus.Scripts);
            if (!advanced.Notices.Any(n => n.Kind == "story.completed"))
            {
                long revision = checked(session.Revision + 1);
                game = current with { Session = session with { World = advanced.State, Revision = revision }, Notices = advanced.Notices };
                storyRestored = false;
                return new { presentationOnly = true, baseRevision = session.Revision, revision, story = StoryView(advanced.State) };
            }
            if (advanced.State.PendingDialogue == null && advanced.State.Phase is not (TurnPhase.Active or TurnPhase.Finished))
            {
                var resumed = WorldTurns.Resume(advanced.State, advanced.State.Revision, rules.Turns);
                advanced = new(resumed.State, advanced.Notices.Concat(resumed.Notices).ToArray());
            }
            Commit(advanced, autoSave: false); storyRestored = false; AutoSave(); return View();
        }
        if (StoryPlayback.Current(world) != null) throw new RuleViolation("story.pending", "请先完成当前剧情");
        if (command.Op == "order_response")
        {
            Commit(CommandOrders.Respond(world, world.Revision, command.Mode == 1, content.Extensions.Bus, rules.Movement, rules.Battle));
            AutoSave(); return View();
        }
        if (world.PendingOrderAction != null && command.Op != "select") throw new RuleViolation("orders.reaction", "请先决定是否发动被动技能");
        if (command.Op == "ai_batch") return AiBatch(command.Compact);
        var active = world.Factions.Single(f => f.Id == world.ActiveFaction);
        if (command.Op.StartsWith("player_ai_", StringComparison.Ordinal)) return PlayerAiAction(command);
        if (command.Op == "select") return Selection(command.Cell, command.Unit);
        if (command.Op == "event_choice")
        {
            var chosen = ScenarioRules.Choose(world, world.Revision, command.Offer!, command.Target!, content.Extensions.Bus.Scripts);
            if (chosen.State.PendingDialogue == null && chosen.State.Phase is not (TurnPhase.Active or TurnPhase.Finished))
            {
                var resumed = WorldTurns.Resume(chosen.State, chosen.State.Revision, rules.Turns);
                chosen = new(resumed.State, chosen.Notices.Concat(resumed.Notices).ToArray());
            }
            Commit(chosen); AutoSave(); return View();
        }
        if (command.Op == "dialogue")
        {
            if (world.PendingDialogue == null) throw new RuleViolation("client.dialogue", "No dialogue is waiting");
            WorldChange change = world.Phase is TurnPhase.Active or TurnPhase.Finished
                ? new(WorldEvents.Acknowledge(world, world.PendingDialogue) with { Revision = checked(world.Revision + 1) }, Array.Empty<WorldNotice>())
                : WorldTurns.Resume(world, world.Revision, rules.Turns, world.PendingDialogue);
            Commit(change); return View();
        }
        if (command.Op == "ai")
        {
            if (active.Human && active.Id == session.PlayerFaction && (PlayerAi.Pending(world) || PlayerAi.Automatic(world)))
            {
                var combatView = AdvancePlayerAi();
                return View(world, combat: combatView);
            }
            if (active.Human || world.PendingDialogue != null) throw new RuleViolation("client.ai_turn", "AI does not own the active turn");
            var production = rules.Production[active.Id];
            using var transaction = PlanningScope.BeginContentStep(content.Extensions.Bus,
                rules.Ai, production, rules.Turns, rules.Battle);
            var plan = WorldAi.PlanStep(world, rules.Ai, production, rules.Turns);
            var combat = AiCombat(world, plan);
            Commit(WorldAi.ExecuteStep(world, plan, rules.Ai, production, rules.Turns, rules.Battle)); return View(world, combat: combat);
        }
        if (active.Id != session.PlayerFaction || !active.Human) throw new RuleViolation("client.player_turn", "Player does not own the active turn");
        if (PlayerAi.Pending(world)) throw new RuleViolation("player_ai.ending", "请先停止执行再操作单位");
        if (command.Op is "declare_war" or "demand_surrender" or "purchase_surrender" or "send_aid") return DiplomacyAction(command);
        if (command.Op is "equip" or "unequip")
        {
            CommitSession(BattleEquipment.Change(session, session.Revision, command.Unit!, command.Commander!, command.Item!, command.Op == "equip", rules.Roster));
            movementHistory.Reset(game!.Session.World);
            AutoSave();
            return View();
        }
        if (command.Op == "use_item")
        {
            var itemRules = content.Catalogs.Items.Rules();
            var change = ConsumableItems.Use(session, session.Revision, command.Unit!, command.Item!, itemRules, rules.Training, content.Extensions.Bus);
            CommitSession(change, command.Unit);
            movementHistory.Reset(game!.Session.World);
            AutoSave();
            return View(suppliedUnit: itemRules.Definitions[command.Item!].Equipment.Effect == "ew4.item_effect.8" ? command.Unit : null);
        }
        if (command.Op == "undo")
        {
            var undo = movementHistory.Undo(world, command.Unit);
            string unit = undo.Change.Notices[0].Subject;
            Commit(undo.Change);
            return View(null, new[] { new { unit, path = undo.Path, instant = true } });
        }
        if (command.Op == "deploy")
        {
            var change = RosterDeployment.Deploy(session, session.Revision, command.Unit!, command.Commander!, rules.Roster);
            CommitSession(change, command.Unit);
            AutoSave();
            return View();
        }
        if (command.Op == "hire")
        {
            var hired = SessionActions.DeployTavern(session, session.Revision, command.Unit!, command.Offer!, rules.Tavern);
            CommitSession(hired, command.Unit);
            AutoSave();
            return View();
        }
        // The built-in Lua runtime reads snapshots and returns effects as data.
        using var validation = command.Op is "move" or "attack" or "skill" or "end" ? PlanningScope.BeginValidation(
            content.Extensions.Bus.Scripts is null or ExtensionScriptRuntime
            && rules.Movement.Extensions?.Scripts is null or ExtensionScriptRuntime
            && rules.Movement.Victory.Scripts is null or ExtensionScriptRuntime
            && rules.Turns.Extensions?.Scripts is null or ExtensionScriptRuntime
            && rules.Turns.Victory.Scripts is null or ExtensionScriptRuntime
            && rules.Battle.Combat.Extensions?.Scripts is null or ExtensionScriptRuntime
            && rules.Battle.Victory.Scripts is null or ExtensionScriptRuntime
            && PlanningScope.CanQueryWorld(world)) : null;
        BattlePreview? preview = null;
        if (command.Op == "attack")
        {
            using var phase = ClientRequestMetrics.Measure("attackPreview");
            preview = WorldBattle.Preview(world, world.Revision, command.Unit!, command.Target!, rules.Battle);
        }
        WorldChange action;
        using (ClientRequestMetrics.Measure("execute"))
        action = command.Op switch
        {
            "skill" => WorldSkillActions.Execute(world, world.Revision, command.Unit!, command.Offer!, command.Target, content.Extensions.Bus, rules.Movement,
                command.Cell < 0 ? null : command.Cell, command.Units, command.SecondaryTarget,rules.Battle),
            "move" => WorldActions.MoveWithRange(world, world.Revision, command.Unit!, command.Cell, rules.Movement,
                movementPreview is { } previewRange && ReferenceEquals(previewRange.World, world) && previewRange.Unit == command.Unit
                    && ReferenceEquals(previewRange.Rules, rules.Movement) ? previewRange.Range : null),
            "disband" => WorldDisband.Execute(world, world.Revision, command.Unit!, DisbandConfiguration()),
            "attack" => WorldBattle.Attack(world, world.Revision, command.Unit!, command.Target!, rules.Battle),
            "end" => PlayerAi.BeginEnd(world, world.Revision, rules.Turns, rules.Ai),
            "train" => WorldImprovements.Train(world, world.Revision, command.Unit!, rules.Training),
            "upgrade" => WorldImprovements.UpgradeBuilding(world, world.Revision, command.Cell, rules.Upgrades),
            "transport" => WorldSupportActions.BuyTransport(world, world.Revision, command.Unit!, rules.Transport),
            "installation" => WorldSupportActions.BuildInstallation(world, world.Revision, command.Unit!, rules.Installations[command.Offer!]),
            "building" => WorldConstruction.Build(world, world.Revision, command.Unit!, command.Offer!, content.Extensions.Bus),
            "recruit" => WorldActions.Recruit(world, world.Revision, command.Cell, "client.unit." + world.Revision, rules.Recruitment[active.Id][command.Offer!], content.Extensions.Bus),
            _ => throw new RuleViolation("client.command", "Unknown action")
        };
        int[]? movedPath = command.Op == "move" ? action.Movements.Single(m => m.Unit == command.Unit).Path.ToArray() : null;
        // Revision and the player-control action stamp are outside the script's query API.
        bool scenarioChecked = movedPath != null && ReferenceEquals(action.ScenarioCheckedState, action.State)
            && content.Extensions.Bus.Scripts is null or ExtensionScriptRuntime
            && ReferenceEquals(rules.Movement.Extensions?.Scripts, content.Extensions.Bus.Scripts);
        if (command.Op != "end") action = action with { State = PlayerAi.MarkAction(action.State,
            command.Unit ?? world.Units.FirstOrDefault(u => u.Owner == active.Id && u.Cell == command.Cell)?.Id) };
        Commit(action, scenarioChecked: scenarioChecked);
        if (movedPath != null)
            movementHistory.RecordObserved(world, game!.Session.World, command.Unit!, movedPath, game.Notices,
                Changes(world, game.Session.World));
        if (command.Op == "attack") movementHistory.Attack(command.Unit!);
        if (command.Op == "skill") movementHistory.Reset(action.State);
        if (command.Op == "disband") { movementHistory.Forget(command.Unit!); AutoSave(); }
        return View(world, combat: preview == null || action.State.PendingOrderAction != null ? null : new { attacker = preview.Attacker, defender = preview.Defender, counterattack = preview.Main.Counterattack,
            attackLayer = WorldUnitLayers.AttackLayer(world, world.Units.Single(u => u.Id == preview.Attacker), world.Units.Single(u => u.Id == preview.Defender)),
            counterLayer = WorldUnitLayers.AttackLayer(world, world.Units.Single(u => u.Id == preview.Defender), world.Units.Single(u => u.Id == preview.Attacker), true),
            damage = preview.Main.DefenderDamage, counterDamage = preview.Main.AttackerDamage,
            critical = preview.Main.OffensiveProc && !preview.Main.DefensiveProc, counterCritical = false,
            offensiveProc = preview.Main.OffensiveProc, defensiveProc = preview.Main.DefensiveProc,
            splashTarget = preview.SplashTarget, splashDamage = preview.SplashDamage },
            deferMoveNavigation: movedPath != null && command.DeferMoveNavigation);
    }
    private WorldChange PrepareChange(WorldChange change, bool scenarioChecked = false) =>
        PrepareChangeFrom(Require().Session.World, change, scenarioChecked);

    private WorldChange PrepareChangeFrom(WorldState previousWorld, WorldChange change, bool scenarioChecked = false, LegacyScenarioStart? captured = null)
    {
        using var phase = ClientRequestMetrics.Measure("eventsAndReconcile");
        var current = captured ?? Require();
        var scripts = content.Extensions.Bus.Scripts;
        if (!scenarioChecked && ReferenceEquals(change.ScenarioCheckedState, change.State)
            && scripts is null or ExtensionScriptRuntime
            && ReferenceEquals(current.Rules.Movement.Extensions?.Scripts, scripts)
            && ReferenceEquals(current.Rules.Ai.Movement.Extensions?.Scripts, scripts)
            && ReferenceEquals(current.Rules.Battle.Combat.Extensions?.Scripts, scripts))
        {
            scenarioChecked = true;
            RuleMetrics.Count("execution.scenario.unchangedActionReuse");
        }
        var scenarioChange = scenarioChecked
            ? new WorldChange(change.State, Array.Empty<WorldNotice>())
            : ScenarioRules.Evaluate(change.State, scripts);
        change = new(scenarioChange.State, change.Notices.Concat(scenarioChange.Notices).ToArray());
        bool dispatchEvents = content.Extensions.Bus.Skills.Count > 0 || content.Extensions.Bus.Statuses.Count > 0;
        bool changedDiplomacy = change.Notices.Any(n => n.Kind is "diplomacy.war" or "diplomacy.accepted" or "diplomacy.refused");
        if (dispatchEvents || changedDiplomacy || current.Rules.Turns.Victory.Custom != null || change.State.ScenarioEvents.Count > 0)
        {
            var world = change.State;
            if (dispatchEvents)
            {
                var facts = Changes(previousWorld, world);
                var previousIds = facts == null ? previousWorld.Units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal) : null;
                foreach (string id in facts?.AddedUnits ?? world.Units.Where(u => !previousIds!.Contains(u.Id)).Select(u => u.Id).ToArray())
                    world = content.Extensions.Bus.Dispatch(world, "unit.recruited", id, new Ew4Random(world.RandomState));
                foreach (var notice in change.Notices.Where(n => n.Kind is "unit.destroyed" or "battle.damage"))
                    if ((facts?.OldUnits.GetValueOrDefault(notice.Subject)
                        ?? previousWorld.Units.FirstOrDefault(u => u.Id == notice.Subject)) is UnitState before)
                        world = content.Extensions.Bus.Dispatch(world, notice.Kind == "unit.destroyed" ? "unit.destroyed" : "unit.damaged",
                            before.Id, new Ew4Random(world.RandomState), eventSource: before);
            }
            bool needsScenarioCheck = !ReferenceEquals(world, scenarioChange.State) || scenarioChange.Notices.Count != 0
                || scripts is not (null or ExtensionScriptRuntime);
            var scenarioEvents = needsScenarioCheck ? ScenarioRules.Evaluate(world, scripts) : scenarioChange;
            world = scenarioEvents.State;
            if (scenarioEvents.Notices.Count != 0)
                change = change with { Notices = change.Notices.Concat(scenarioEvents.Notices).ToArray() };
            if ((changedDiplomacy || current.Rules.Turns.Victory.Custom != null || world.ScenarioEvents.Count > 0) && world.Outcome == BattleOutcome.Continue && world.PendingDialogue == null)
            {
                var outcome = WorldVictory.Evaluate(world, current.Rules.Turns.PlayerCamp!, current.Rules.Turns.Victory, current.Rules.Turns.NeutralCamps);
                if (outcome != BattleOutcome.Continue) world = world with { Outcome = outcome, Phase = TurnPhase.Finished };
            }
            change = change with { State = world };
        }
        var handoff = WorldTurns.CompleteOpeningHandoff(change.State, current.Rules.Turns);
        if (!ReferenceEquals(handoff.State, change.State))
            change = change with { State = handoff.State, Notices = change.Notices.Concat(handoff.Notices).ToArray() };
        var recovery = WorldTurns.RecoverDefeatedFaction(change.State, current.Rules.Turns);
        if (!ReferenceEquals(recovery.State, change.State))
            change = change with { State = recovery.State, Notices = change.Notices.Concat(recovery.Notices).ToArray() };
        return change with { State = PlanningScope.WithRevision(DemandDiplomacy.Initialize(PlayerAi.Reconcile(
            LocalMultiplayerGame.Resolve(change.State, current.Rules.Turns.Victory))), checked(previousWorld.Revision + 1)) };
    }
    private void Commit(WorldChange change, bool autoSave = true, bool scenarioChecked = false)
    {
        using var phase = ClientRequestMetrics.Measure("commit");
        using var attribution = RuleMetrics.Attribute("commit");
        var current = Require();
        movementBase = current.Session.World; executedMovements = change.Movements;
        change = PrepareChange(change, scenarioChecked);
        var session = SessionActions.CommitWorld(current.Session, current.Session.Revision, change);
        InstallSession(current, session.State, change.Notices, autoSave);
    }
    private void CommitSession(SessionChange change, string? playerUnit = null)
    {
        var current = Require();
        if (playerUnit != null) change = change with { State = change.State with { World = PlayerAi.MarkAction(change.State.World, playerUnit) } };
        var world = PrepareChange(new(change.State.World, change.Notices));
        var next = SessionActions.SyncPlayer(change.State with { World = world.State });
        next.Validate();
        InstallSession(current, next, world.Notices);
    }
    private void InstallSession(LegacyScenarioStart current, GameSession next, IReadOnlyList<WorldNotice> notices, bool autoSave = true)
    {
        ClearPendingAiStep();
        using var phase = ClientRequestMetrics.Measure("sessionInstall");
        var settled = SettleBattle(next, current.Session.World);
        StoreAccount(settled.Account);
        game = current with { Session = settled, Notices = notices };
        movementHistory.Observe(next.World);
        var changes = Changes(current.Session.World, next.World);
        if (MovementHistory.EventTriggered(current.Session.World, next.World, notices, changes)
            || next.World.ScenarioChoices.Count != current.Session.World.ScenarioChoices.Count
            || next.PlayerFaction != current.Session.PlayerFaction) movementHistory.Invalidate(next.World);
        if(autoSave && (next.World.Round != current.Session.World.Round || next.World.ActiveFaction != current.Session.World.ActiveFaction || next.World.Outcome != current.Session.World.Outcome
            || next.PlayerFaction != current.Session.PlayerFaction
            || next.World.PendingDialogue != current.Session.World.PendingDialogue
                && (next.World.ScenarioEvents.Count > 0 || next.World.Phase == TurnPhase.Finished)))
            AutoSave();
    }
    private WorldChangeFacts? Changes(WorldState before, WorldState after)
    {
        bool safe = PlanningScope.Queries(before) != null && PlanningScope.Queries(after) != null;
        return safe ? WorldExecutionContext.Compare(before, after) : null;
    }
    private object Selection(int cell, string? unitId = null)
    {
        var current = Require(); var world = current.Session.World;
        using var validation = PlanningScope.BeginValidation(content.Extensions.Bus.Scripts is null or ExtensionScriptRuntime
            && current.Rules.Movement.Extensions?.Scripts is null or ExtensionScriptRuntime);
        if (cell < 0 || cell >= world.Cells.Count) throw new RuleViolation("map.cell", "Cell outside map");
        bool ready = world.Phase == TurnPhase.Active && world.PendingDialogue == null && world.ActiveFaction == current.Session.PlayerFaction;
        var occupants = world.Units.Where(u => u.Cell == cell).ToArray();
        var unit = unitId != null ? occupants.SingleOrDefault(u => u.Id == unitId)
            ?? throw new RuleViolation("selection.unit", "Selected unit is not at this cell")
            : WorldUnitLayers.Enabled(world) ? occupants.OrderBy(u => WorldUnitLayers.Air(world, u)).FirstOrDefault() : occupants.FirstOrDefault();
        var offers = ready ? WorldActions.AvailableRecruitment(world, cell, current.Rules.Recruitment[world.ActiveFaction].Values.ToArray())
            .Select(o => new { o.Id, profile = o.Template?.Profile.Id, Cost=WorldActions.RecruitmentCost(world,cell,o,content.Extensions.Bus) }).ToArray() : [];
        var occupied = world.Units.Select(u => u.Cell).ToHashSet();
        int[] range = [];
        movementPreview = null;
        if (ready && unit?.Owner == world.ActiveFaction)
        {
            var rules = current.Rules.Movement;
            var reachable = WorldActions.Reachable(world, unit.Id, rules);
            if (rules.Extensions?.Scripts is null or ExtensionScriptRuntime)
                movementPreview = (world, unit.Id, rules, reachable);
            range = reachable.Keys.Where(c => c != unit.Cell && (WorldUnitLayers.Enabled(world)
                ? WorldUnitLayers.HasSpace(world, unit.Combatant.Profile, unit.Owner, c, unit.Id) : !occupied.Contains(c))).ToArray();
        }
        var attackTargets = ready && unit?.Owner == world.ActiveFaction ? AttackTargets(world, unit, current.Rules.Movement.Extensions).ToArray() : [];
        var targets = attackTargets.Select(u => u.Cell).ToArray();
        var disbandRules = DisbandConfiguration();
        var refund = ready && unit != null && WorldDisband.CanDisband(world, unit.Id, disbandRules)
            ? WorldDisband.Refund(unit, disbandRules.RecruitmentCosts[unit.Combatant.Profile.Id]) : null;
        var trainingQuote = ready && unit?.Owner == world.ActiveFaction
            ? ActionQuote(() => WorldImprovements.TrainingCost(world, unit.Id, current.Rules.Training)) : null;
        var upgradeQuote = ready ? ActionQuote(() => WorldImprovements.BuildingUpgradeCost(world, cell, current.Rules.Upgrades)) : null;
        var transportQuote = ready && unit?.Owner == world.ActiveFaction
            ? ActionQuote(() => WorldSupportActions.TransportCost(world, unit.Id, current.Rules.Transport)) : null;
        var installationOffers = ready && unit?.Owner == world.ActiveFaction ? current.Rules.Installations
            .Select(p => new { id = p.Key, kind = p.Value.Kind,
                name = content.Catalogs.Cards.Cards.Values.Single(c => c.Id == p.Key).Name,
                quote = ActionQuote(() => WorldSupportActions.InstallationCost(world, unit.Id, p.Value)) })
            .Where(p => p.quote != null).ToArray() : [];
        var buildingOffers = ready && unit != null && world.Construction?.Enabled == true ? world.Construction.Buildings
            .Where(p => WorldConstruction.CanBuild(world, unit.Id, p.Key, false, checkAction: false))
            .Select(p => new { id = p.Key, kind = p.Key, name = p.Value.Name, image = p.Value.Levels[0].Image,
                constructionTurns = p.Value.Levels[0].ConstructionTurns,
                available = WorldConstruction.CanBuild(world, unit.Id, p.Key, extensions: content.Extensions.Bus),
                unavailableReason = unit.Acted ? "本回合已行动，下一所属方回合可施工。" : null,
                quote = ActionQuote(() => WorldConstruction.Cost(world, unit, p.Key, content.Extensions.Bus)) }).ToArray() : [];
        string? disbandWarning = refund != null && unit!.Combatant.Profile.Category == "fort"
            && current.Rules.Recruitment[world.ActiveFaction].Values.Any(o => o.Template?.Profile.Category == "fort"
                && o.PerTurnLimit.HasValue && world.Factions.Single(f => f.Id == world.ActiveFaction)
                    .TurnUses.GetValueOrDefault(o.TurnGroup) >= o.PerTurnLimit.Value)
            ? "解散后本回合内不能再建造要塞。" : null;
        return new { cell, range, targets, offers, disband = refund, disbandWarning,
            occupants = WorldUnitLayers.Enabled(world) ? occupants.Select(u => new { u.Id, layer = WorldUnitLayers.Layer(world, u.Combatant.Profile) }).ToArray() : [],
            targetUnits = attackTargets.Select(u => u.Id).ToArray(),
            actionQuotes = new { train = trainingQuote, upgrade = upgradeQuote, transport = transportQuote },
            items = ready && unit?.Owner == world.ActiveFaction && unit.Combatant.ConstructionTurns == 0,
            skills = ready && unit?.Owner == world.ActiveFaction ? ActiveSkills(world, unit) : [],
            tavern = ready && world.Cells[cell].Owner == world.ActiveFaction && Service(cell) == "bar",
            shop = ready && world.Cells[cell].Owner == world.ActiveFaction && Service(cell) == "shop",
            market = ready && world.Cells[cell].Owner == world.ActiveFaction && Service(cell) == "trade",
            upgrade = ready && WorldImprovements.CanUpgradeBuilding(world, cell, current.Rules.Upgrades),
            deploy = ready && unit?.Owner == world.ActiveFaction && unit.CommanderId == null
                && RosterDeployment.CanDeployAny(current.Session, unit.Id, current.Rules.Roster),
            unit = unit?.Id, installationOffers, buildingOffers, installations = installationOffers.Where(p => p.quote!.Affordable).Select(p => p.id).ToArray(),
            undo = ready && unit != null && movementHistory.Available(world, unit.Id) != null,
            transport = ready && unit?.Owner == world.ActiveFaction && WorldSupportActions.CanBuyTransport(world, unit.Id, current.Rules.Transport) };
    }
    private static IEnumerable<UnitState> AttackTargets(WorldState world, UnitState unit, RuleEventBus? bus)
    {
        var map = new HexMap(world.Width, world.Height);
        int maximumRange = CommandOrders.MaximumRange(world, unit, bus);
        return world.Units.Where(target => !WorldDiplomacy.Allied(world, target.Owner, unit.Owner)
            && WorldUnitLayers.CanAttack(world, unit, target)
            && AttackLegality.Check(true, true, unit.Combatant.ConstructionTurns, unit.Acted, unit.Morale.Effective,
                map.Distance(unit.Cell, target.Cell), unit.Combatant.Profile.MinimumRange, maximumRange) == AttackBlock.None);
    }
    private static bool CanNavigate(GameSession session) => session.World.Phase == TurnPhase.Active
        && session.World.ActiveFaction == session.PlayerFaction && session.World.PendingDialogue == null;

    private object UnitNavigation(long revision)
    {
        var current = Require();
        var session = current.Session;
        if (revision != session.Revision) throw new RuleViolation("client.stale", "State changed; refresh the command");
        IReadOnlyCollection<string> units = CanNavigate(session)
            ? WorldActions.MovableUnits(session.World, session.PlayerFaction, current.Rules.Movement) : [];
        return new { revision, units };
    }

    private object View(WorldState? previous = null, object? movementOverride = null, object? combat = null, WorldState? cellDeltaFrom = null,
        string? suppliedUnit = null, bool deferMoveNavigation = false)
    {
        using var phase = ClientRequestMetrics.Measure("view");
        var current = Require(); var session = current.Session; var world = session.World;
        cellDeltaFrom ??= deltaBase;
        var battle = RequestBattle(world.ScenarioId);
        var factionColors = battle.Factions.Select((source, index) => (source, index))
            .ToDictionary(p => LegacyScenarioInitialization.FactionId(world.ScenarioId, p.index, p.source), p => p.source.Color);
        var factionSources = battle.Factions.Select((source, index) => (source, index))
            .ToDictionary(p => LegacyScenarioInitialization.FactionId(world.ScenarioId, p.index, p.source), p => p.source);
        var unitVariants = factionSources.ToDictionary(p => p.Key, p => p.Value.Variant);
        var countryIds = FactionCountries(world);
        var visualVariants = factionSources.ToDictionary(p => p.Key, p => content.Country(p.Value.CountryId)?.VisualVariant
            ?? content.Country(p.Value.CountryId)?.UnitVariant ?? p.Value.Variant);
        foreach (var (id, source) in factionSources)
            unitVariants[id] = content.Country(source.CountryId)?.UnitVariant ?? source.Variant;
        foreach (var creation in ScenarioFactions.Creations(world.ScenarioEvents))
        {
            string? templateId = ScenarioFactions.Template(world, creation);
            unitVariants[creation.Faction] = creation.UnitVariant ?? (templateId == null ? "others" : unitVariants[templateId]);
            visualVariants[creation.Faction] = content.Country(countryIds[creation.Faction])?.VisualVariant
                ?? (creation.UnitVariant == null && templateId != null ? visualVariants[templateId] : unitVariants[creation.Faction]);
            if (ScenarioFactions.Template(world, creation) is not string template) continue;
            factionSources.Add(creation.Faction, factionSources[template]);
            factionColors.Add(creation.Faction, factionColors[template]);
        }
        var sites = battle.EffectiveSites.ToDictionary(s => (int)s.Cell);
        var economicCommanders = WorldUnitLayers.Surface(world).Where(u => u.CommanderId != null).GroupBy(u => u.Cell).ToDictionary(g => g.Key, g => g.First());
        var previousEconomics = cellDeltaFrom == null ? null : WorldUnitLayers.Surface(cellDeltaFrom).Where(u => u.CommanderId != null).GroupBy(u => u.Cell)
            .ToDictionary(g => g.Key, g => g.First().Support.IncomeMultiplier);
        var originalUnits = battle.Armies.Select((army, index) => (army, id: world.ScenarioId + ".unit." + index))
            .ToDictionary(p => p.id, p => p.army);
        // Hired candidates leave the offer list; resolve their stable instance IDs from the scenario.
        var tavernCommanders = battle.Taverns.SelectMany(t => t.Candidates).Select((candidate, index) =>
            (id: world.ScenarioId + ".tavern." + index + ".commander", source: content.Catalogs.Runtime.Commanders[candidate.CommanderId]))
            .ToDictionary(p => p.id, p => p.source);
        string? CommanderDefinitionId(UnitState unit) => session.Account.Roster.FirstOrDefault(c => c.Id == unit.CommanderId)?.DefinitionId
            ?? world.Commanders.FirstOrDefault(c => c.Id == unit.CommanderId)?.DefinitionId
            ?? (unit.CommanderId == unit.Id + ".commander" && originalUnits.TryGetValue(unit.Id, out var army)
                && content.Catalogs.Runtime.Commanders.TryGetValue(army.Commander, out var definition) ? definition.Definition.Id
                : tavernCommanders.GetValueOrDefault(unit.CommanderId ?? "")?.Definition.Id);
        var movements = new List<object>();
        var transition = previous == null ? null : Changes(previous, world);
        var previousUnitIds = transition == null ? previous?.Units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal) : null;
        if (previous != null)
        {
            if (ReferenceEquals(previous, movementBase)) movements.AddRange(executedMovements);
            var before = transition?.OldUnits ?? previous.Units.ToDictionary(u => u.Id);
            foreach (var unit in world.Units)
                if (before.TryGetValue(unit.Id, out var old) && old.Cell != unit.Cell
                    && !executedMovements.Any(m => ReferenceEquals(previous, movementBase) && m.Unit == unit.Id)
                    && WorldActions.Reachable(previous, old.Id, current.Rules.Movement).TryGetValue(unit.Cell, out var reachable))
                    movements.Add(new { unit = unit.Id, path = reachable.Path });
        }
        string? BuildingImage(int index, CellState cell)
        {
            if (cell.BuildingKind == null) return null;
            if (world.Construction?.Buildings.TryGetValue(cell.BuildingKind, out var custom) == true)
                return custom.Levels[cell.BuildingLevel - 1].Image;
            if (cell.BuildingKind == "city" && sites.TryGetValue(index, out var site)
                && content.Catalogs.Buildings.Capitals.TryGetValue(site.State8, out var capital)) return capital.Image;
            var definition = content.Catalogs.Buildings.Definitions.Values.SingleOrDefault(d => d.Kind == cell.BuildingKind);
            return definition?.Levels.ElementAtOrDefault(Math.Max(0, cell.BuildingLevel - 1))?.Image;
        }
        object TileInfo(int index, CellState cell)
        {
            var definition = content.Catalogs.Buildings.Definitions.Values.SingleOrDefault(d => d.Kind == cell.BuildingKind);
            var level = definition?.Levels.ElementAtOrDefault(Math.Max(0, cell.BuildingLevel - 1));
            var income = WorldTurns.SiteIncome(cell, index, current.Rules.Turns, economicCommanders.GetValueOrDefault(index));
            content.Catalogs.Combat.Context.TerrainDefense.TryGetValue(cell.DefenseTerrain, out var penalties);
            if (cell.BuildingKind == null && cell.InstallationKind != null
                && content.Catalogs.Combat.Context.InstallationDefense.TryGetValue(cell.InstallationKind, out var installation))
                penalties = (penalties ?? new Dictionary<string, int>()).Concat(installation)
                    .GroupBy(p => p.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Max(p => p.Value), StringComparer.Ordinal);
            return new { income, defense = current.Rules.Battle.Context.Buildings.FirstOrDefault(b => b.Kind == cell.BuildingKind && b.Level == cell.BuildingLevel)?.Percent ?? level?.DefensePercent ?? 0, penalties,
                armyCapacity = WorldArmyCapacity.BuildingCapacity(world, cell) };
        }
        bool canNavigate = CanNavigate(session);
        bool navigationPending = canNavigate && deferMoveNavigation
            && current.Rules.Movement.Extensions?.Scripts is null or ExtensionScriptRuntime;
        var navigationMoves = canNavigate && !navigationPending
            ? WorldActions.MovableUnits(world, session.PlayerFaction, current.Rules.Movement).ToHashSet()
            : new HashSet<string>();
        var unitsAt = world.Units.ToLookup(u => u.Cell);
        var attackMap = new HexMap(world.Width, world.Height);
        var enemies = world.Factions.Where(f => !WorldDiplomacy.Allied(world, f.Id, world.ActiveFaction))
            .Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        bool CanAttack(UnitState unit)
        {
            if (unit.Owner != world.ActiveFaction || world.Phase != TurnPhase.Active || world.PendingDialogue != null) return false;
            int range = CommandOrders.MaximumRange(world, unit, current.Rules.Movement.Extensions);
            var candidates = (long)range * range > world.Units.Count ? world.Units
                : attackMap.Within(unit.Cell, range, includeCenter: true).SelectMany(cell => unitsAt[cell]);
            return candidates.Any(target => enemies.Contains(target.Owner) && WorldUnitLayers.CanAttack(world, unit, target)
                && AttackLegality.Check(true, true, unit.Combatant.ConstructionTurns, unit.Acted, unit.Morale.Effective,
                    attackMap.Distance(unit.Cell, target.Cell), unit.Combatant.Profile.MinimumRange, range) == AttackBlock.None);
        }
        object? DialoguePresentation()
        {
            if (world.PendingDialogue != null && WorldProvocations.Dialogue(world, world.PendingDialogue) is { } diplomatic)
            {
                var diplomaticSpeaker = world.Commanders.Where(c => c.Owner == diplomatic.Faction && !c.Withdrawn
                    && world.Units.Any(u => u.CommanderId == c.Id)).OrderByDescending(c => c.Title.Level)
                    .ThenByDescending(c => c.Rank.Level).FirstOrDefault();
                string? diplomaticPortrait = diplomaticSpeaker != null && current.Rules.Commanders.Definitions.TryGetValue(diplomaticSpeaker.Id, out var diplomaticDefinition)
                    ? diplomaticDefinition.DisplayName : diplomaticSpeaker?.DisplayName;
                return new { id = world.PendingDialogue, text = content.Label($"desc_{diplomatic.Kind} {diplomatic.Variant}"), left = true,
                    portrait = diplomaticPortrait == null ? null : diplomaticPortrait + ".png", name = diplomaticPortrait == null
                        ? world.Factions.Single(f => f.Id == diplomatic.Faction).Name : content.Label("name_" + diplomaticPortrait) };
            }
            if (world.PendingDialogue == null || !current.Rules.Dialogues.TryGetValue(world.PendingDialogue, out var entry)) return null;
            string? portrait = content.Catalogs.Runtime.Commanders.TryGetValue(entry.Commander, out var speaker)
                ? speaker.Definition.DisplayName : null;
            return new { id = entry.Id, text = entry.Text, left = entry.Left, portrait = portrait == null ? null : portrait + ".png",
                name = portrait == null ? "" : content.Label(portrait) };
        }
        object CellView(CellState c, int i) => new { c.Owner, c.Name, c.BuildingKind, c.BuildingLevel, c.Terrain.Active, c.Terrain.Sea, c.Objective, c.InstallationKind, c.Environment,
            geographyType = GeographyCatalog.Type(c.Terrain),
            geographyName = GeographyCatalog.Type(c.Terrain) == "none" ? null : content.Extensions.Geography.Visual(GeographyCatalog.Type(c.Terrain)).Name,
            geographySprite = GeographyCatalog.Type(c.Terrain) == "none" ? null : content.Extensions.Geography.Visual(GeographyCatalog.Type(c.Terrain)).Sprites[i % content.Extensions.Geography.Visual(GeographyCatalog.Type(c.Terrain)).Sprites.Length],
            bridgeEdges = c.Terrain.BridgeEdges,
            bridgeStyle0 = sites.TryGetValue(i, out var bridge) ? bridge.BridgeStyle0 : 0,
            bridgeStyle1 = bridge?.BridgeStyle1 ?? 0,
            bridgeStyle2 = bridge?.BridgeStyle2 ?? 0,
            objectiveMarker = c.Objective ? 1 : sites.TryGetValue(i, out var markedSite) && markedSite.Marker == 2 ? 2 : 0,
            jurisdictionCenter = world.Jurisdictions?.CellCenters[i] is int center && center >= 0 ? center : (int?)null,
            tileInfo = TileInfo(i, c),
            facility = sites.TryGetValue(i, out var service) ? service.State6 switch { 1 => "trade", 2 => "shop", 3 => "bar", _ => (string?)null } : null,
            buildingImage = BuildingImage(i, c), c.BuildingConstructionTurns, c.BuildingRecruitsThisTurn,
            buildingMaximumLevel = c.BuildingKind != null && world.Construction?.Buildings.TryGetValue(c.BuildingKind, out var customBuilding) == true ? customBuilding.Levels.Count : (int?)null,
            buildingStyle = sites.TryGetValue(i, out var site) ? site.State7 : 1 };
        UnitView PresentUnit(UnitState u)
        {
            var profile = u.Combatant.Profile;
            bool layered = WorldUnitLayers.Enabled(world);
            var occupiedLayers = layered ? WorldUnitLayers.Occupies(world, profile) : null;
            var flags = new UnitViewFlags(layered ? WorldUnitLayers.Layer(world, profile) : null, PlayerAi.Managed(world, u), CanAttack(u),
                navigationPending && u.Owner == session.PlayerFaction ? (bool?)null : navigationMoves.Contains(u.Id),
                u.Objective ? 1 : originalUnits.TryGetValue(u.Id, out var markedUnit) && markedUnit.Objective == 2 ? 2 : 0,
                originalUnits.TryGetValue(u.Id, out var source) ? source.Facing : 1, CommanderDefinitionId(u),
                session.Account.Roster.FirstOrDefault(c => c.Id == u.CommanderId) is OwnedCommander owned
                    ? content.Catalogs.Accounts.Rules().Definitions[owned.DefinitionId].DisplayName
                    : u.CommanderId == u.Id + ".commander" && originalUnits.TryGetValue(u.Id, out var commanded)
                    && content.Catalogs.Runtime.Commanders.TryGetValue(commanded.Commander, out var commander) ? commander.Definition.DisplayName
                    : tavernCommanders.GetValueOrDefault(u.CommanderId ?? "")?.Definition.DisplayName
                        ?? world.Commanders.FirstOrDefault(c => c.Id == u.CommanderId)?.DisplayName);
            // Maneuver descriptions read other units. All other unit fields either come
            // from the immutable unit snapshot or are compared explicitly above.
            if (deltaBase != null && u.Maneuvers.Count == 0 && deliveredUnits.TryGetValue(u.Id, out var prior)
                && ReferenceEquals(prior.Unit, u) && prior.Flags == flags
                && (occupiedLayers == null ? prior.OccupiedLayers == null
                    : prior.OccupiedLayers != null && occupiedLayers.SequenceEqual(prior.OccupiedLayers)))
                return prior;
            var data = JsonSerializer.SerializeToElement(new { u.Id, u.Owner, u.Cell, profile = profile.Id, category = profile.Category,
            primaryType = profile.TypeRules?.PrimaryType ?? profile.Category,
            primaryTypes = profile.TypeRules?.PrimaryTypes ?? new[] { profile.TypeRules?.PrimaryType ?? profile.Category }, types = UnitTypes.Ids(profile).ToArray(),
            unitTypes = profile.TypeRules?.Types.Select(t => new { id = t.Id, name = content.Label(t.NameKey), primary = profile.TypeRules.IsPrimary(t.Id) }).ToArray(),
            flags.Layer, occupiedLayers,
            skills = SkillViews(u.Combatant), statuses = StatusViews(u.Combatant).Concat(ManeuverViews(world, u)).ToArray(), traits = u.Combatant.Profile.Traits.Where(content.Extensions.Bus.Skills.ContainsKey)
                .Select(id => SkillView(new SkillSlot(id, "trait." + id))).ToArray(),
            attack = AttackView(u.Combatant),
            health = u.Combatant.Health, maxHealth = u.Combatant.MaximumHealth, maximumRange = CommandOrders.MaximumRange(world, u, current.Rules.Movement.Extensions),
            movement = u.ExtensionMovementLimit ?? u.Combatant.Profile.Movement,
            u.Combatant.ConstructionTurns, u.RemainingMovement, u.Acted, u.CommanderId, u.Transport,
            burning = world.Cells[u.Cell].Terrain.Sea && (u.Combatant.Profile.Category == "naval" || u.Transport) ? u.Burning : 0, u.Objective,
            aiControlled = flags.Managed, aiPolicy = PlayerAi.Order(u).Policy, aiGoal = PlayerAi.Order(u).Goal, aiGoals = PlayerAi.Targets(PlayerAi.Order(u)), aiTask = PlayerAi.Order(u).TaskId,
            flags.ObjectiveMarker,
            canMove = (u.Combatant.Profile.Category != "fort" || WorldUnitLayers.Air(world, u)) && u.RemainingMovement > 0 && u.Morale.Effective != -3 && u.Combatant.ConstructionTurns == 0,
            flags.CanAttack, flags.CanNavigateMove, veterancy = u.Veterancy, morale = u.Morale.Effective,
            flags.Facing, flags.CommanderDefinitionId, flags.CommanderImage }, Json);
            return new(u, flags, occupiedLayers, data);
        }
        var unitViews = world.Units.Select(PresentUnit).ToArray();
        pendingUnits = unitViews.ToDictionary(u => u.Unit.Id, StringComparer.Ordinal);
        viewBuilt = true;
        pendingViewToken = Guid.NewGuid().ToString("N");
        return new
        {
            session.Revision, scenario = world.ScenarioId, map = content.MapNames[battle.MapId], world.Width, world.Height,
            unitLayers = WorldUnitLayers.Enabled(world),
            stageIntro = StageIntro(world.ScenarioId), session.BattleId,
            battleResult = BattleResultView(session), story = StoryView(world),
            tutorialCheckpoint,
            cameraBounds = new { left = battle.Left * 64 - 52, top = (battle.Top - 1) * 54 - 20,
                width = battle.Width * 64 + 72, height = (battle.Height - 1) * 54 + 112 },
            movements = movementOverride ?? movements,
            combat,
            suppliedUnit,
            recruited = transition?.AddedUnits ?? (previousUnitIds == null ? [] : world.Units.Where(u => !previousUnitIds.Contains(u.Id)).Select(u => u.Id).ToArray()),
            undoUnit = movementHistory.Available(world)?.Unit,
            world.Round, phase = world.Phase.ToString(), outcome = world.Outcome.ToString(), world.ActiveFaction, session.PlayerFaction,
            startCountry = country, ending = world.ScenarioEnding, victoryRules = world.ScenarioVictory ?? current.Rules.Turns.Victory.Custom,
            localMultiplayer = LocalMultiplayerView(session),
            carriedCommanderIds = session.RosterDeployments.SingleOrDefault(q => q.Faction == session.PlayerFaction)?.CommanderIds ?? [],
            dialogue = world.PendingDialogue == null ? null : StoryPlayback.Current(world) != null ? "story" : WorldProvocations.Dialogue(world, world.PendingDialogue) is { } diplomatic
                ? content.Label($"desc_{diplomatic.Kind} {diplomatic.Variant}")
                : current.Rules.Dialogues.TryGetValue(world.PendingDialogue, out var dialogue) ? dialogue.Text : world.PendingDialogue,
            dialoguePresentation = DialoguePresentation(),
            orderReaction = OrderReactionView(world),
            scenarioPopup = ScenarioPopupView(world),
            mapColors = MapColorsPresentation.Resolve(content.Extensions.MapColors, world.ScenarioId),
            playerAi = world.Factions.Single(f => f.Id == session.PlayerFaction).PlayerAi ?? new PlayerAiControl(),
            aiPresentation = content.Extensions.AiControl,
            diplomacyEnabled = ConquestDiplomacy(),
            medals = session.Account.Medals,
            foodEconomy = ScenarioEconomy.Enabled(world) || content.Extensions.Economy.ContainsKey(world.ScenarioId)
                ? ScenarioEconomy.Food(world, world.Factions.Single(f => f.Id == session.PlayerFaction), current.Rules.Turns) : null,
            factions = world.Factions.Select(f => new { f.Id, f.Name, f.Camp, f.Human, f.Defeated, f.Resources, f.TurnSummary,
                unitCount = world.Units.Count(u => u.Owner == f.Id), unitLimit = WorldArmyCapacity.Limit(world, f.Id),
                relation = WorldDiplomacy.Relation(world, session.PlayerFaction, f.Id, current.Rules.Turns.NeutralCamps),
                neutral = WorldDiplomacy.NeutralTo(world, f.Id, session.PlayerFaction, current.Rules.Turns.NeutralCamps),
                country = countryIds.GetValueOrDefault(f.Id) ?? f.Id,
                unitVariant = unitVariants.GetValueOrDefault(f.Id),
                visualVariant = visualVariants.GetValueOrDefault(f.Id),
                flag = f.Appearance?.Flag ?? (f.Appearance?.FlagImage == null ? content.Country(countryIds[f.Id])?.Flag ?? factionSources.GetValueOrDefault(f.Id)?.Variant : null),
                flagImage = f.Appearance?.FlagImage ?? (f.Appearance?.Flag == null ? content.Country(countryIds[f.Id])?.FlagImage : null),
                color = (f.Appearance?.Color ?? content.Country(countryIds[f.Id])?.Color) is string color ? ScenarioFactions.PackedColor(color) : factionColors.GetValueOrDefault(f.Id) }),
            baseRevision = deltaBase == null ? (long?)null : deliveredRevision,
            baseViewToken = deltaBase == null ? null : deliveredViewToken,
            navigationPending,
            cells = cellDeltaFrom == null ? world.Cells.Select(CellView).ToArray() : null,
            cellUpdates = cellDeltaFrom == null ? null : WorldExecutionContext.ChangedCells(
                ReferenceEquals(cellDeltaFrom, deliveredWorld) ? deliveredCells! : cellDeltaFrom.Cells, world.Cells)
                .Concat(world.Jurisdictions == null && cellDeltaFrom.Jurisdictions == null ? Array.Empty<int>()
                    : Enumerable.Range(0, world.Cells.Count).Where(i => world.Jurisdictions?.CellCenters[i] != cellDeltaFrom.Jurisdictions?.CellCenters[i]))
                .Concat(economicCommanders.Keys.Concat(previousEconomics!.Keys).Distinct().Where(i =>
                    (economicCommanders.GetValueOrDefault(i)?.Support.IncomeMultiplier ?? 1f) != previousEconomics.GetValueOrDefault(i, 1f)))
                .Distinct().OrderBy(i => i).Select(i => new { cell = i, value = CellView(world.Cells[i], i) }).ToArray(),
            units = deltaBase == null ? unitViews.Select(u => u.Data).ToArray() : null,
            unitUpdates = deltaBase == null ? null : unitViews
                .Where(u => !deliveredUnits.TryGetValue(u.Unit.Id, out var prior)
                    || !ReferenceEquals(prior, u) && !JsonElement.DeepEquals(prior.Data, u.Data))
                .Select(u => u.Data).ToArray(),
            removedUnits = deltaBase == null ? null : deliveredUnits.Keys.Where(id => !pendingUnits.ContainsKey(id)).ToArray(),
            unitOrder = deltaBase == null ? null : world.Units.Select(u => u.Id).ToArray(),
            notices = current.Notices
        };
    }
}
