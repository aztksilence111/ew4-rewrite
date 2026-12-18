"""Summarize exported phone movement reports without changing their inputs."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import statistics


def distribution(values):
    values = list(values)
    if not values:
        return None
    return {
        "count": len(values),
        "medianMs": round(statistics.median(values), 3),
        "minimumMs": round(min(values), 3),
        "maximumMs": round(max(values), 3),
    }


def summarize(path):
    raw = path.read_bytes()
    report = json.loads(raw.decode("utf-8-sig"))
    if report.get("schema") != 1:
        raise ValueError("Unsupported report schema")
    actions = report["actions"]
    operations = {}
    for op in ("select", "move", "attack"):
        completed = [a for a in actions if a["op"] == op and a["status"] == "complete"]
        measurements = {"dispatch": distribution(a["dispatchMs"] for a in completed)}
        stages = {
            "select": ("selectionSubmitted",),
            "move": ("firstDisplacementSubmitted", "readySubmitted"),
            "attack": ("attackAnimationSubmitted", "firstShotSubmitted", "damageSubmitted", "readySubmitted"),
        }[op]
        for stage in stages:
            measurements[stage] = distribution(a["stages"][stage] for a in completed if stage in a["stages"])
        phase_names = sorted({name for a in completed for name in a.get("backendMs", {})})
        measurements["backendPhases"] = {
            name: distribution(a["backendMs"][name] for a in completed if name in a.get("backendMs", {}))
            for name in phase_names
        }
        if op == "move":
            measurements["afterDispatchToFirstDisplacement"] = distribution(
                a["stages"]["firstDisplacementSubmitted"] - a["dispatchMs"] for a in completed
            )
            measurements["afterArrivalToReady"] = distribution(
                a["stages"]["readySubmitted"] - a["stages"]["arrived"] for a in completed
            )
            measurements["dispatchFractionOfStartMedian"] = statistics.median(
                a["dispatchMs"] / a["stages"]["firstDisplacementSubmitted"] for a in completed
            ) if completed else None
            groups = {
                "twoSteps": [a for a in completed if a.get("steps") == 2],
                "occupation": [a for a in completed if a.get("occupation")],
                "friendly": [a for a in completed if a.get("occupation") is False],
            }
            measurements["groups"] = {
                label: {
                    "count": len(group),
                    "dispatch": distribution(a["dispatchMs"] for a in group),
                    "firstDisplacementSubmitted": distribution(a["stages"]["firstDisplacementSubmitted"] for a in group),
                }
                for label, group in groups.items()
            }
        operations[op] = measurements
    intervals = [v for a in actions for v in a.get("frameIntervalsMs", [])]
    samples = report.get("deviceSamples") or []
    elapsed = samples[-1]["elapsedMs"] - samples[0]["elapsedMs"] if len(samples) > 1 else None
    cpu = samples[-1]["processCpuMs"] - samples[0]["processCpuMs"] if len(samples) > 1 else None
    requests = report.get("requests", report.get("turnRequests", []))
    request_groups = sorted({a.get("route", "action") + "/" + a["op"] for a in requests})
    return {
        "file": path.name,
        "sha256": hashlib.sha256(raw).hexdigest(),
        "bytes": len(raw),
        "device": report["device"],
        "build": report["version"],
        "startedAt": report["startedAt"],
        "endedBecause": report["endedBecause"],
        "actionCount": len(actions),
        "statuses": dict(Counter(a["status"] for a in actions)),
        "droppedActions": report.get("droppedActions"),
        "contexts": [json.loads(value) for value in sorted({json.dumps(a["context"], sort_keys=True) for a in actions})],
        "renderContexts": [json.loads(value) for value in sorted({json.dumps(a["render"], sort_keys=True) for a in actions if a.get("render")})],
        "operations": operations,
        "experience": {
            "requestCount": len(requests),
            "requestGroups": {key: {
                "count": len(group := [a for a in requests if a.get("route", "action") + "/" + a["op"] == key]),
                "dispatch": distribution(a["dispatchMs"] for a in group if "dispatchMs" in a),
                "completed": distribution(a["stages"]["completed"] for a in group if "completed" in a.get("stages", {})),
            } for key in request_groups},
            "turns": report.get("turns", []), "entriesAndTurns": report.get("experience", []),
            "interactionCount": len(report.get("interactions", [])),
            "interactionFeedback": distribution(a["feedbackSubmittedMs"] for a in report.get("interactions", []) if "feedbackSubmittedMs" in a),
            "frameGaps": report.get("frameGaps"), "longTasks": report.get("longTasks"),
            "rendering": report.get("rendering"), "resources": report.get("resources"),
            "observed": report.get("observed"), "droppedRequests": report.get("droppedRequests"),
            "droppedInteractions": report.get("droppedInteractions"),
        },
        "frameIntervals": {
            "summary": distribution(intervals),
            "over50Ms": sum(v > 50 for v in intervals),
            "over100Ms": sum(v > 100 for v in intervals),
            "truncatedActions": sum(bool(a.get("framesTruncated")) for a in actions),
        },
        "deviceSamples": {
            "count": len(samples),
            "thermalStatuses": sorted({v["thermalStatus"] for v in samples if v["thermalStatus"] is not None}),
            "pssMiB": [round(v["processPssKiB"] / 1024, 3) for v in samples if v["processPssKiB"] is not None],
            "elapsedMs": elapsed,
            "hostProcessCpuMs": cpu,
            "batteryTemperaturesC": sorted({v["batteryTemperatureC"] for v in samples if v.get("batteryTemperatureC") is not None}),
            "pluggedStates": sorted({v["plugged"] for v in samples if v.get("plugged") is not None}),
        },
    }


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("reports", nargs="+", type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    result = {"method": "Complete actions, median and observed range, no percentile extrapolation", "reports": [
        summarize(path) for path in args.reports
    ]}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({
        "reports": len(result["reports"]),
        "actions": sum(r["actionCount"] for r in result["reports"]),
        "droppedActions": sum(r["droppedActions"] for r in result["reports"]),
    }))


if __name__ == "__main__":
    main()
