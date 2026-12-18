"""Verify a sealed performance package and preserve its reproducible source delta."""
import hashlib
import argparse
import json
import struct
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "build/tyej-perf5-20261126"
QA = OUT / "qa"
SOURCE = QA / "source"
RELEASE = ROOT / "build/release-0.2.50-20261125"
APK = OUT / "欧陆战争4-颓垣饿鸠-性能测试-perf5.apk"
MOD = ROOT / "build/republic-mobile-20261118/颓垣饿鸠-0.1.41-mobile5-rebuild.ew4mod"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def save(name, value):
    (OUT / name).write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def asset(name):
    for prefix, replacement in [("client/", "www/content/"), ("legacy/", "data/"), ("frontend/", "www/")]:
        if name.startswith(prefix):
            return "assets/" + replacement + name[len(prefix):]
    return "assets/" + name


def elf_payload(data):
    header = struct.unpack_from("<16sHHIQQQIHHHHHH", data)
    sections = [struct.unpack_from("<IIQQQQIIQQ", data, header[6] + i * header[11]) for i in range(header[12])]
    strings = sections[header[13]]
    names = data[strings[4]:strings[4] + strings[5]]
    payload, = [s for s in sections if names[s[0]:].split(b"\0", 1)[0] == b"payload"]
    return data[payload[4]:payload[4] + payload[5]]


def main():
    global OUT, QA, SOURCE, APK
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("--revision", type=int, choices=(5, 6), default=5)
    revision = parser.parse_args().revision
    OUT = ROOT / f"build/tyej-perf{revision}-20261126"
    QA, SOURCE = OUT / "qa", OUT / "qa/source"
    APK = OUT / f"欧陆战争4-颓垣饿鸠-性能测试-perf{revision}.apk"
    version, code = f"0.2.50-perf.{revision}", 53 + revision
    inventory = read_json(RELEASE / "source-inventory.json")
    changes = {}
    for project in sorted((SOURCE / "rewrite").glob("Ew4.*")):
        if not project.is_dir():
            continue
        for path in sorted(project.rglob("*")):
            relative = path.relative_to(SOURCE)
            if not path.is_file() or {"bin", "obj", "compat", "node_modules"}.intersection(relative.parts):
                continue
            if path.suffix not in {".cs", ".csproj", ".js", ".css", ".html", ".xml", ".targets", ".props"} and relative.as_posix() != "rewrite/Ew4.Legacy/vendor/MoonSharp.Interpreter.dll":
                continue
            name, digest = relative.as_posix(), sha(path.read_bytes())
            if digest != inventory.get(name):
                changes[name] = {"release": inventory.get(name), "current": digest}
    with zipfile.ZipFile(OUT / "source-delta.zip", "w", zipfile.ZIP_DEFLATED) as delta:
        for name in changes:
            delta.write(SOURCE / name, name)
    descriptor = read_json(QA / "performance-test.json")
    save("performance-test.json", descriptor)
    mod_sha = sha(MOD.read_bytes())
    assert mod_sha == "7c275399fd64e72ab1e5b9876a63f502c120efc1ce8e1ba22c6b684f9b6dc43a"
    save("source-inputs.json", {
        "release": "0.2.50", "authenticatedReleaseInputs": len(inventory), "runtimeChanges": changes,
        "packagedMod": descriptor, "modOriginalSha256": mod_sha,
        "buildProperties": {"Configuration": "Release", "Ew4PerformanceDiagnostics": "true",
                            "ApplicationDisplayVersion": version, "ApplicationVersion": str(code),
                            "Ew4PerformanceModRoot": "qa/packaged-mod", "Ew4PerformanceModDescriptor": "performance-test.json"},
    })
    with zipfile.ZipFile(APK) as package, zipfile.ZipFile(RELEASE / "assets/ew4-rewrite-0.2.50-20261125-android.apk") as official, zipfile.ZipFile(MOD) as original:
        assert package.testzip() is None
        assert "assets/performance-test.ew4mod" not in package.namelist()
        manifest = json.loads(package.read("assets/performance-mod/mod.json"))
        assert manifest == json.loads(original.read("mod.json"))
        for name, digest in manifest["files"].items():
            data = package.read("assets/performance-mod/" + name)
            assert sha(data) == digest and data == original.read(name), name
        assert package.read("assets/runtime-content.json") == official.read("assets/runtime-content.json")
        base = json.loads(package.read("assets/runtime-content.json"))
        for entry in base["files"]:
            name = asset(entry["path"])
            data = package.read(name)
            assert len(data) == entry["bytes"] and sha(data) == entry["sha256"] and data == official.read(name), name
        web = SOURCE / "rewrite/Ew4.Web/wwwroot"
        frontend_files = 0
        for name in package.namelist():
            if name.startswith("assets/www/") and not name.endswith("/"):
                path = web / name[len("assets/www/"):]
                if path.is_file():
                    assert package.read(name) == path.read_bytes(), name
                    frontend_files += 1
        compat = json.loads(package.read("assets/www/compat/manifest.json"))
        assert compat["target"] == "chrome70"
        for name, hashes in compat["files"].items():
            assert sha(package.read("assets/www/" + name)) == hashes["sourceSha256"], name
            assert sha(package.read("assets/www/compat/" + name)) == hashes["sha256"], name
        assert b"backendMs" in package.read("assets/www/app.js")
        assert b"firstShotSubmitted" in package.read("assets/www/movement-diagnostics.js")
        libs = [name for name in package.namelist() if name.startswith("lib/") and name.endswith(".so")]
        for name in libs:
            data = package.read(name)
            header = struct.unpack_from("<16sHHIQQQIHHHHHH", data)
            assert header[2] == (183 if "/arm64-v8a/" in name else 62), name
            for i in range(header[10]):
                segment = struct.unpack_from("<IIQQQQQQ", data, header[5] + i * header[9])
                if segment[0] == 1:
                    assert segment[7] >= 16384 and segment[2] % 16384 == segment[3] % 16384, name
        for abi in ["arm64-v8a", "x86_64"]:
            staged = QA / f"android-artifacts/obj/Ew4.Android/release/app_shared_libraries/{abi}/{abi}/assemblies.{abi}.blob.so"
            assert elf_payload(package.read(f"lib/{abi}/libassemblies.{abi}.blob.so")) == staged.read_bytes()
            assert read_json(QA / f"probe-{abi}/extracted-assemblies.json")["errors"] == 0
        native = (QA / "android-artifacts/obj/Ew4.Android/release/android/assets/arm64-v8a/Ew4.Android.dll").read_bytes()
        assert b"CreatePerformanceTestMod" in native and b"EnsurePerformanceTestMod" not in native
        assert "X-Ew4-Phases".encode("utf-16-le") in native
        if revision >= 6:
            assert b"socModel" in native and b"MemoryConfiguration" in native and b"RecordDiagnosticStartup" in native
            legacy = (QA / "probe-arm64-v8a/runtime/Ew4.Legacy.dll").read_bytes()
            assert all(name in legacy for name in [b"chunks", b"LoadStream", b"Dump"])
            assert b"mapInputBlocked" in package.read("assets/www/app.js")
            assert b"frameGaps" in package.read("assets/www/movement-diagnostics.js")
        build = json.loads(package.read("assets/www/build-info.json"))
    signature = (QA / "signature.txt").read_text(encoding="utf-8-sig")
    assert "c0c6711be760842032e899084ae4214080caf434f35d555b3fabb9304c547f66" in signature
    badging = (QA / "badging.txt").read_text(encoding="utf-8-sig")
    assert f"versionCode='{code}' versionName='{version}'" in badging
    client = read_json(QA / "client-check.json")
    assert client["errors"] == 0
    result = {
        "errors": 0, "version": version, "versionCode": code,
        "applicationId": "org.ew4.reconstruction.diagnostics", "apk": APK.name,
        "bytes": APK.stat().st_size, "sha256": sha(APK.read_bytes()),
        "frontend": build, "frontendMatchedFiles": frontend_files, "compatFiles": len(compat["files"]),
        "baseResources": len(base["files"]), "modResources": len(manifest["files"]), "modScenarios": len(manifest["scenarios"]),
        "modOriginalMatchesMobile13": True, "directAssets": True, "nativeLibraries": len(libs),
        "signatureAnd16KiBAlignmentVerified": True, "assemblyStoresMatchBuild": True,
        "abis": ["arm64-v8a", "x86_64"], "packagedRuleChecksPerAbi": 27,
        "startupAndRequestMetrics": read_json(QA / "packaged-check.json"),
        "ui": read_json(QA / "ui/ui-verification.json"),
        "attack": read_json(QA / "attack/attack-verification.json"), "clientRegression": client,
        "legacyPhoneAnalyzerReports": 2, "legacyPhoneAnalyzerActions": 29,
        "androidDeviceExecution": False, "canUpgradePerf4": True,
        "regressionFixtureCorrection": "ClientWorkflowChecks assumed consumed princess could be claimed again; existing ClientHeadquarters retains ClaimedRewards. Test now verifies one-time reward behavior; runtime behavior unchanged.",
    }
    if revision >= 6:
        result.update({"inputLock": read_json(QA / "input/input-verification.json"),
            "extensions": read_json(QA / "extensions.json"),
            "nativeDisplayComparison": read_json(ROOT / "reverse/phone-performance-20261126/display-comparison.json"),
            "canUpgradePerf5": True, "legacyPhoneAnalyzerReports": 3, "legacyPhoneAnalyzerActions": 64,
            "experienceSampling": ["startup", "entry", "selection", "move", "attack", "mapGestures", "UI", "allApiRequests", "turns", "frameGaps", "longTasks", "renderCpu", "resourceLoads", "deviceConfiguration", "thermalAndBattery"],
            "samplingLimitMinutes": 10})
    save("verification.json", result)
    protected_names = [APK.name, "README.md", "source-inputs.json", "source-delta.zip", "performance-test.json", "verification.json"]
    if revision >= 6:
        protected_names += ["baseline-source-inputs.json", "baseline-source-delta.zip"]
    (OUT / "SHA256SUMS.txt").write_text("\n".join(sha((OUT / name).read_bytes()) + "  " + name for name in protected_names) + "\n", encoding="utf-8")
    print(json.dumps({"errors": 0, "sha256": result["sha256"], "sourceChanges": len(changes), "baseResources": len(base["files"]), "modResources": len(manifest["files"])}))


if __name__ == "__main__":
    main()
