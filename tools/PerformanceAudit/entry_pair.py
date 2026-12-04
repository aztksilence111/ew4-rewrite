"""Measure content preparation and saved-session entry with the same frozen sources."""
import argparse
import json
from pathlib import Path
from statistics import median
import subprocess
import sys
import time

sys.dont_write_bytecode = True
from platform_pair import load, save, sha

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('runtime', type=Path)
p.add_argument('--candidate', default='safe')
p.add_argument('--label', default='entry')
p.add_argument('--phase', default='r-planning-lifecycle-20261204')
p.add_argument('--samples', type=int, default=3)
args = p.parse_args()
root, runtime = args.workspace.resolve(), args.runtime.resolve()
out = root / 'build' / args.phase
qa = runtime / 'build' / args.phase / 'qa'
group = qa / args.label
if group.exists():
    raise ValueError('Entry output already exists')
group.mkdir()
driver = Path(__file__).with_name('EntryRegression')
deadline = time.monotonic() + 21600
def execute(command, label):
    with (group / (label + '.log')).open('w', encoding='utf-8') as stream:
        result = subprocess.run(command, stdout=stream, stderr=subprocess.STDOUT,
                                timeout=max(1, deadline-time.monotonic()))
    if result.returncode:
        raise RuntimeError('\n'.join((group / (label + '.log')).read_text(encoding='utf-8').splitlines()[-12:]))
sides = {'before': qa / 'before', 'after': qa / args.candidate}
for side, folder in sides.items():
    execute(['dotnet', 'build', str(driver / 'EntryRegression.csproj'), '-c', 'Release',
        '--artifacts-path', str(folder / 'artifacts'), '-p:Ew4SourceRoot=' + str(folder / 'source'), '-v:q'], side + '-build')
content = load(out / 'content-inputs.json')
pairs = []
for case, scenario in (('original', 'conquest1'), ('mod-small', 'campaign7_01'), ('mod-large', 'conquest7')):
    for sample in range(args.samples):
        rows = {}
        for side in (('before', 'after') if sample % 2 == 0 else ('after', 'before')):
            dest = group / f'{case}-{sample}-{side}'
            execute(['dotnet', str(sides[side] / 'artifacts/bin/EntryRegression/release/EntryRegression.dll'),
                str(root / 'build/release-0.2.56-20261203/assets/ew4-rewrite-0.2.56-20261203-android.apk'),
                '-' if case == 'original' else content['mod'], str(dest), scenario], dest.name)
            rows[side] = load(dest / 'entry.json')
        if any(rows['before'][k] != rows['after'][k] for k in ('worldHash', 'sessionHash', 'RandomState', 'AiRandomState', 'events', 'units', 'cells')):
            raise ValueError('Entry source/state differs')
        pairs.append(dict(case=case, sample=sample, **rows))
        save(group / 'progress.json', pairs)
        print(json.dumps(dict(case=case, sample=sample, equivalent=True,
            beforeLoadMs=rows['before']['loadMs'], afterLoadMs=rows['after']['loadMs'])), flush=True)
summary = [dict(case=case, medians={side: {key: median(r[side][key] for r in pairs if r['case'] == case)
    for key in ('contentMs', 'scenarioMs', 'encodeMs', 'loadMs', 'allocatedBytes')} for side in sides})
    for case in ('original', 'mod-small', 'mod-large')]
save(out / 'entry-summary.json', dict(errors=0, serial=True, desktopOnly=True, pairs=pairs, summary=summary,
    driverSha256=sha(driver / 'Program.cs')))
