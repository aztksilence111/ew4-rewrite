"""Package an authenticated working-tree snapshot without changing the remote source branch."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import zipfile


def sha(data):
    return hashlib.sha256(data).hexdigest()


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("--previous", type=Path, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--date", required=True)
    parser.add_argument("--version-code", type=int, required=True)
    parser.add_argument("--prepare-only", action="store_true")
    parser.add_argument("--author-kit", type=Path)
    args = parser.parse_args()
    build, previous = args.build.resolve(), args.previous.resolve()
    source, web = build / "qa/source", build / "web"
    old_manifest = json.loads((previous / "assets/release-manifest.json").read_text("utf-8"))
    old_inputs = json.loads((previous / "source-inventory.json").read_text("utf-8"))
    freeze = json.loads((build / "qa/source-freeze.json").read_text("utf-8"))
    names = set(old_inputs) | set(freeze["runtimeChanges"])
    inputs = {name: sha((source / name).read_bytes()) for name in sorted(names)}
    inventory_bytes = (json.dumps(inputs, indent=2) + "\n").encode()
    (build / "source-inventory.json").write_bytes(inventory_bytes)
    # Carry forward the authenticated previous source delta and replace its changed inputs.
    with zipfile.ZipFile(previous / "local-source-delta.zip") as prior:
        delta_names = set(prior.namelist()) | {name for name in inputs if inputs[name] != old_inputs.get(name)}
    with zipfile.ZipFile(build / "local-source-delta.zip", "w", zipfile.ZIP_DEFLATED) as delta:
        for name in sorted(delta_names):
            delta.write(source / name, name)
    info = {key: value for key, value in old_manifest.items() if key != "files"}
    info.update(version=args.version, sourceKind="working-tree-snapshot",
                sourceSnapshotSha256=sha(inventory_bytes), androidPackageVersionCode=args.version_code,
                runtimeBuildIdentity=json.loads((source / "rewrite/Ew4.Web/wwwroot/build-info.json").read_text())["source"],
                androidDeviceExecution=False, apkCertificate="MT default AOSP testkey",
                apkCertificateSha256="a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc",
                authorKitVersion="1.1.13")
    (web / "release-info.json").write_text(json.dumps(info, indent=2) + "\n", encoding="utf-8")
    shutil.copy2(build / "RELEASE_NOTES.md", web / "RELEASE_NOTES.md")
    assert not (web / "saves").exists(), "Player data must not be packaged"
    if args.prepare_only:
        print(json.dumps(dict(sourceInputs=len(inputs), sourceSnapshotSha256=info["sourceSnapshotSha256"], prepared=True)))
        return
    assets = build / "assets"
    assets.mkdir(exist_ok=True)
    apk_sources = list((build / "qa/android-artifacts/publish/Ew4.Android/release").glob("*-Signed.apk"))
    assert len(apk_sources) == 1, apk_sources
    apk = assets / f"ew4-rewrite-{args.version}-{args.date}-android.apk"
    shutil.copy2(apk_sources[0], apk)
    archive_path = assets / f"ew4-rewrite-{args.version}-{args.date}-web-win-x64.zip"
    with zipfile.ZipFile(archive_path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for path in sorted(web.rglob("*")):
            if path.is_file():
                archive.write(path, path.relative_to(web).as_posix())
    files = [{"name": path.name, "bytes": path.stat().st_size, "sha256": sha(path.read_bytes())}
             for path in (apk, archive_path)]
    if args.author_kit:
        kit = args.author_kit.resolve()
        target = assets / kit.name
        shutil.copy2(kit, target)
        files.append(dict(name=target.name, bytes=target.stat().st_size, sha256=sha(target.read_bytes())))
    (assets / "release-manifest.json").write_text(json.dumps({**info, "files": files}, indent=2) + "\n", encoding="utf-8")
    (assets / "SHA256SUMS.txt").write_text("".join(f"{item['sha256']}  {item['name']}\n" for item in files), encoding="ascii")
    assert all(sha((source / name).read_bytes()) == digest for name, digest in inputs.items()), "Source changed while packaging"
    report = dict(sourceInputs=len(inputs), sourceChangesAfterPackaging=0, files=files, errors=0)
    (build / "packaging-verification.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report))


if __name__ == "__main__":
    main()
