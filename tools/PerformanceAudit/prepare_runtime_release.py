"""Overlay certified shared runtime changes onto an isolated release checkout."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys

sys.dont_write_bytecode = True
from platform_pair import load, save, sha, source_files

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('runtime', type=Path)
p.add_argument('release', type=Path)
args = p.parse_args()
root, runtime, release = (x.resolve() for x in (args.workspace, args.runtime, args.release))
stage = root / 'build/r-runtime-transactions-20261204'
expected = load(stage / 'runtime-inputs.json')
assert {f.relative_to(runtime).as_posix(): sha(f) for f in source_files(runtime)} == expected
assert load(stage / 'completion-before-cleanup.json')['correctness']
assert subprocess.check_output(['git', 'status', '--porcelain'], cwd=release).strip() == b''
assert subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=release, text=True).strip() == '3638b39a95399db0d462555ef3fdf7699800a12c'
paths = dict(expected)
paths.update(load(stage / 'frontend-inputs.json'))
paths.update(load(root / 'build/r-equipment-refresh-20261204/source-inputs.json'))
for name in ('Program.cs', 'PreparedScenarioContentChecks.cs', 'PlanningLifecycleChecks.cs', 'RuntimeTransactionChecks.cs'):
    rel = 'rewrite/Ew4.Verify/' + name
    paths[rel] = sha(runtime / rel)
for name in ('README.md', 'ENTRYPOINTS.md', 'RUNTIME_INHERITANCE.md', 'PLANNING_AND_CONTENT_LIFECYCLE.md', 'TRANSACTIONS_AND_SCENE_RESOURCES.md'):
    rel = 'rewrite/mod-kit/docs/porting/' + name
    paths[rel] = sha(runtime / rel)
changed = []
for rel, digest in paths.items():
    src, dest = runtime / rel, release / rel
    assert sha(src) == digest, rel
    if not dest.exists() or sha(dest) != digest:
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(src, dest)
        changed.append(rel)
for rel, digest in expected.items():
    assert sha(release / rel) == digest, rel
save(root / 'build/release-0.2.57-20261204/certified-overlay.json', dict(
    baseline='3638b39a95399db0d462555ef3fdf7699800a12c', runtimeInputs=len(expected),
    source=str(runtime), destination=str(release), changed=changed, certifiedInputs=paths, errors=0))
print(json.dumps(dict(runtimeInputs=len(expected), changed=len(changed), errors=0)))
