"""Verify an original-content R snapshot against authenticated inputs and final APK IL."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile

from PerformanceAudit.verify_host_test_package import payload


def sha(data):
    return hashlib.sha256(data).hexdigest()


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("--baseline", type=Path, required=True)
    args = parser.parse_args()
    build, baseline = args.build.resolve(), args.baseline.resolve()
    source = build / "qa/source"
    manifest = json.loads((build / "assets/release-manifest.json").read_text("utf-8"))
    previous = json.loads((baseline / "assets/release-manifest.json").read_text("utf-8"))
    inventory = json.loads((build / "source-inventory.json").read_text("utf-8"))
    freeze = json.loads((build / "qa/source-freeze.json").read_text("utf-8"))
    checks = 0

    def check(value, label):
        nonlocal checks
        assert value, label
        checks += 1

    for name, digest in inventory.items():
        check(sha((source / name).read_bytes()) == digest, "Frozen input changed: " + name)
    for name, record in freeze["runtimeChanges"].items():
        check(sha((Path(freeze["developmentRoot"]) / name).read_bytes()) == record["current"],
              "Latest runtime changed during release: " + name)
    apk_record = next(item for item in manifest["files"] if item["name"].endswith(".apk"))
    old_record = next(item for item in previous["files"] if item["name"].endswith(".apk"))
    apk, old_apk = build / "assets" / apk_record["name"], baseline / "assets" / old_record["name"]
    check(sha(apk.read_bytes()) == apk_record["sha256"], "Final APK digest")
    check(sha(old_apk.read_bytes()) == old_record["sha256"], "Baseline APK digest")
    with zipfile.ZipFile(apk) as archive, zipfile.ZipFile(old_apk) as old:
        check(not any(name.startswith("assets/performance-mod/") for name in archive.namelist()), "Original-content R")
        check("assets/performance-test.json" not in archive.namelist(), "No forced Mod descriptor")
        check(archive.read("assets/runtime-content.json") == (source / "rewrite/data/runtime-content.json").read_bytes(), "Authenticated resource index")
        resources = json.loads(archive.read("assets/runtime-content.json"))["files"]
        for entry in resources:
            relative = entry["path"]
            name = "assets/" + ("www/content/" + relative[7:] if relative.startswith("client/")
                else "data/" + relative[7:] if relative.startswith("legacy/") else relative)
            data = archive.read(name)
            check(sha(data) == entry["sha256"] and data == (source / "rewrite/data" / relative).read_bytes(), "Authenticated resource: " + name)
            if not relative.startswith("rewrite/"):
                check(data == old.read(name), "Original resource retained: " + name)
        for abi in ("arm64-v8a", "x86_64"):
            staged = build / f"qa/android-artifacts/obj/Ew4.Android/release/app_shared_libraries/{abi}/{abi}/assemblies.{abi}.blob.so"
            check(payload(archive.read(f"lib/{abi}/libassemblies.{abi}.blob.so")) == staged.read_bytes(), "Final assembly store: " + abi)
            entry = (build / f"qa/probe-{abi}/Ew4.Android.dll").read_bytes()
            for token in ("PerformanceBridge", "PerformanceSession", "StartPerformanceSession",
                          "PickPerformanceExport", "CompletePerformanceExport", "diagnosticStartupStages"):
                check(token.encode() not in entry, "Ordinary release excludes native sampler: " + abi + ":" + token)
    report = dict(checks=checks, errors=0, sourceInputs=len(inventory), latestRuntimeFiles=len(freeze["runtimeChanges"]),
                  baseResources=len(resources), finalAssemblyStores=2, samplerTokensAbsentPerAbi=6,
                  originalContent=True, diagnostics=False, androidDeviceExecution=False)
    (build / "snapshot-verification.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report))


if __name__ == "__main__":
    main()
