"""Prepare and retain one bounded architecture stage without touching player profiles."""
import argparse
import difflib
import json
from pathlib import Path
import shutil
import sys

sys.dont_write_bytecode = True
from platform_pair import freeze, load, save, sha, source_files

NAME = 'r-planning-lifecycle-20261204'
parser = argparse.ArgumentParser(__doc__)
parser.add_argument('workspace', type=Path)
parser.add_argument('runtime', type=Path)
parser.add_argument('--candidate', default='accepted')
args = parser.parse_args()
root, runtime = args.workspace.resolve(), args.runtime.resolve()
out = root / 'build' / NAME
measured = runtime / 'build' / NAME
before = out / 'qa/before'
target = measured / 'qa/before'
if not target.exists():
    shutil.copytree(before, target)
    if load(target / 'source-inputs.json') != {p.relative_to(target / 'source').as_posix(): sha(p)
                                               for p in source_files(target / 'source')}:
        raise ValueError('Baseline copy differs')
after = measured / 'qa' / args.candidate
if after.exists():
    current = {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
    if current != load(after / 'source-inputs.json'):
        raise ValueError('Candidate drifted; use a new candidate identity for further edits')
else:
    current = freeze(runtime, after / 'source')
baseline = load(target / 'source-inputs.json')
changes = [dict(path=p, before=baseline.get(p), after=current.get(p))
           for p in sorted(baseline.keys() | current.keys()) if baseline.get(p) != current.get(p)]
save(measured / 'source-changes.json', dict(taskChanges=changes))
save(out / 'source-changes.json', dict(taskChanges=changes))
save(out / 'runtime-inputs.json', current)
patch = []
for change in changes:
    rel = change['path']
    source = runtime / rel
    if source.exists():
        dest = out / 'source' / rel
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, dest)
    old = target / 'source' / rel
    patch.extend(difflib.unified_diff(old.read_text(encoding='utf-8-sig').splitlines(True) if old.exists() else [],
        source.read_text(encoding='utf-8-sig').splitlines(True) if source.exists() else [],
        fromfile='a/' + rel, tofile='b/' + rel))
(out / 'runtime-changes.patch').write_text(''.join(patch), encoding='utf-8')
mod_root = root / '颓垣饿鸠/build/story-c15-native-preview/profile/mods'
key = load(mod_root / 'active.json')
mod = mod_root / key
opening = load(mod / 'rewrite/c15-opening.json')
mapping = {'c15v3.h_open.game/n024': 'march'}
for event in opening['conquest7']:
    choices = event.get('popup', {}).get('choices', [])
    if len(choices) == 1 and choices[0]['id'] == 'ack' and not choices[0].get('condition'):
        mapping['event/' + event['id']] = 'ack'
    if event['id'].startswith('c15v3.response.invite.') and {c['id'] for c in choices} == {'stay', 'enter'}:
        stay = next(c for c in choices if c['id'] == 'stay')
        if not stay.get('condition') and all(e['type'] == 'state' for e in stay.get('effects', [])):
            mapping['event/' + event['id']] = 'stay'
fixture = root / 'tools/PerformanceAudit/NavigationRegression/fixtures/tyej0143-opening.json'
save(fixture, mapping)
save(out / 'content-inputs.json', dict(mod=str(mod), modVersion=load(mod / 'mod.json')['version'],
     modManifestSha256=sha(mod / 'mod.json'), openingSha256=sha(mod / 'rewrite/c15-opening.json'),
     choiceFixtureSha256=sha(fixture), explicitChoices=len(mapping)))
print(json.dumps(dict(runtimeInputs=len(current), changes=len(changes), mod=str(mod),
                      openingType=type(opening).__name__)))
