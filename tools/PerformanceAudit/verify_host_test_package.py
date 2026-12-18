"""Verify an original-content R test APK against its frozen source and signed release."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import struct
import subprocess
import zipfile


def sha(data):
    return hashlib.sha256(data).hexdigest()


def payload(data):
    header = struct.unpack_from("<16sHHIQQQIHHHHHH", data)
    sections = [struct.unpack_from("<IIQQQQIIQQ", data, header[6] + i * header[11]) for i in range(header[12])]
    strings = sections[header[13]]
    names = data[strings[4]:strings[4] + strings[5]]
    section, = [section for section in sections if names[section[0]:].split(b"\0", 1)[0] == b"payload"]
    return data[section[4]:section[4] + section[5]]


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--baseline", type=Path, required=True)
    parser.add_argument("--sdk", type=Path, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--version-code", type=int, required=True)
    parser.add_argument("--application-id", required=True)
    args = parser.parse_args()
    build, apk, baseline = args.build.resolve(), args.apk.resolve(), args.baseline.resolve()
    source = build / "qa/source"
    manifest = json.loads((baseline / "assets/release-manifest.json").read_text("utf-8"))
    old_apk = next(file for file in manifest["files"] if file["name"].endswith(".apk"))
    old_path = baseline / "assets" / old_apk["name"]
    assert sha(old_path.read_bytes()) == old_apk["sha256"], "Baseline APK changed"
    checks = 0

    def check(value, label):
        nonlocal checks
        assert value, label
        checks += 1

    tools = sorted((args.sdk / "build-tools").iterdir())[-1]
    subprocess.run([str(tools / "zipalign.exe"), "-c", "-P", "16", "4", str(apk)], check=True)
    badging = subprocess.check_output([str(tools / "aapt2.exe"), "dump", "badging", str(apk)], encoding="utf-8")
    check(f"name='{args.application_id}'" in badging and f"versionCode='{args.version_code}'" in badging
          and f"versionName='{args.version}'" in badging, "Package identity/version")
    signature = (build / "signature.txt").read_text("utf-8-sig")
    signer = next(line for line in signature.splitlines() if "certificate SHA-256 digest:" in line)
    check(signer in (baseline / "signature.txt").read_text("utf-8-sig"), "Original signing certificate")
    check("Verified using v2 scheme (APK Signature Scheme v2): true" in signature
          and "Verified using v3 scheme (APK Signature Scheme v3): true" in signature, "APK v2/v3 signature")
    frontend = source / "rewrite/Ew4.Web/wwwroot"
    matched, resources, libraries = 0, 0, 0
    extracted = build / "qa/apk-source/rewrite/Ew4.Web/wwwroot"
    with zipfile.ZipFile(apk) as archive, zipfile.ZipFile(old_path) as previous:
        check(archive.testzip() is None, "APK CRC")
        check(not any(name.startswith("assets/performance-mod/") for name in archive.namelist()), "R original-content package")
        check("assets/performance-test.json" not in archive.namelist(), "No bundled Mod descriptor")
        check(archive.read("assets/runtime-content.json") == previous.read("assets/runtime-content.json"), "Same original resource index")
        index = json.loads(archive.read("assets/runtime-content.json"))
        for entry in index["files"]:
            relative = entry["path"]
            name = "assets/" + ("www/content/" + relative[7:] if relative.startswith("client/")
                else "data/" + relative[7:] if relative.startswith("legacy/") else relative)
            data = archive.read(name)
            check(sha(data) == entry["sha256"] and data == previous.read(name), "Base resource: " + name)
            resources += 1
        for path in frontend.rglob("*"):
            if not path.is_file():
                continue
            relative = path.relative_to(frontend)
            data = archive.read("assets/www/" + relative.as_posix())
            check(data == path.read_bytes(), "Exact frontend: " + str(relative))
            destination = extracted / relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(data)
            matched += 1
        compat = json.loads(archive.read("assets/www/compat/manifest.json"))
        check(compat["target"] == "chrome70", "Compatibility target")
        for name, hashes in compat["files"].items():
            check(sha(archive.read("assets/www/" + name)) == hashes["sourceSha256"]
                and sha(archive.read("assets/www/compat/" + name)) == hashes["sha256"], "Compatibility hashes: " + name)
        abis = set()
        for name in archive.namelist():
            if not (name.startswith("lib/") and name.endswith(".so")):
                continue
            data = archive.read(name)
            abi = name.split("/")[1]
            abis.add(abi)
            header = struct.unpack_from("<16sHHIQQQIHHHHHH", data)
            check(header[2] == {"arm64-v8a": 183, "x86_64": 62}[abi], "ELF ABI: " + name)
            for i in range(header[10]):
                segment = struct.unpack_from("<IIQQQQQQ", data, header[5] + i * header[9])
                if segment[0] == 1:
                    check(segment[7] >= 16384 and segment[2] % 16384 == segment[3] % 16384, "ELF 16KiB: " + name)
            libraries += 1
        check(abis == {"arm64-v8a", "x86_64"}, "Both ABIs")
        for abi in sorted(abis):
            blob = archive.read(f"lib/{abi}/libassemblies.{abi}.blob.so")
            staged = build / f"qa/android-artifacts/obj/Ew4.Android/release/app_shared_libraries/{abi}/{abi}/assemblies.{abi}.blob.so"
            check(payload(blob) == staged.read_bytes(), "Exact final assembly store: " + abi)
    freeze = json.loads((build / "qa/source-freeze.json").read_text("utf-8"))
    inputs = json.loads((baseline / "source-inventory.json").read_text("utf-8"))
    for name, record in freeze["runtimeChanges"].items():
        inputs[name] = record["current"]
    generated = [name for name in inputs if name.startswith("rewrite/Ew4.Web/wwwroot/compat/")
                 or name == "rewrite/Ew4.Web/wwwroot/build-info.json"]
    # These outputs were rebuilt from the already-checked modern frontend.
    for name in generated:
        inputs[name] = sha((source / name).read_bytes())
    check(all(sha((source / name).read_bytes()) == digest for name, digest in inputs.items()), "Source unchanged after freeze")
    (build / "source-inputs.json").write_text(json.dumps(dict(sourceRoot=freeze["developmentRoot"],
        authenticatedBaselineInputs=freeze["authenticatedInputs"], files=inputs,
        buildProperties=dict(ApplicationId=args.application_id, ApplicationDisplayVersion=args.version,
            ApplicationVersion=args.version_code, Ew4PerformanceDiagnostics=True, bundledMod=False)), indent=2) + "\n", encoding="utf-8")
    with zipfile.ZipFile(build / "source-delta.zip", "w", zipfile.ZIP_DEFLATED) as delta:
        for name in sorted(freeze["runtimeChanges"]):
            delta.write(source / name, name)
    shutil.copy2(source / "rewrite/Ew4.Web/wwwroot/build-info.json", build / "build-info.json")
    report = dict(checks=checks, errors=0, version=args.version, versionCode=args.version_code,
        applicationId=args.application_id, apk=apk.name, apkBytes=apk.stat().st_size, apkSha256=sha(apk.read_bytes()),
        baseResources=resources, matchedFrontendFiles=matched, compatibilityFiles=len(compat["files"]),
        nativeLibraries=libraries, androidAbis=sorted(abis), pageAlignmentKiB=16, signer=signer,
        sourceInputCount=len(inputs), runtimeChangedFiles=len(freeze["runtimeChanges"]),
        originalContent=True, diagnostics=True, uploaded=False, physicalPhoneTest=False)
    (build / "package-verification.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    (build / "SHA256SUMS.txt").write_text(f"{report['apkSha256']}  {apk.name}\n", encoding="utf-8")
    print(json.dumps(report))


if __name__ == "__main__":
    main()
