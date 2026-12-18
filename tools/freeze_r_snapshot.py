"""Freeze the current R checkout without changing its branch or staging area."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


parser = argparse.ArgumentParser(__doc__)
parser.add_argument("source", type=Path)
parser.add_argument("build", type=Path)
parser.add_argument("--previous", type=Path, required=True)
args = parser.parse_args()
root, build = args.source.resolve(), args.build.resolve()
target = build / "qa/source"
if target.exists():
    raise SystemExit("Preserve existing snapshot")
prior = json.loads((args.previous / "source-inventory.json").read_text("utf-8"))
names = set(prior)
for path in (root / "rewrite").rglob("*"):
    if not path.is_file():
        continue
    relative = path.relative_to(root)
    if any(part in {"bin", "obj", "node_modules", "local", "reports", ".git"} for part in relative.parts):
        continue
    if relative.parts[1] in {"data", "mod-kit"} or relative.parts[1].startswith("Ew4.") or path.name == "Frontend.Build.targets":
        if path.name != "mod-kit.zip":
            names.add(relative.as_posix())
for relative in ["tools/publish_mod_kit.ps1", "tools/verify_author_kit.py", "tools/configure_mt_signing.ps1", "tools/sync_interface_templates.py"]:
    names.add(relative)
for folder in ["tools/author-kit", "tools/frontend"]:
    for path in (root / folder).rglob("*"):
        if path.is_file() and "node_modules" not in path.parts:
            names.add(path.relative_to(root).as_posix())
changes = {}
for name in sorted(names):
    source = root / name
    if not source.is_file():
        raise FileNotFoundError("Authenticated previous/new source missing: " + name)
    destination = target / name
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, destination)
    current = digest(source)
    if current != prior.get(name):
        changes[name] = {"previous": prior.get(name), "current": current}
shutil.copytree(root / "tools/frontend/node_modules", target / "tools/frontend/node_modules")
record = dict(developmentRoot=str(root), sourceRoot=str(target), runtimeChanges=changes,
              sourceInputs=len(names), previousVersion="0.2.53", errors=0)
(build / "qa/source-freeze.json").write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")
print(json.dumps(dict(sourceInputs=len(names), changedInputs=len(changes), errors=0)))
