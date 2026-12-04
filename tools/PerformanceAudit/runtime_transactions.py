"""Freeze the next architecture stage and retain exact runtime/frontend changes."""
import argparse
import difflib
from pathlib import Path
import shutil
import sys

sys.dont_write_bytecode = True
from platform_pair import freeze, load, save, sha, source_files

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('runtime', type=Path)
p.add_argument('--candidate', default='after')
args = p.parse_args()
root, runtime = args.workspace.resolve(), args.runtime.resolve()
name = 'r-runtime-transactions-20261204'
out, measured = root / 'build' / name, runtime / 'build' / name
candidate = measured / 'qa' / args.candidate
current = {f.relative_to(runtime).as_posix(): sha(f) for f in source_files(runtime)}
if candidate.exists():
    if current != load(candidate / 'source-inputs.json'):
        raise ValueError('Candidate source drift; select a new candidate')
else:
    freeze(runtime, candidate / 'source')
baseline = load(measured / 'qa/before/source-inputs.json')
previous = load(root / 'build/r-planning-lifecycle-20261204/runtime-inputs.json')
if baseline != previous:
    raise ValueError('This stage must inherit the accepted planning lifecycle sources')
changes = [dict(path=k, before=baseline.get(k), after=current.get(k)) for k in sorted(baseline.keys() | current.keys())
           if baseline.get(k) != current.get(k)]
save(out / 'source-changes.json', dict(taskChanges=changes))
save(out / 'baseline-inputs.json', baseline)
save(out / 'runtime-inputs.json', current)
patch = []
for row in changes:
    rel = row['path']; source = runtime / rel
    target = out / 'source' / rel; target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)
    old = measured / 'qa/before/source' / rel
    patch += list(difflib.unified_diff(old.read_text(encoding='utf-8-sig').splitlines(True) if old.exists() else [],
        source.read_text(encoding='utf-8-sig').splitlines(True), fromfile='a/'+rel, tofile='b/'+rel))
(out / 'runtime-changes.patch').write_text(''.join(patch), encoding='utf-8')
frontend = {}
for name in ('app.js', 'battlefield.js', 'pixi-battle.js', 'resource-lifetime.js', 'index.html'):
    source = runtime / 'rewrite/Ew4.Web/wwwroot' / name
    rel = source.relative_to(runtime)
    target = out / 'source' / rel; target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target);frontend[rel.as_posix()] = sha(source)
for name in ('RuntimeTransactionChecks.cs',):
    source = runtime / 'rewrite/Ew4.Verify' / name
    target = out / 'source/rewrite/Ew4.Verify' / name; target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)
save(out / 'frontend-inputs.json', frontend)
content = load(root / 'build/r-planning-lifecycle-20261204/content-inputs.json')
mod = Path(content['mod'])
if sha(mod / 'mod.json') != content['modManifestSha256']:
    raise ValueError('Mod content changed; create a separate content identity')
save(out / 'content-inputs.json', content)
print(dict(runtimeInputs=len(current), runtimeChanges=len(changes), frontendInputs=len(frontend), inherited=True))
