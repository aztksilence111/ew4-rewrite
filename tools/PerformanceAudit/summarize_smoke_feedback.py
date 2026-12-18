"""Archive supplied feedback and summarize movement-only evidence without a desktop/phone comparison."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import statistics


def stats(values):
    values = sorted(values)
    return dict(count=len(values), medianMs=statistics.median(values), maximumMs=max(values),
                over16ms=sum(v > 16.7 for v in values), over33ms=sum(v > 33.3 for v in values)) if values else None


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--screenshots", nargs="*", type=Path, default=[])
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    archived = args.output / "inputs"
    archived.mkdir(exist_ok=True)
    files = []
    for path in [args.report, *args.screenshots]:
        raw = path.read_bytes()
        target = archived / path.name
        if target.exists():
            assert target.read_bytes() == raw, "Do not replace an original input"
        else:
            target.write_bytes(raw)
        files.append(dict(file=path.name, bytes=len(raw), sha256=hashlib.sha256(raw).hexdigest()))
    report = json.loads(args.report.read_text(encoding="utf-8-sig"))
    moves = [row for row in report["actions"] if row["op"] == "move"]
    intervals = [interval for row in moves for interval in row.get("frameIntervalsMs", [])]
    summary = dict(inputs=files, version=report["version"], device=report["device"],
        actionStatuses=dict(Counter(row["status"] for row in report["actions"])), moves=len(moves),
        moveStatus=dict(Counter(row["status"] for row in moves)),
        moveFrameIntervals=stats(intervals), frameHistogram=dict(sorted(Counter(round(v / 11.1) for v in intervals).items())),
        moveFirstDisplacement=stats(row["stages"]["firstDisplacementSubmitted"] for row in moves if "firstDisplacementSubmitted" in row["stages"]),
        moveDispatch=stats(row["dispatchMs"] for row in moves),
        deviceSamples=report["deviceSamples"], rendering=report["rendering"],
        frameGaps=report["frameGaps"], longTasks=report["longTasks"],
        dropped={key: value for key, value in report.items() if key.startswith("dropped")},
        limitations=["No per-emitter timings or particle birth counts are present.",
                     "Longest overall frames include far zoom; they do not identify smoke as their cause."])
    (args.output / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({key: summary[key] for key in ["moves", "moveStatus", "moveFrameIntervals", "frameHistogram", "moveFirstDisplacement", "moveDispatch", "dropped"]}))


if __name__ == "__main__":
    main()
