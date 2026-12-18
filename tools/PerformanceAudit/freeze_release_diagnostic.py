"""Restore authenticated R release inputs, then freeze the development runtime."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import zipfile


def sha(data):
    return hashlib.sha256(data).hexdigest()


def variants(data, name):
    yield data
    if Path(name).suffix in {
        ".cs", ".csproj", ".js", ".css", ".html", ".targets", ".props",
        ".md", ".json", ".py", ".ps1", ".cjs", ".txt",
    }:
        normalized = data.replace(b"\r\n", b"\n")
        yield normalized
        yield normalized.replace(b"\n", b"\r\n")


def asset_path(name):
    if name.startswith("rewrite/data/"):
        relative = name.removeprefix("rewrite/data/")
        if relative.startswith("client/"):
            relative = "www/content/" + relative.removeprefix("client/")
        elif relative.startswith("legacy/"):
            relative = "data/" + Path(relative).name
        return "assets/" + relative
    if name.startswith("rewrite/Ew4.Web/wwwroot/"):
        return "assets/www/" + name.removeprefix("rewrite/Ew4.Web/wwwroot/")
    return None


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("--project-root", type=Path, required=True)
    parser.add_argument("--release-root", type=Path, required=True)
    parser.add_argument("--development-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--runtime-delta", type=Path, help="Restore a verified runtime delta instead of overlaying a live checkout")
    parser.add_argument("--runtime-inputs", type=Path, help="Source input receipt authenticating --runtime-delta")
    parser.add_argument("--skip-frontend-dependencies", action="store_true")
    args = parser.parse_args()
    root = args.project_root.resolve()
    release = args.release_root.resolve()
    development = args.development_root.resolve()
    output = args.output.resolve()
    assert root / "build" in output.parents
    assert not output.exists(), "Use a new source directory"
    output.mkdir(parents=True)
    inventory = json.loads((release / "source-inventory.json").read_text("utf-8"))
    manifest = json.loads((release / "assets/release-manifest.json").read_text("utf-8"))
    apk_record = next(f for f in manifest["files"] if f["name"].endswith(".apk"))
    apk_path = release / "assets" / apk_record["name"]
    assert sha(apk_path.read_bytes()) == apk_record["sha256"]
    restored = {}
    with zipfile.ZipFile(release / "local-source-delta.zip") as delta, zipfile.ZipFile(apk_path) as apk:
        for name, digest in inventory.items():
            candidates = []
            if name in delta.namelist():
                candidates.append(delta.read(name))
            for candidate_root in (development, root):
                path = candidate_root / name
                if path.is_file():
                    candidates.append(path.read_bytes())
            asset = asset_path(name)
            if asset in apk.namelist():
                candidates.append(apk.read(asset))
            exact = next((v for data in candidates for v in variants(data, name) if sha(v) == digest), None)
            if exact is None:
                data = subprocess.check_output(["git", "show", manifest["source"] + ":" + name], cwd=development)
                exact = next((v for v in variants(data, name) if sha(v) == digest), None)
            assert exact is not None, "Unrecoverable release input " + name
            destination = output / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(exact)
            restored[name] = digest
    assert restored == inventory
    changes = {}
    if args.runtime_delta:
        assert args.runtime_inputs, "A runtime input receipt is required"
        changes = json.loads(args.runtime_inputs.read_text(encoding="utf-8"))["runtimeChanges"]
        with zipfile.ZipFile(args.runtime_delta) as delta:
            assert set(delta.namelist()) == set(changes)
            for name, hashes in changes.items():
                assert not Path(name).is_absolute() and ".." not in Path(name).parts
                data = delta.read(name)
                assert sha(data) == hashes["current"] and inventory.get(name) == hashes["release"], name
                destination = output / name
                destination.parent.mkdir(parents=True, exist_ok=True)
                destination.write_bytes(data)
    else:
        for project in sorted((development / "rewrite").glob("Ew4.*")):
            if not project.is_dir():
                continue
            for source in sorted(project.rglob("*")):
                relative = source.relative_to(development)
                if not source.is_file() or {"bin", "obj", "compat", "node_modules"}.intersection(relative.parts):
                    continue
                if source.suffix not in {".cs", ".csproj", ".js", ".css", ".html", ".xml", ".targets", ".props"} and relative.as_posix() != "rewrite/Ew4.Legacy/vendor/MoonSharp.Interpreter.dll":
                    continue
                data = source.read_bytes()
                name = relative.as_posix()
                if sha(data) == inventory.get(name):
                    continue
                destination = output / relative
                destination.parent.mkdir(parents=True, exist_ok=True)
                destination.write_bytes(data)
                changes[name] = {"release": inventory.get(name), "current": sha(data)}
    if not args.skip_frontend_dependencies:
        shutil.copytree(root / "tools/frontend/node_modules", output / "tools/frontend/node_modules")
    receipt = {
        "release": manifest["version"], "releaseApk": apk_record["sha256"],
        "authenticatedInputs": len(restored), "errors": 0,
        "developmentRoot": str(development), "runtimeChanges": changes,
    }
    (output.parent / "source-freeze.json").write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"authenticatedInputs": len(restored), "runtimeChanges": len(changes), "errors": 0}))


if __name__ == "__main__":
    main()
