using System.Text.Json;
using Ew4.Core;
if (args.ElementAtOrDefault(1) == "--immediate-morale-only")
{
    var immediateReport = ImmediateMoraleChecks.Run(Path.GetFullPath(args[0]), Path.GetFullPath(args[2]), args.Length > 3 ? Path.GetFullPath(args[3]) : null);
    Console.WriteLine(JsonSerializer.Serialize(immediateReport));
    if (immediateReport.Errors.Count > 0) Environment.ExitCode = 1;
    return;
}
if (args.ElementAtOrDefault(1) == "--enemy-installations-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { enemyInstallations = EnemyInstallationChecks.Run(),
        supportActions = SupportActionChecks.Run(project), seaInstallations = SeaInstallationChecks.Run(project),
        mountainInstallations = MountainInstallationChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--player-territory-priority-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { priority = PlayerTerritoryPriorityChecks.Run(),
        alliedDistrict = AlliedDistrictCaptureChecks.Run(), queries = JurisdictionQueryChecks.Run(),
        custom = CustomMechanicsChecks.Run(Path.GetFullPath(args[0])),
        fullMod = args.Length > 2 ? PlayerTerritoryPriorityChecks.RunMod(Path.GetFullPath(args[0]), Path.GetFullPath(args[2])) : 0,
        errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--feedback-dec11-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { feedback = FeedbackDecember11Checks.Run(project),
        deployment = RosterDeploymentChecks.Run(project), technology = CampaignTechnologyChecks.Run(project),
        critical = CriticalDamageChecks.Run(project), equipment = BattleEquipmentChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--tactical-presets-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { tacticalPresets = TacticalPresetChecks.Run(Path.GetFullPath(args[0])),
        commandOrders = CommandOrderChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--scenario-round-candidates-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { roundCandidates = ScenarioRoundCandidateChecks.Run(),
        scenario = ScenarioRuleChecks.Run(Path.GetFullPath(args[0])), planning = PlanningLifecycleChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--december-feedback-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { feedback = FeedbackDecemberChecks.Run(), paidSurrender = PaidSurrenderChecks.Run(),
        diplomacy = DiplomacyChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--player-production-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { playerProductionChecks = PlayerAiProductionChecks.Run(Path.GetFullPath(args[0]), Path.GetFullPath(args[2])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--player-production-regression")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { playerAiChecks = PlayerAiChecks.Run(project), taskChecks = PlayerAiTaskChecks.Run(),
        autoBattleChecks = AutoBattleChecks.Run(), productionChecks = AiWorldProductionChecks.Run(project),
        armyCapacityChecks = ArmyCapacityChecks.Run(project), planningChecks = PlanningLifecycleChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--original-animations-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { originalAnimationChecks = OriginalAnimationChecks.Run(Path.GetFullPath(args[0]), Path.GetFullPath(args[2])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--skill-presets-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { skillPresetChecks = SkillPresetChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--execution-context-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { executionContext = ExecutionContextChecks.Run(),
        lightweight = LightweightRuntimeChecks.Run(), feedback = RFeedbackChecks.Run(Path.GetFullPath(args[0])),
        contracts = PerformanceContractChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--auto-territory-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { autoBattle = AutoBattleChecks.Run(),
        alliedDistrictCapture = AlliedDistrictCaptureChecks.Run(), jurisdictionQueries = JurisdictionQueryChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--persistence-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { encoding = SaveEncodingChecks.Run(project),
        compatibility = SaveCompatibilityChecks.Run(project), world = WorldChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--numeric-defaults-only")
{
    Console.WriteLine(JsonSerializer.Serialize(NumericDefaultChecks.Run(Path.GetFullPath(args[0]), args.ElementAtOrDefault(2)))); return;
}
if (args.ElementAtOrDefault(1) == "--duplicate-equipment-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { duplicateEquipmentChecks = DuplicateEquipmentChecks.Run(Path.GetFullPath(args[0])),
        commanderChecks = CommanderChecks.Run(Path.GetFullPath(args[0])),
        realModChecks = args.Length > 2 ? DuplicateEquipmentChecks.RunMod(Path.GetFullPath(args[0]), Path.GetFullPath(args[2])) : 0, errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--interface-templates-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { interfaceTemplates = InterfaceTemplateChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--conquest-buildings-only")
{
    Console.WriteLine(JsonSerializer.Serialize(ConquestBuildingChecks.Run(Path.GetFullPath(args[0]),Path.GetFullPath(args[2])))); return;
}
if (args.ElementAtOrDefault(1) == "--native-skill-composition-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { nativeCompositionChecks = NativeSkillCompositionChecks.Run(project),
        legacySkillChecks = LegacySkillParameterChecks.Run(project), commanderChecks = CommanderChecks.Run(project),
        deploymentChecks = CommanderDeploymentChecks.Run(project), saveCompatibilityChecks = SaveCompatibilityChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--unit-types-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { unitTypeChecks = UnitTypeChecks.Run(project),
        commanderChecks = CommanderChecks.Run(project), validationChecks = ValidationReuseChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--compute-hotspots-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { compute = ComputeHotspotChecks.Run(Path.GetFullPath(args[0])), search = SearchWorkspaceChecks.Run(),
        encoding = SaveEncodingChecks.Run(Path.GetFullPath(args[0])), extensions = ExtensionChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--lua-condition-work-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { scheduling = ConditionSchedulingChecks.Run(),
        identities = ConditionIdentityCacheChecks.Run(), extensions = ExtensionChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--navigation-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { navigationChecks = UnitNavigationChecks.Run(),
        commandOrderChecks = CommandOrderChecks.Run(), aiSkillChecks = AiSkillPriorityChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--ai-skill-priority-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { aiSkillPriorityChecks = AiSkillPriorityChecks.Run(), commandOrderChecks = CommandOrderChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--commander-records-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { commanderRecordChecks = CommanderRecordChecks.Run(
        Path.GetFullPath(args[0]), Path.GetFullPath(args[2])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--selection-performance-only")
{
    Console.WriteLine(JsonSerializer.Serialize(SelectionPerformanceChecks.Run())); return;
}
if (args.ElementAtOrDefault(1) == "--item-textures-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { itemTextureChecks = ItemTextureChecks.Run(project,
        Path.GetFullPath(args.ElementAtOrDefault(2) ?? Path.Combine(project, "build/item-gallery/qa/core"))), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--portrait-gallery-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { portraitGalleryChecks = PortraitGalleryChecks.Run(project),
        extensionChecks = ExtensionChecks.Run(project), objectiveChecks = ObjectiveChecks.Run(project),
        saveCompatibilityChecks = SaveCompatibilityChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--command-orders-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { commandOrders = CommandOrderChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--sea-installation-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { seaInstallationChecks = SeaInstallationChecks.Run(project),
        saveCompatibilityChecks = SaveCompatibilityChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--strategic-focus-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { focus = StrategicFocusChecks.Run(),
        strategy = AiStrategySelectionChecks.Run(project), movement = AiMovementChecks.Run(project),
        planning = AiPlanningWorkChecks.Run(), units = AiUnitChecks.Run(project),
        playerAi = PlayerAiChecks.Run(project), layers = UnitLayerChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--strategic-index-benchmark")
{
    StrategicFocusChecks.Benchmark(); return;
}
if (args.ElementAtOrDefault(1) == "--tactical-skills-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { tacticalSkills = TacticalSkillChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--commander-stars-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { commanderStars = CommanderStarChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--commander-abilities-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { commanders = CommanderChecks.Run(project),
        commanderDeployment = CommanderDeploymentChecks.Run(project), rosterDeployment = RosterDeploymentChecks.Run(project),
        saveCompatibility = SaveCompatibilityChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--passive-interfaces-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { passiveInterfaces = PassiveInterfaceChecks.Run(project),
        commonSkills = CommonSkillChecks.Run(project), commanderDeployment = CommanderDeploymentChecks.Run(project),
        turnChecks = WorldTurnChecks.Run(project), battleChecks = BattleCommitChecks.Run(project),
        movementChecks = MovementCommitChecks.Run(project), scenarioArmies = ScenarioArmyChecks.Run(project),
        contextChecks = CombatContextChecks.Run(project), aiMovement = AiMovementChecks.Run(project),
        aiStrategy = AiStrategySelectionChecks.Run(project), aiProduction = AiWorldProductionChecks.Run(project),
        itemExtensions = ItemExtensionChecks.Run(project), improvements = ImprovementChecks.Run(project),
        saveCompatibility = SaveCompatibilityChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--scenario-economy-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { scenarioEconomyChecks = ScenarioEconomyChecks.Run(project),
        turnChecks = WorldTurnChecks.Run(project), saveCompatibility = SaveCompatibilityChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) is "--unit-layers-only" or "--advanced-units-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { advancedUnitChecks = AdvancedUnitChecks.Run(), unitLayerChecks = UnitLayerChecks.Run(project),
        improvements = ImprovementChecks.Run(project), aiProduction = AiWorldProductionChecks.Run(project), legacyBuildings = LegacyBuildingChecks.Run(project),
        worldChecks = WorldChecks.Run(project), movementChecks = MovementCommitChecks.Run(project),
        turnChecks = WorldTurnChecks.Run(project), battleChecks = BattleCommitChecks.Run(project),
        aiMovementChecks = AiMovementChecks.Run(project), strategyChecks = AiStrategySelectionChecks.Run(project),
        commonSkills = CommonSkillChecks.Run(project), scenarioArmies = ScenarioArmyChecks.Run(project),
        undoChecks = FeedbackUndoChecks.Run(project), saveCompatibility = SaveCompatibilityChecks.Run(project),
        combatContext = CombatContextChecks.Run(project), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--critical-damage-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { criticalDamageChecks = CriticalDamageChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--mountain-installation-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { mountainInstallationChecks = MountainInstallationChecks.Run(project),
        contracts = Contracts.Run(project), navigation = UnitNavigationChecks.Run(), search = SearchWorkspaceChecks.Run(),
        defense = CombatContextChecks.Run(project), strategy = AiStrategySelectionChecks.Run(project),
        movementCommit = MovementCommitChecks.Run(project), aiMovement = AiMovementChecks.Run(project),
        aiUnits = AiUnitChecks.Run(project), geography = GeographyChecks.Run(project), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--scenario-armies-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { scenarioArmyChecks = ScenarioArmyChecks.Run(project),
        commanderDeploymentChecks = CommanderDeploymentChecks.Run(project), rosterDeploymentChecks = RosterDeploymentChecks.Run(project), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--movement-morale-only")
{
    string project = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { movementMoraleChecks = MovementMoraleChecks.Run(project),
        movementChecks = MovementCommitChecks.Run(project), turnChecks = WorldTurnChecks.Run(project),
        battleChecks = BattleCommitChecks.Run(project), aiMovementChecks = AiMovementChecks.Run(project),
        validationChecks = ValidationReuseChecks.Run(), planningChecks = AiPlanningWorkChecks.Run(),
        projectionChecks = ControlledMovementChecks.Run(), deathChecks = HazardDeathChecks.Run(project),
        undoChecks = FeedbackUndoChecks.Run(project), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--tavern-portrait-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { tavernPortraitChecks = TavernPortraitChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--attack-bounds-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { attackBoundsChecks = AttackBoundsChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--headquarters-presentation-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { headquartersPresentationChecks = HeadquartersPresentationChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--shop-commander-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { shopCommanderChecks = ShopCommanderChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--display-effects-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { turnEntryChecks = WorldTurnEntryChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--diplomacy-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { surrenderProbability = SurrenderProbabilityChecks.Run(Path.GetFullPath(args[0])), errors = 0 }));
    Console.WriteLine(JsonSerializer.Serialize(new { saveCompatibility = SaveCompatibilityChecks.Run(Path.GetFullPath(args[0])), errors = 0 }));
    Console.WriteLine(JsonSerializer.Serialize(new { paidSurrender = PaidSurrenderChecks.Run(), errors = 0 }));
    Console.WriteLine(JsonSerializer.Serialize(new { diplomacyChecks = DiplomacyChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--item-quantity-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { itemQuantityChecks = ItemQuantityChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--commander-ownership-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { commanderOwnershipChecks = CommanderOwnershipChecks.Run(Path.GetFullPath(args[0]), Path.GetFullPath(args[2]),
        args.ElementAtOrDefault(3), args.ElementAtOrDefault(4)), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--commerce-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { commerceChecks = LegacyCommerceChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--story-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { storyChecks = StoryChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--campaign-technology-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { campaignTechnologyChecks = CampaignTechnologyChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--army-capacity-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { armyCapacityChecks = ArmyCapacityChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--player-ai-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { playerAiChecks = PlayerAiChecks.Run(Path.GetFullPath(args[0])),
        taskChecks = PlayerAiTaskChecks.Run(), autoBattleChecks = AutoBattleChecks.Run(), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--food-supply-only")
{
    string supplyRoot = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { neighborhoodChecks = AiNeighborhoodChecks.Run(), productionChecks = AiWorldProductionChecks.Run(supplyRoot),
        nativeProductionChecks = AiProductionChecks.Run(supplyRoot), turnChecks = WorldTurnChecks.Run(supplyRoot),
        lifecycleChecks = LifecycleChecks.Run(supplyRoot), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--defeated-faction-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { defeatedFactionChecks = DefeatedFactionChecks.Run(Path.GetFullPath(args[0])),
        turnChecks = WorldTurnChecks.Run(Path.GetFullPath(args[0])), entryChecks = WorldTurnEntryChecks.Run(Path.GetFullPath(args[0])),
        hazardChecks = HazardDeathChecks.Run(Path.GetFullPath(args[0])), battleChecks = BattleCommitChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--map-colors-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { mapColorChecks = MapColorChecks.Run(Path.GetFullPath(args[0])),
        factionChecks = ScenarioFactionChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--pause-objectives-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { pauseObjectivesChecks = PauseObjectivesChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--objectives-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { objectiveChecks = ObjectiveChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--auto-jurisdiction-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { autoJurisdictionChecks = AutoJurisdictionChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--garrison-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { garrisonChecks = CustomMechanicsChecks.GarrisonChecks(),
        controlledMovementChecks = ControlledMovementChecks.Run(), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--geography-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { geographyChecks = GeographyChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--catalog-files-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { catalogFileChecks = CatalogFileChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--r-feedback-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { rFeedbackChecks = RFeedbackChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--runtime-transactions-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { transactionChecks = RuntimeTransactionChecks.Run(),
        lifecycle = PlanningLifecycleChecks.Run(), content = PreparedScenarioContentChecks.Run(),
        search = SearchWorkspaceChecks.Run(), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--planning-lifecycle-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { contentChecks = PreparedScenarioContentChecks.Run(), lifecycleChecks = PlanningLifecycleChecks.Run(),
        planningChecks = AiPlanningWorkChecks.Run(), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--snapshot-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { snapshotChecks = CombatantSnapshotChecks.Run() + ValidationReuseChecks.Run()
        + SnapshotAllocationChecks.Run() + AiPlanningWorkChecks.Run() + ExtensionPlanningChecks.Run(Path.GetFullPath(args[0])) + LightweightRuntimeChecks.Run() + ConditionIdentityCacheChecks.Run(),
        strategyChecks = AiStrategySelectionChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--performance-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { performanceContracts = PerformanceContractChecks.Run(Path.GetFullPath(args[0])) + LightweightRuntimeChecks.Run(), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--save-encoding-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { saveEncodingChecks = SaveEncodingChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--campaign-only")
{
    string campaignRoot = Path.GetFullPath(args[0]);
    Console.WriteLine(JsonSerializer.Serialize(new { campaignVisibilityChecks = CampaignVisibilityChecks.Run(campaignRoot),
        clientChecks = ClientChecks.Run(campaignRoot), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--turn-performance")
{
    TurnPerformanceChecks.Run(Path.GetFullPath(args[0]), args.ElementAtOrDefault(2) ?? "sample"); return;
}

if (args.ElementAtOrDefault(1) == "--medal-drops-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { medalDropChecks = MedalDropChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--feedback-undo-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { feedbackUndoChecks = FeedbackUndoChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--feedback-configuration-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { feedbackConfigurationChecks = FeedbackConfigurationChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--naval-deployment-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { navalDeploymentChecks = NavalDeploymentChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--deployment-limits-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { deploymentLimitChecks = DeploymentLimitChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}

if (args.ElementAtOrDefault(1) == "--item-extensions-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { itemExtensionChecks = ItemExtensionChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}
if (args.ElementAtOrDefault(1) == "--headquarters-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { headquartersChecks = HeadquartersChecks.Run(Path.GetFullPath(args[0])), errors = 0 })); return;
}
if (args.Length is not (1 or 2) || args.Length == 2 && args[1] is not ("--startup-only" or "--client-only" or "--mechanics-only" or "--jurisdiction-only" or "--extension-only" or "--scenario-only" or "--settlement-only" or "--conquest-victories-only" or "--equipment-only" or "--local-only" or "--provocations-only" or "--consumables-only" or "--single-actions-only" or "--legacy-skills-only" or "--dialogues-only" or "--unit-types-regression"))
    throw new ArgumentException("Usage: Ew4.Verify <project root> [--startup-only|--client-only|--mechanics-only|--jurisdiction-only]");
string root = Path.GetFullPath(args[0]);
if (args.Length == 2 && args[1] == "--dialogues-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { commanderDialogueChecks = CommanderDialogueChecks.Run(root),
        battleCommitChecks = BattleCommitChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--legacy-skills-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { legacySkillParameterChecks = LegacySkillParameterChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--single-actions-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { singleActionChecks = SingleActionChecks.Run(root),
        improvementChecks = ImprovementChecks.Run(root), supportActionChecks = SupportActionChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--consumables-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { consumableChecks = ConsumableChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--local-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { localMultiplayerChecks = LocalMultiplayerChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--provocations-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { provocationChecks = ProvocationChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--equipment-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { equipmentChecks = EquipmentDescriptionChecks.Run(root), battleEquipmentChecks = BattleEquipmentChecks.Run(root),
        duplicateEquipmentChecks = DuplicateEquipmentChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--conquest-victories-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { conquestVictoryChecks = ConquestVictoryChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--settlement-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { conquestVictoryChecks = ConquestVictoryChecks.Run(root), settlementChecks = BattleSettlementChecks.Run(root), victoryModChecks = VictoryModChecks.Run(root),
        saveCompatibilityChecks = SaveCompatibilityChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--scenario-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { scenarioRuleChecks = ScenarioRuleChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--extension-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { extensionChecks = ExtensionChecks.Run(root), commonSkillChecks = CommonSkillChecks.Run(root), commanderDialogueChecks = CommanderDialogueChecks.Run(root), deploymentLimitChecks = DeploymentLimitChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--jurisdiction-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { jurisdictionChecks = JurisdictionExtensionChecks.Run(root),
        autoJurisdictionChecks = AutoJurisdictionChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--mechanics-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { mechanicsChecks = CustomMechanicsChecks.Run(root), errors = 0 })); return;
}
if (args.Length == 2 && args[1] == "--client-only")
{
    Console.WriteLine(JsonSerializer.Serialize(new { clientChecks = ClientChecks.Run(root), navalDeploymentChecks = NavalDeploymentChecks.Run(root), errors = 0 }));
    return;
}
if (args.Length == 2 && args[1] != "--unit-types-regression")
{
    Console.WriteLine(JsonSerializer.Serialize(new { legacyStartupChecks = LegacyStartupChecks.Run(root),
        worldTurnEntryChecks = WorldTurnEntryChecks.Run(root), mapCatalogChecks = MapCatalogChecks.Run(root), legacyHostChecks = LegacyHostChecks.Run(root), errors = 0 }));
    return;
}
using var vectors = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "reverse/reports/combat_vectors.json")));
float[] multipliers = vectors.RootElement.GetProperty("multipliers").EnumerateArray().Select(v => v.GetSingle()).ToArray();
string[] categories = ["infantry", "cavalry", "artillery", "naval", "fort"];
int[] thresholds = [5, 15, 30, 50, 65, 80];

Combatant Decode(JsonElement data)
{
    int Int(string key) => data.GetProperty(key).GetInt32();
    int unitId = Int("unit_id"), grade = Int("grade"), weapon = Int("weapon");
    var traits = new List<string>();
    if (unitId == 12) traits.Add("siege_gun");
    if (unitId == 13) traits.Add("no_retaliation");
    if (unitId == 21) traits.Add("coastal_gun");
    var combatant = new Combatant
    {
        Profile = new UnitProfile
        {
            Id = "legacy.unit." + unitId, Category = categories[Int("category")], Grade = grade.ToString(),
            MaxHealth = Int("maximum"), MinimumAttack = Int("minimum_attack"), MaximumAttack = Int("maximum_attack"),
            MinimumRange = Int("minimum_range"), MaximumRange = Int("maximum_range"),
            AttackBands = thresholds.Take(grade + 4).Select((t, i) => new AttackBand(t, i + 2)).ToArray(),
            DamageMultipliers = categories.Select((c, i) => (c, multipliers[weapon * 5 + i])).ToDictionary(p => p.c, p => p.Item2),
            Traits = traits
        },
        Health = Int("health"), Morale = Int("morale"), ConstructionTurns = Int("construction_turns"),
        Skills = data.GetProperty("skills").EnumerateArray().Select(v => Ew4Combat.Skill(v.GetInt32())).ToArray(),
        Stars = Int("stars"), AttackBonus = Int("attack_bonus"), DefenseBonus = Int("defense_bonus"), Armor = Int("armor"),
        AtSea = data.GetProperty("sea").GetBoolean(), Evasion = data.GetProperty("evasion").GetSingle(),
        BuildingKind = Int("building") < 0 ? null : Int("building") == 4 ? "farmland" : "city"
    };
    var commander = new Commander
    {
        Id = "fixture.general", Skills = combatant.Skills,
        Stars = new Dictionary<string, int> { [combatant.Profile.Category] = combatant.Stars },
        Items = data.GetProperty("equipment").EnumerateArray().Select((e, i) => new Equipment("item." + i,
            Ew4Commander.Effect(e[0].GetInt32()), e[1].GetInt32(), e[2].GetInt32() < 0 ? null : categories[e[2].GetInt32()])).ToArray()
    };
    return Ew4Commander.Attach(combatant, commander);
}

int cases = 0;
using var transportVectors = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "reverse/reports/transport_combat_vectors.json")));
foreach (var fixture in vectors.RootElement.GetProperty("fixtures").EnumerateArray().Concat(transportVectors.RootElement.GetProperty("fixtures").EnumerateArray()))
{
    var actual = Ew4Combat.Calculate(Decode(fixture.GetProperty("attacker")), Decode(fixture.GetProperty("defender")),
        fixture.GetProperty("distance").GetInt32(), new Ew4Random(fixture.GetProperty("seed").GetUInt64()),
        new CombatRules { LegacySiegeRetaliationBuildingType = true });
    var expected = fixture.GetProperty("expected");
    var wanted = new CombatResult(expected.GetProperty("defender_damage").GetInt32(), expected.GetProperty("attacker_damage").GetInt32(),
        expected.GetProperty("counterattack").GetBoolean(), expected.GetProperty("offensive_proc").GetBoolean(),
        expected.GetProperty("defensive_proc").GetBoolean(), expected.GetProperty("rng_state").GetUInt64());
    if (actual != wanted) throw new InvalidOperationException($"Native combat vector {cases}: {actual} != {wanted}");
    cases++;
}
if (args.ElementAtOrDefault(1) == "--unit-types-regression")
{
    Console.WriteLine(JsonSerializer.Serialize(new { combatVectors = cases, unitTypes = UnitTypeChecks.Run(root),
        commanderChecks = CommanderChecks.Run(root), contracts = Contracts.Run(root),
        movement = MovementCommitChecks.Run(root), settlement = TurnSettlementChecks.Run(root),
        battle = BattleCommitChecks.Run(root), context = CombatContextChecks.Run(root),
        validation = ValidationReuseChecks.Run(), errors = 0 })); return;
}
int contracts = Contracts.Run(root);
int commanderChecks = CommanderChecks.Run(root);
commanderChecks += EquipmentDescriptionChecks.Run(root);
commanderChecks += BattleEquipmentChecks.Run(root);
commanderChecks += DuplicateEquipmentChecks.Run(root);
commanderChecks += ConsumableChecks.Run(root);
int animationChecks = AnimationChecks.Run(root);
int catalogChecks = CatalogChecks.Run(root);
int worldChecks = WorldChecks.Run(root);
int unitLayerChecks = UnitLayerChecks.Run(root);
int progressionChecks = ProgressionChecks.Run(root);
int aiChecks = AiChecks.Run(root) + AiSkillPriorityChecks.Run();
int lifecycleChecks = LifecycleChecks.Run(root);
int actionChecks = ActionChecks.Run(root);
int movementCommitChecks = MovementCommitChecks.Run(root);
movementCommitChecks += MountainInstallationChecks.Run(root);
movementCommitChecks += SeaInstallationChecks.Run(root);
movementCommitChecks += MovementMoraleChecks.Run(root);
movementCommitChecks += RFeedbackChecks.Run(root);
int turnSettlementChecks = TurnSettlementChecks.Run(root);
int worldTurnChecks = WorldTurnChecks.Run(root);
worldTurnChecks += DefeatedFactionChecks.Run(root);
int battleCommitChecks = BattleCommitChecks.Run(root);
int battleChainChecks = BattleChainChecks.Run(root);
int combatContextChecks = CombatContextChecks.Run(root);
int improvementChecks = ImprovementChecks.Run(root);
int aiTacticalChecks = AiTacticalChecks.Run(root);
aiTacticalChecks += AiNeighborhoodChecks.Run();
int splashChecks = SplashChecks.Run(root);
int supportActionChecks = SupportActionChecks.Run(root);
int aiMovementChecks = AiMovementChecks.Run(root);
int aiStrategyChecks = AiStrategyChecks.Run(root);
int aiStrategySelectionChecks = AiStrategySelectionChecks.Run(root);
int aiUnitChecks = AiUnitChecks.Run(root);
int aiProductionChecks = AiProductionChecks.Run(root);
int aiOfferPoolChecks = AiOfferPoolChecks.Run(root);
int aiConstructionChecks = AiConstructionChecks.Run(root);
int aiWorldProductionChecks = AiWorldProductionChecks.Run(root);
int armyCapacityChecks = ArmyCapacityChecks.Run(root);
int diplomacyChecks = DiplomacyChecks.Run(root);
int commanderDeploymentChecks = CommanderDeploymentChecks.Run(root);
int hazardDeathChecks = HazardDeathChecks.Run(root);
int legacyImportChecks = LegacyImportChecks.Run(root);
int legacyArmyImportChecks = LegacyArmyImportChecks.Run(root);
int legacyEventChecks = LegacyEventChecks.Run(root);
int legacyBuildingChecks = LegacyBuildingChecks.Run(root);
int legacyFactionChecks = LegacyFactionChecks.Run(root);
int legacyCombatChecks = LegacyCombatChecks.Run(root);
int legacyActionAiChecks = LegacyActionAiChecks.Run(root);
int legacyCommerceChecks = LegacyCommerceChecks.Run(root);
legacyCommerceChecks += ItemQuantityChecks.Run(root);
int sessionAccountChecks = SessionAccountChecks.Run(root);
int rosterDeploymentChecks = RosterDeploymentChecks.Run(root);
int legacyTechnologyChecks = LegacyTechnologyChecks.Run(root);
int legacyStartupChecks = LegacyStartupChecks.Run(root);
int worldTurnEntryChecks = WorldTurnEntryChecks.Run(root);
int mapCatalogChecks = MapCatalogChecks.Run(root);
int legacyHostChecks = LegacyHostChecks.Run(root);
int jurisdictionChecks = JurisdictionExtensionChecks.Run(root);
int autoJurisdictionChecks = AutoJurisdictionChecks.Run(root);
int extensionChecks = ExtensionChecks.Run(root);
extensionChecks += ItemExtensionChecks.Run(root);
extensionChecks += DeploymentLimitChecks.Run(root);
int commanderDialogueChecks = CommanderDialogueChecks.Run(root);
extensionChecks += UnitTypeChecks.Run(root);
int commonSkillChecks = CommonSkillChecks.Run(root) + PassiveInterfaceChecks.Run(root) + SkillPresetChecks.Run(root);
int legacySkillParameterChecks = LegacySkillParameterChecks.Run(root);
int scenarioRuleChecks = ScenarioRuleChecks.Run(root);
int mapColorChecks = MapColorChecks.Run(root);
int objectiveChecks = ObjectiveChecks.Run(root);
int playerAiChecks = PlayerAiChecks.Run(root) + AutoBattleChecks.Run();
var report = new { combatVectors = cases, ruleChecks = contracts, commanderChecks, animationChecks, catalogChecks, worldChecks, progressionChecks, aiChecks, lifecycleChecks, actionChecks, movementCommitChecks, turnSettlementChecks, worldTurnChecks, battleCommitChecks, battleChainChecks, combatContextChecks, improvementChecks, aiTacticalChecks, splashChecks, supportActionChecks, aiMovementChecks, aiStrategyChecks, aiStrategySelectionChecks, aiUnitChecks, aiProductionChecks, aiOfferPoolChecks, aiConstructionChecks, aiWorldProductionChecks, commanderDeploymentChecks, hazardDeathChecks, legacyImportChecks, legacyArmyImportChecks, legacyEventChecks, legacyBuildingChecks, legacyFactionChecks, legacyCombatChecks, legacyActionAiChecks, legacyCommerceChecks, sessionAccountChecks, rosterDeploymentChecks, legacyTechnologyChecks, legacyStartupChecks, worldTurnEntryChecks, mapCatalogChecks, legacyHostChecks, jurisdictionChecks, errors = 0,
    unitLayerChecks, armyCapacityChecks, diplomacyChecks, objectiveChecks, playerAiChecks, autoJurisdictionChecks, extensionChecks, commanderDialogueChecks, commonSkillChecks, legacySkillParameterChecks, scenarioRuleChecks, mapColorChecks, limitations = new[] { "Headless scenario/session startup and core rules; rendering and Android require separate integration checks.",
        "Native profile migration, commander purchase/cultivation, session tavern AI, tutorial controller, merge flows, full playthroughs and display/Android integration remain incomplete." } };
Directory.CreateDirectory(Path.Combine(root, "rewrite/reports"));
File.WriteAllText(Path.Combine(root, "rewrite/reports/core_validation.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n");
Console.WriteLine(JsonSerializer.Serialize(report));
