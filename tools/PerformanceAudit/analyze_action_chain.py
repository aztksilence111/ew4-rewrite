"""Extract bounded action-chain evidence from cumulative phone request groups.

Reads measurements only. It never executes report contents or starts the game.
Phase timings are inclusive; callers must not add parent and child phases.
"""

import argparse
import ast
import hashlib
import json
from pathlib import Path


PHASES = (
    "ai.execute", "ai.execute.move", "ai.execute.strike", "ai.execute.strategic",
    "ai.execute.hold", "ai.execute.production", "ai.endFaction", "ai.layerWork",
    "ai.groups.goalInputs", "ai.groups.goalsWait", "ai.layers.taskCompute",
    "ai.layers.tacticalRange", "ai.layers.moveProjection", "world.validate",
    "world.validate.from.scenario", "world.validate.from.other",
    "world.validate.from.commit", "world.validate.scenario",
    "world.validate.scenarioReferences", "world.validate.cells", "world.copy",
    "action.move.copy", "action.battle.copy", "eventsAndReconcile",
    "ai.independent.pump", "ai.independent.footprint", "ai.factionCommit",
    "sessionInstall", "autoSave", "save.encodeSession", "serialize", "view",
)
COUNTS = (
    "ai.roundJob.completed", "ai.roundJob.plansConsumed", "ai.roundBatch.commits",
    "ai.layers.goalFactsPrepared", "ai.layers.goalTasksSubmitted",
    "ai.layers.goalTasksConsumed", "ai.independent.submitted",
    "ai.independent.windowsObserved", "ai.independent.countriesInspected",
    "ai.independent.localDomainRejected", "ai.independent.overlapping",
    "planning.validation.full", "planning.validation.reuse",
    "planning.isolatedWorldValidationReuse", "validation.units.checked",
    "validation.units.reused", "world.validatedCells",
    "validation.construction.emptyCellsSkipped", "ai.writes.knownTransactions",
    "ai.writes.unknownTransactions", "execution.morale.fullRefreshes",
    "execution.morale.localRefreshes", "execution.morale.visitedUnits",
    "action.battle.ownedCopyAvoided", "action.battle.unitIndexBuilds",
    "action.move.ownedCopyAvoided", "ai.targets.indexInitialCells",
    "ai.targets.occupiedUnitsVisited", "ai.targets.territoryCellsVisited",
    "turn.endFaction.selectedSites", "turn.endFaction.processedSites",
    "turn.endFaction.deathSelectionFallbacks", "ai.roundJob.workerAllocatedBytes",
)
SOURCES = (
    "Ew4.Client/ClientGame.AiBatch.cs", "Ew4.Client/ClientGame.cs",
    "Ew4.Core/WorldAiSteps.cs", "Ew4.Core/WorldAiUnits.cs",
    "Ew4.Core/WorldAi.cs", "Ew4.Core/WorldAiStrategy.cs",
    "Ew4.Core/WorldActions.cs", "Ew4.Core/WorldBattle.cs",
    "Ew4.Core/WorldTurns.cs", "Ew4.Core/GroupAiController.cs",
    "Ew4.Core/StrategicTargetIndex.cs", "Ew4.Core/PlanningScope.cs",
    "Ew4.Core/RuleMetrics.cs", "Ew4.Core/WorldState.cs",
    "Ew4.Core/ScenarioRules.cs", "Ew4.Core/IndependentFactionExecutor.cs",
    "Ew4.Core/CommandOrderReactions.cs", "Ew4.Core/CommandOrderAdvanced.cs",
    "Ew4.Core/RuleExtensions.cs", "Ew4.Core/WorldVictory.cs",
)


def digest(path):
    raw = path.read_bytes()
    return {"path": str(path.resolve()), "bytes": len(raw),
            "sha256": hashlib.sha256(raw).hexdigest()}


def extract(report):
    rows = []
    for encoded_key, group in report["requestGroups"].items():
        route, operation, round_number = json.loads(encoded_key)
        if route != "action" or operation != "ai_batch":
            continue
        phases, counts = group["backendMs"], group["backendCounts"]
        row = {"round": round_number, "requests": group["count"],
               "inclusiveMs": {name: phases[name] for name in PHASES if name in phases},
               "phaseCalls": {name: counts[name + ".calls"] for name in PHASES
                              if name + ".calls" in counts},
               "counts": {name: counts[name] for name in COUNTS if name in counts}}
        row["meanInclusiveMs"] = {
            name: round(value / row["phaseCalls"][name], 6)
            for name, value in row["inclusiveMs"].items()
            if row["phaseCalls"].get(name, 0) > 0}
        rows.append(row)
    return sorted(rows, key=lambda row: row["round"])


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--runtime-root", type=Path, required=True)
    args = parser.parse_args()
    raw = args.source.read_bytes()
    report = json.loads(raw.decode("utf-8-sig"))
    rows = extract(report)
    if not rows or len({row["round"] for row in rows}) != len(rows):
        raise ValueError("Missing or duplicated round aggregates")
    errors = []
    for row in rows:
        if row["counts"].get("ai.roundJob.completed") != 1:
            errors.append(f"round {row['round']}: expected one completed background job")
        if row["counts"].get("ai.layers.goalTasksConsumed", 0) > row["counts"].get("ai.layers.goalTasksSubmitted", 0):
            errors.append(f"round {row['round']}: consumed tasks exceed submitted tasks")
    if errors:
        raise ValueError("; ".join(errors))
    source_snapshot = [digest(args.runtime_root / "rewrite" / name) for name in SOURCES]
    result = {
        "schema": 1, "source": digest(args.source), "version": report["version"],
        "metricsVersion": report.get("metricsVersion"), "rounds": rows,
        "currentRuntimeSourceSnapshot": source_snapshot,
        "limitations": [
            "Only cumulative requestGroups are aggregated; requests and turnRequests are not added.",
            "Phase timings are inclusive. Worker compute can overlap parent waiting.",
            "ai.execute.move can contain an attack after movement.",
            "action.battle.copy counts transaction construction even when the input is retained.",
            "planning.validation.full includes rule objects; it is not a world-scan count.",
            "world.validatedCells is nominal input size, not actual cells scanned.",
            "Missing counters remain absent; absence is not a universally guaranteed zero.",
            "The current source snapshot is newer than this phone APK; it is not the APK source manifest.",
            "No algorithm change, new benchmark, or performance improvement is measured here.",
        ],
        "validation": {"roundRecords": len(rows), "errors": 0},
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    # Validate source syntax without creating a bytecode cache.
    ast.parse(Path(__file__).read_text(encoding="utf-8"))
    print(json.dumps({"roundRecords": len(rows), "errors": 0,
                      "sourceFiles": len(source_snapshot), "output": str(args.output)}, ensure_ascii=False))


if __name__ == "__main__":
    main()
