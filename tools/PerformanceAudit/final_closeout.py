"""One bounded final audit against the released runtime; resume by completed group."""
import argparse
from pathlib import Path
from statistics import median
import subprocess
import sys
import time

sys.dont_write_bytecode = True
from platform_pair import load, save, sha, source_files

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('runtime', type=Path)
p.add_argument('--part', choices=('paired', 'entry', 'trace', 'batch', 'checks', 'hosts', 'summary'), required=True)
args = p.parse_args()
root, runtime = args.workspace.resolve(), args.runtime.resolve()
name = 'r-final-closeout-20261204'
out, measured = root / 'build' / name, runtime / 'build' / name
if load(out / 'checkpoint.json').get('decision'):
    raise SystemExit('Final candidate decision recorded; the optimization audit is closed.')
scripts = Path(__file__).resolve().parent
content = load(out / 'content-inputs.json')
expected = load(out / 'runtime-inputs.json')
assert {f.relative_to(runtime).as_posix(): sha(f) for f in source_files(runtime)} == expected, 'Runtime drift'
apk = root / 'build/release-0.2.57-20261204/assets/ew4-rewrite-0.2.57-20261204-android.apk'
assert sha(Path(content['mod']) / 'mod.json') == content['modManifestSha256'], 'Mod drift'
deadline = time.monotonic() + 21600

def run(script, *options):
    subprocess.run([sys.executable, '-B', str(scripts / script), *map(str, options)],
                   check=True, timeout=max(1, deadline - time.monotonic()))

pair = [runtime, runtime, measured, '--run', '--apk', apk, '--mod', content['mod'],
        '--candidate', 'final', '--change-manifest', out / 'source-changes.json',
        '--story-choices', scripts / 'NavigationRegression/fixtures/tyej0143-opening.json',
        '--auto-battle', '--unplanned-auto']
if args.part == 'paired':
    run('platform_pair.py', *pair, '--samples', 3, '--rounds', 2, '--batch',
        '--label', 'final-paired', '--cases', 'original', 'mod-small', 'mod-large')
elif args.part == 'entry':
    fixture = subprocess.run(['node', str(scripts / 'verify_resource_lifetime.cjs'), str(runtime)],
        check=True, capture_output=True, text=True, timeout=120)
    import json
    resource_result = json.loads(fixture.stdout.strip().splitlines()[-1])
    assert resource_result['errors'] == 0
    save(out / 'resource-fixture.json', resource_result)
    print(resource_result, flush=True)
    run('entry_pair.py', root, runtime, '--phase', name, '--candidate', 'final', '--apk', apk)
elif args.part in ('trace', 'batch'):
    run('platform_pair.py', *pair, '--samples', 1, '--label', 'final-' + args.part,
        '--cases', 'continuous', '--trace' if args.part == 'trace' else '--batch')
elif args.part in ('checks', 'hosts'):
    run('verify_planning_lifecycle.py', root, runtime, '--phase', name, '--' + args.part,
        '--modes', 'runtime-transactions', 'persistence', 'snapshot', 'player-ai', 'lua-condition-work', 'client')
else:
    performance = load(measured / 'final-paired-comparison.json')
    entry = load(out / 'entry-summary.json')
    summaries = []
    for case in ('original', 'mod-small', 'mod-large'):
        rows = [r for r in performance['pairs'] if r['case'] == case]
        keys = ('dispatchMs', 'cpuMs', 'allocatedBytes', 'requestP95Ms', 'requestMaxMs', 'retainedManagedBytes')
        values = {s: {k: median(r['results'][s][k] for r in rows) for k in keys} for s in ('before', 'after')}
        summaries.append(dict(case=case, pairs=len(rows), medians=values,
            dispatchChangePercent=(values['after']['dispatchMs'] / values['before']['dispatchMs'] - 1) * 100,
            perPairDispatchChangePercent=[(r['results']['after']['dispatchMs'] / r['results']['before']['dispatchMs'] - 1) * 100 for r in rows],
            features=rows[0]['results']['before']['features']))
    trace = load(measured / 'final-trace-comparison.json')['pairs'][0]
    batch = load(measured / 'final-batch-comparison.json')['pairs'][0]
    keys = ('finalHash', 'sessionHash', 'RandomState', 'AiRandomState', 'Round', 'ActiveFaction', 'initialWorldHash')
    reference = trace['results']['before']
    assert all(all(r[k] == reference[k] for k in keys) for r in
               (trace['results']['after'], batch['results']['before'], batch['results']['after']))
    cold = []
    for case in ('original', 'mod-small', 'mod-large'):
        rows = [r for r in entry['pairs'] if r['case'] == case]
        cold.append(dict(case=case, medians={s: {k: median(
            r[s]['contentMs'] + r[s]['scenarioMs'] if k == 'coldEntryMs' else r[s][k] for r in rows)
            for k in ('contentMs', 'scenarioMs', 'coldEntryMs', 'loadMs', 'allocatedBytes')} for s in ('before', 'after')}))
    save(out / 'final-summary.json', dict(errors=0, baseline='0.2.57', desktopOnly=True,
        performance=summaries, entry=cold, continuous=dict(rounds=6, commits=trace['traceProof']['commits'],
        perCommitWorldSessionBothRngEqual=True, batchEndpointEqual=True, proof=trace['traceProof'],
        endpoint={k: reference[k] for k in keys}), verification=load(out / 'verification.json')))
    print(dict(errors=0, cases=len(summaries), rounds=6, commits=trace['traceProof']['commits']), flush=True)

checkpoint = load(out / 'checkpoint.json')
checkpoint.setdefault('completed', []).append(args.part)
checkpoint['status'] = 'verifying'
save(out / 'checkpoint.json', checkpoint)
