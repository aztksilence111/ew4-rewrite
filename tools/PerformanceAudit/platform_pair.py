"""Freeze shared runtime sources and compare real workloads serially, without player writes."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
from statistics import median
import subprocess
import time

PROJECTS = ('Ew4.Core', 'Ew4.Persistence', 'Ew4.Legacy', 'Ew4.Client', 'Ew4.Mods')


def load(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def save(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=True, indent=2) + '\n', encoding='utf-8')


def sha(path):
    with path.open('rb') as stream:
        h = hashlib.sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            h.update(block)
        return h.hexdigest()


def source_files(runtime):
    for project in PROJECTS:
        for directory, children, names in os.walk(runtime / 'rewrite' / project):
            children[:] = sorted(n for n in children if n not in ('bin', 'obj', '.git'))
            for name in sorted(names):
                p = Path(directory) / name
                if p.suffix not in ('.cs', '.csproj', '.props', '.targets') and not (
                        project == 'Ew4.Legacy' and p.parent.name == 'vendor'
                        and p.name == 'MoonSharp.Interpreter.dll'):
                    continue
                yield p


def freeze(runtime, folder):
    if folder.exists():
        raise ValueError('Refusing to replace an existing source freeze')
    files = {}
    for p in source_files(runtime):
        rel = p.relative_to(runtime)
        dest = folder / rel
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(p, dest)
        files[rel.as_posix()] = sha(dest)
    if not files:
        raise ValueError('No runtime sources')
    save(folder.parent / 'source-inputs.json', files)
    return files


def compare(before, after):
    # A timing comparison is invalid if any rule, start state, RNG or content changed.
    keys = ('mode', 'calls', 'Round', 'ActiveFaction', 'RandomState', 'AiRandomState',
            'finalHash', 'sessionHash', 'sequenceHash', 'rounds', 'features',
            'initialWorldHash', 'scenario', 'country')
    drift = [key for key in keys if before[key] != after[key]]
    if before.get('attacks') != after.get('attacks'):
        drift.append('attacks')
    if before['mode'] == after['mode'] == 'batch':
        # Wall-clock budget changes grouping, not the committed world/RNG.
        drift = [key for key in drift if key != 'calls']
    if drift:
        raise ValueError('Workload or outcome mismatch: ' + ', '.join(drift))


def main():
    p = argparse.ArgumentParser(__doc__)
    p.add_argument('workspace', type=Path)
    p.add_argument('runtime', type=Path)
    p.add_argument('output', type=Path)
    p.add_argument('--prepare', action='store_true')
    p.add_argument('--run', action='store_true')
    p.add_argument('--apk', type=Path)
    p.add_argument('--mod', type=Path)
    p.add_argument('--samples', type=int, default=5)
    p.add_argument('--rounds', type=int, default=1, help='Rounds per non-continuous case; continuous always uses six')
    p.add_argument('--player-attacks', type=int, default=0, help='Real player attacks before each end turn, at most 32')
    p.add_argument('--cold-attack-conditions', action='store_true', help='Clear only fixture condition-result caches before real player attacks')
    p.add_argument('--cases', nargs='+', choices=('original', 'mod-small', 'mod-large', 'continuous'),
                   default=['original', 'mod-small', 'mod-large'])
    p.add_argument('--label', default='paired')
    p.add_argument('--candidate', default='after')
    p.add_argument('--baseline', default='before')
    p.add_argument('--change-manifest', type=Path,
                   help='Require exactly the taskChanges path/before/after hashes in a saved source manifest')
    p.add_argument('--story-choices', type=Path, help='Explicit scene/step to choice IDs; never auto-select an unspecified branch')
    p.add_argument('--trace', action='store_true', help='Separate deterministic per-commit replay')
    p.add_argument('--batch', action='store_true', help='Time the real fast-forward grouping; compare final state, not request count')
    p.add_argument('--auto-battle', action='store_true', help='Exercise player and enemy planning within each full round')
    p.add_argument('--unplanned-auto', action='store_true', help='Use automatic control without configured player tasks')
    p.add_argument('--content-scale', type=int, choices=(1, 2), default=1,
                   help='Add future reinforcement definitions to the full Mod, preserving every existing rule and feature')
    p.add_argument('--dotnet', default='dotnet')
    args = p.parse_args()
    if args.trace and args.batch:
        p.error('Use ordinary --trace for per-commit proof; batch grouping depends on wall time')
    if args.unplanned_auto and not args.auto_battle:
        p.error('--unplanned-auto requires --auto-battle')
    if not 1 <= args.rounds <= 20:
        p.error('rounds must be 1..20')
    if not 0 <= args.player_attacks <= 32:
        p.error('player-attacks must be 0..32')
    root, runtime, out = (v.resolve() for v in (args.workspace, args.runtime, args.output))
    if root / 'build' not in out.parents or out == root / 'build':
        p.error('Output must be below workspace/build')
    if not 1 <= args.samples <= 20 or not all(n.replace('-', '').isalnum() for n in (args.label, args.candidate, args.baseline)) or args.candidate == args.baseline:
        p.error('Invalid samples or label')
    before = out / 'qa' / args.baseline
    if args.prepare:
        files = freeze(runtime, before / 'source')
        print(json.dumps({'prepared': len(files), 'output': str(out)}, ensure_ascii=True), flush=True)
    if not args.run:
        return
    if args.apk is None or args.mod is None:
        p.error('--run requires --apk and --mod')
    apk, mod = args.apk.resolve(), args.mod.resolve()
    if not before.exists():
        p.error('Prepare a baseline before changing runtime code')
    after = out / 'qa' / args.candidate
    if not after.exists():
        freeze(runtime, after / 'source')
    # Reuse only exact frozen sources; do not silently measure an older candidate.
    for stage in (before, after):
        index = {p.relative_to(stage / 'source').as_posix(): sha(p) for p in source_files(stage / 'source')}
        if index != load(stage / 'source-inputs.json'):
            raise ValueError('Frozen source set/content changed: ' + str(stage))
    if {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)} != load(after / 'source-inputs.json'):
        raise ValueError('Candidate source set/content drift; select a new --candidate')
    if args.change_manifest:
        expected = {r['path']: (r.get('before'), r.get('after'))
                    for r in load(args.change_manifest)['taskChanges']}
        left, right = (load(s / 'source-inputs.json') for s in (before, after))
        actual = {name: (left.get(name), right.get(name)) for name in left.keys() | right.keys()
                  if left.get(name) != right.get(name)}
        if actual != expected:
            raise ValueError('Baseline/candidate runtime changes differ from the task manifest; isolate concurrent work first')
    driver = Path(__file__).resolve().parent / 'NavigationRegression'
    group = out / 'qa' / args.label
    if group.exists():
        raise ValueError('Run label already exists; results are never overwritten')
    group.mkdir(parents=True)
    save(group / 'inputs.json', {'apk': str(apk), 'apkSha256': sha(apk), 'mod': str(mod),
        'modManifestSha256': sha(mod / 'mod.json') if mod.is_dir() else sha(mod),
        'driverSha256': sha(driver / 'Program.cs'), 'samples': args.samples, 'cases': args.cases,
        'pairToolSha256': sha(Path(__file__)),
        'changeManifestSha256': sha(args.change_manifest) if args.change_manifest else None,
        'storyChoicesSha256': sha(args.story_choices) if args.story_choices else None,
        'mode': 'batch' if args.batch else 'ordinary',
        'autoBattle': args.auto_battle, 'unplannedAuto': args.unplanned_auto,
        'contentScale': args.content_scale,
        'roundsPerCase': args.rounds,
        'playerAttacksPerRound': args.player_attacks,
        'coldAttackConditions': args.cold_attack_conditions,
        'platform': 'Windows .NET shared C#; not Android execution', 'serial': True})
    deadline = time.monotonic() + 6 * 60 * 60

    def execute(command, log):
        with log.open('w', encoding='utf-8') as stream:
            result = subprocess.run(command, stdout=stream, stderr=subprocess.STDOUT,
                                    timeout=max(1, deadline - time.monotonic()))
        if result.returncode:
            raise RuntimeError('\n'.join(log.read_text(encoding='utf-8', errors='replace').splitlines()[-16:]))

    for stage in (before, after):
        execute([args.dotnet, 'build', str(driver / 'NavigationRegression.csproj'), '-c', 'Release',
                 '--artifacts-path', str(stage / 'artifacts'), '-p:Ew4SourceRoot=' + str(stage / 'source')],
                group / (stage.name + '-build.log'))
    pairs = []
    for case in args.cases:
        options = {'original': ['--scenario', 'conquest1', '--country', 'fra'],
                   'mod-small': ['--scenario', 'campaign7_01'],
                   'mod-large': ['--scenario', 'conquest7'],
                   'continuous': ['--scenario', 'conquest7', '--rounds', '6', '--ack-dialogues']}[case]
        if case != 'continuous' and args.rounds != 1:
            options += ['--rounds', str(args.rounds), '--ack-dialogues']
        if args.player_attacks:
            options += ['--player-attacks', str(args.player_attacks), '--ack-dialogues']
        if args.cold_attack_conditions:
            options += ['--cold-attack-conditions']
        if args.story_choices:
            options += ['--story-choices', str(args.story_choices.resolve()), '--ack-dialogues']
        if args.auto_battle:
            options += ['--auto-battle']
        if args.unplanned_auto:
            options += ['--unplanned-auto']
        if args.content_scale != 1:
            options += ['--content-scale', str(args.content_scale)]
        for sample in range(args.samples):
            results, details, reads = {}, {}, {}
            for stage in ((before, after) if sample % 2 == 0 else (after, before)):
                dest = group / f'{case}-{sample}-{stage.name}'
                dll = stage / 'artifacts/bin/NavigationRegression/release/NavigationRegression.dll'
                execute([args.dotnet, str(dll), str(apk), '-' if case == 'original' else str(mod), str(dest),
                         '--turn', '--turn-only', '--metrics', *(['--batch'] if args.batch else []),
                         *([] if args.trace else ['--no-trace']), *options],
                        group / f'{case}-{sample}-{stage.name}.log')
                results[stage.name] = load(dest / 'turn.json')
                key = 'before' if stage == before else 'after'
                results[key] = results.pop(stage.name)
                details[key] = load(dest / 'turn-detail.json')
                reads[key] = load(dest / 'content-reads.json')
            compare(results['before'], results['after'])
            if args.trace and details['before']['committed'] != details['after']['committed']:
                raise ValueError('Per-commit world/session sequence mismatch')
            if reads['before'] != reads['after']:
                raise ValueError('Actually read content differs')
            pairs.append({'case': case, 'sample': sample, 'results': results,
                          'counts': {k: v['counts'] for k, v in details.items()},
                          'rounds': {k: v['roundResults'] for k, v in details.items()},
                          'traceProof': {'commits': len(details['before']['committed']),
                              'sha256': hashlib.sha256(json.dumps(details['before']['committed'], sort_keys=True).encode()).hexdigest()} if args.trace else None,
                          'phasesMsNestedDoNotAdd': {k: v['phasesMsNestedDoNotAdd'] for k, v in details.items()}})
            save(group / 'progress.json', pairs)
            print(json.dumps({'case': case, 'sample': sample, 'equivalent': True,
                'beforeMs': results['before']['dispatchMs'], 'afterMs': results['after']['dispatchMs']}, ensure_ascii=True), flush=True)
    summary = []
    for case in args.cases:
        rows = [r for r in pairs if r['case'] == case]
        medians = {stage: {key: median(r['results'][stage][key] for r in rows)
            for key in ('dispatchMs', 'allocatedBytes', 'requestP95Ms', 'requestMaxMs')}
            for stage in ('before', 'after')}
        summary.append({'case': case, 'samples': len(rows), 'medians': medians,
                        'features': rows[0]['results']['before']['features']})
    save(out / (args.label + '-comparison.json'), {'errors': 0, 'serial': True, 'equivalent': True,
         'desktopOnly': True, 'summary': summary, 'pairs': pairs})
    print(json.dumps({'errors': 0, 'cases': len(summary), 'pairs': len(pairs)}, ensure_ascii=True), flush=True)


if __name__ == '__main__':
    main()
