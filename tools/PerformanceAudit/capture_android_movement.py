"""Capture scheduler, frame, and thermal data during movement on an Android device."""

import argparse
from datetime import datetime, timezone
import json
from pathlib import Path
import re
import subprocess
import sys


def trace_config(package, seconds, api):
    frame_timeline = (
        'data_sources { config { name: "android.surfaceflinger.frametimeline" } }'
        if api >= 31 else ""
    )
    return f"""
buffers {{ size_kb: 65536 fill_policy: RING_BUFFER }}
duration_ms: {seconds * 1000}
data_sources {{ config {{
  name: "linux.ftrace"
  ftrace_config {{
    ftrace_events: "sched/sched_switch"
    ftrace_events: "sched/sched_wakeup"
    ftrace_events: "power/cpu_frequency"
    atrace_categories: "gfx"
    atrace_categories: "view"
    atrace_categories: "input"
    atrace_apps: "{package}"
  }}
}} }}
data_sources {{ config {{ name: "linux.process_stats" }} }}
{frame_timeline}
""".encode("ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="New directory for this single recording")
    parser.add_argument("--adb", default="adb")
    parser.add_argument("--serial", help="Required when several devices are connected")
    parser.add_argument("--package", default="org.ew4.reconstruction")
    parser.add_argument("--seconds", type=int, default=30, choices=range(10, 61), metavar="10-60")
    parser.add_argument("--case", required=True, help="Scenario, renderer and cold/warm condition")
    args = parser.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9_]+(?:\.[A-Za-z0-9_]+)+", args.package):
        parser.error("Invalid Android package name")

    listed = subprocess.check_output([args.adb, "devices"], text=True, timeout=15)
    attached = [fields[0] for line in listed.splitlines() if len(fields := line.split()) == 2 and fields[1] == "device"]
    selected = args.serial or (attached[0] if len(attached) == 1 else None)
    if selected not in attached:
        parser.error("Connect and authorize one Android device, or use --serial with a connected device")
    command = [args.adb, "-s", selected, "shell", "-T"]

    def read(*parts):
        result = subprocess.run([*command, *parts], capture_output=True, timeout=15)
        output = (result.stdout or result.stderr).decode("utf-8", errors="replace").strip()
        return output if result.returncode == 0 else f"Unavailable (exit {result.returncode}): {output}"

    pid = read("pidof", args.package)
    if not re.fullmatch(r"\d+(?: \d+)*", pid):
        parser.error("Open the game at the test battlefield before starting capture")
    api = int(read("getprop", "ro.build.version.sdk"))
    model = read("getprop", "ro.product.model")
    if api < 28:
        parser.error("Perfetto requires Android 9 or newer for this collector")
    webview = read("dumpsys", "webviewupdate")
    package_info = read("dumpsys", "package", args.package)
    metadata = {
        "case": args.case, "package": args.package, "model": model, "api": api, "pid_before": pid,
        "version": [line.strip() for line in package_info.splitlines() if re.match(r"\s*version(?:Code|Name)=", line)],
        "webview": [line.strip() for line in webview.splitlines() if "Current WebView package" in line],
        "frame_timeline_requested": api >= 31, "seconds": args.seconds,
    }
    args.output.mkdir(parents=True, exist_ok=False)

    def snapshot(stage):
        for name, parts in [("gfx", ("gfxinfo", args.package, "framestats")), ("thermal", ("thermalservice",))]:
            (args.output / f"{stage}-{name}.txt").write_text(read("dumpsys", *parts) + "\n", encoding="utf-8")

    snapshot("before")
    metadata["started_utc"] = datetime.now(timezone.utc).isoformat()
    print(f"Recording for {args.seconds}s. Repeat the chosen movement now.", flush=True)
    trace = args.output / "movement.perfetto-trace"
    with trace.open("wb") as stream:
        result = subprocess.run([*command, "perfetto", "--txt", "-c", "-", "-o", "-"],
                                input=trace_config(args.package, args.seconds, api), stdout=stream,
                                stderr=subprocess.PIPE, timeout=args.seconds + 25)
    snapshot("after")
    metadata["pid_after"] = read("pidof", args.package)
    metadata["trace_bytes"] = trace.stat().st_size
    metadata["trace_ok"] = result.returncode == 0 and metadata["trace_bytes"] > 0
    (args.output / "capture.json").write_text(json.dumps(metadata, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    if not metadata["trace_ok"]:
        raise RuntimeError("Perfetto did not return a trace. " + result.stderr.decode("utf-8", errors="replace").strip())
    print(args.output.resolve())


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
        sys.exit(str(error))
