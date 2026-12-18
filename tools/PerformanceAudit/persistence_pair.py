"""Serial persistence checks/timing on frozen sources and actual complete Mod content."""
import argparse
import json
from pathlib import Path
from statistics import median
import subprocess
import shutil
import time

from platform_pair import freeze, load, save, sha, source_files


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('workspace', type=Path)
    parser.add_argument('runtime', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--apk', type=Path, required=True)
    parser.add_argument('--mod', type=Path, required=True)
    parser.add_argument('--candidate', default='after')
    parser.add_argument('--baseline', default='before')
    parser.add_argument('--samples', type=int, default=5)
    parser.add_argument('--diagnose-load', action='store_true', help='Separate instrumented load attribution, never timing evidence')
    parser.add_argument('--load-only', action='store_true', help='Measure the client load path without prior encode/decode batches in the process')
    parser.add_argument('--cases', nargs='+', choices=('original', 'mod-small', 'mod-large'), default=['original', 'mod-small', 'mod-large'])
    args = parser.parse_args()
    root, runtime, out = (p.resolve() for p in (args.workspace, args.runtime, args.output))
    if root / 'build' not in out.parents or not all(name.replace('-', '').isalnum() for name in (args.candidate, args.baseline)) or args.candidate == args.baseline:
        parser.error('Output must be below workspace/build; invalid candidate')
    if not 1 <= args.samples <= 20:
        parser.error('samples must be 1..20')
    if args.diagnose_load and args.load_only:
        parser.error('diagnosis and load-only timing are separate runs')
    before, after = out / ('qa/' + args.baseline), out / ('qa/' + args.candidate)
    if not after.exists():
        freeze(runtime, after / 'source')
    for stage in (before, after):
        actual = {p.relative_to(stage / 'source').as_posix(): sha(p) for p in source_files(stage / 'source')}
        if actual != load(stage / 'source-inputs.json'):
            raise ValueError('Frozen source changed: ' + str(stage))
    if {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)} != load(after / 'source-inputs.json'):
        raise ValueError('Current source differs from candidate; choose a new candidate')
    prefix = 'load-diagnosis-' if args.diagnose_load else 'load-only-' if args.load_only else 'persistence-'
    group = out / ('qa/' + prefix + args.candidate)
    if group.exists():
        raise ValueError('Results already exist; choose a new candidate')
    group.mkdir(parents=True)
    driver = Path(__file__).resolve().parent / 'PersistenceRegression'
    driver_copy = group / 'driver'
    driver_copy.mkdir()
    for name in ('Program.cs', 'PersistenceRegression.csproj'):
        shutil.copyfile(driver / name, driver_copy / name)
    shutil.copyfile(Path(__file__), driver_copy / 'persistence_pair.py')
    deadline = time.monotonic() + 6 * 60 * 60

    def run(command, log):
        with log.open('w', encoding='utf-8') as stream:
            result = subprocess.run(command, stdout=stream, stderr=subprocess.STDOUT, timeout=max(1, deadline - time.monotonic()))
        if result.returncode:
            raise RuntimeError('\n'.join(log.read_text(encoding='utf-8', errors='replace').splitlines()[-12:]))

    inputs = {'apkSha256': sha(args.apk), 'modSha256': sha(args.mod), 'samples': args.samples,
              'cases': args.cases, 'diagnoseLoad': args.diagnose_load,
              'loadOnly': args.load_only,
              'driverSha256': sha(driver / 'Program.cs'), 'serial': True, 'desktopOnly': True,
              'baselineInputs': load(before / 'source-inputs.json'), 'candidateInputs': load(after / 'source-inputs.json')}
    save(group / 'inputs.json', inputs)
    for stage in (before, after):
        run(['dotnet', 'build', str(driver / 'PersistenceRegression.csproj'), '-c', 'Release',
             '--artifacts-path', str(stage / 'persistence-artifacts'), '-p:Ew4SourceRoot=' + str(stage / 'source'), '--nologo', '-v', 'quiet'],
            group / (stage.name + '-build.log'))
    pairs, checks = [], []
    for case, options in [('original', ['--scenario', 'conquest1', '--country', 'fra']),
                          ('mod-small', ['--scenario', 'campaign7_01']), ('mod-large', ['--scenario', 'conquest7'])]:
        if case not in args.cases:
            continue
        for sample in range(0 if args.diagnose_load or args.load_only else -1, args.samples):
            results = {}
            for stage in ((before, after) if sample % 2 == 0 else (after, before)):
                dest = group / f'{case}-{sample}-{stage.name}'
                run(['dotnet', str(stage / 'persistence-artifacts/bin/PersistenceRegression/release/PersistenceRegression.dll'),
                     str(args.apk.resolve()), '-' if case == 'original' else str(args.mod.resolve()), str(dest),
                     *options, *(['--checks'] if sample == -1 else []), *(['--diagnose-load'] if args.diagnose_load else []),
                     *(['--load-only'] if args.load_only else [])], dest.with_suffix('.log'))
                results['before' if stage == before else 'after'] = load(dest / 'result.json')
            for key in ('scenario', 'country', 'encodedBytes', 'sessionHash', 'worldHash', 'roundtripHash',
                        'loadedSessionHash', 'loadedWorldHash', 'outcomes', 'contentReads'):
                if results['before'][key] != results['after'][key]:
                    raise ValueError('Persistence compatibility changed: ' + case + '/' + key + ': ' +
                                     str(results['before'][key])[:900] + ' -> ' + str(results['after'][key])[:900])
            if sample == -1:
                checks.append({'case': case, 'outcomes': results['after']['outcomes'], 'encodedBytes': results['after']['encodedBytes'],
                               'sessionHash': results['after']['sessionHash'], 'worldHash': results['after']['worldHash'],
                               'parallelAndAtomicChecks': True})
            else:
                pairs.append({'case': case, 'sample': sample, 'results': {
                    k: {field: v[field] for field in ('rows', 'loadPhases', 'sessionHash', 'worldHash', 'encodedBytes')}
                    for k, v in results.items()}})
            save(group / 'progress.json', {'checks': checks, 'pairs': pairs})
            print(json.dumps({'case': case, 'sample': sample, 'equivalent': True}), flush=True)
    summary = []
    if args.diagnose_load:
        save(out / ('load-diagnosis-' + args.candidate + '.json'), {
            'errors': 0, 'diagnosticOnly': True, 'notTimingEvidence': True, 'inputs': inputs, 'pairs': pairs})
        print(json.dumps({'errors': 0, 'diagnosticPairs': len(pairs)}), flush=True)
        return
    for case in args.cases:
        rows = [p for p in pairs if p['case'] == case]
        stages = {}
        for stage in (('client-load',) if args.load_only else ('encode', 'decode', 'atomic', 'client-load')):
            values = {}
            for side in ('before', 'after'):
                # Each process has a first operation, then three subsequent operations.
                # Median per process before aggregation avoids treating repeats as independent processes.
                for kind, test in [('first', lambda r: r['sample'] == 0), ('subsequent', lambda r: r['sample'] > 0)]:
                    values[side + '-' + kind] = {
                        key: median(median(r[key] for r in p['results'][side]['rows'] if r['stage'] == stage and test(r)) for p in rows)
                        for key in ('ms', 'allocatedBytes', 'cpuMs', 'gen0', 'gen1', 'gen2')}
            stages[stage] = values
        summary.append({'case': case, 'independentProcessPairs': len(rows), 'stages': stages})
    save(out / (prefix + args.candidate + '-comparison.json'), {
        'errors': 0, 'desktopOnly': True, 'serial': True, 'equivalent': True,
        'inputs': inputs, 'checks': checks, 'summary': summary, 'pairs': pairs})
    print(json.dumps({'errors': 0, 'pairs': len(pairs), 'checkedCases': len(checks)}), flush=True)


if __name__ == '__main__':
    main()
