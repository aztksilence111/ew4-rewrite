"""Isolated functional/scale checks for the shared navigation workspace change."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import zipfile
import hashlib

sys.dont_write_bytecode = True

from platform_pair import freeze, load, save, sha, source_files
from platform_pair import compare

TASK_FILES = ('rewrite/Ew4.Core/HexMap.cs', 'rewrite/Ew4.Core/PlanningQueries.cs', 'rewrite/Ew4.Core/WorldActions.cs')


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('workspace', type=Path)
    parser.add_argument('runtime', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--verify', action='store_true')
    parser.add_argument('--host-build', action='store_true')
    parser.add_argument('--refresh-host-runtime', action='store_true')
    parser.add_argument('--prepare-shared', action='store_true')
    parser.add_argument('--check-manifest-guard', action='store_true')
    parser.add_argument('--diagnose', action='store_true')
    parser.add_argument('--live-integration', action='store_true')
    parser.add_argument('--story-choices', type=Path)
    parser.add_argument('--prepare-choice-fixture', action='store_true')
    parser.add_argument('--candidate', default='shared-after')
    parser.add_argument('--sdk', type=Path, default=Path.home() / '.codex/tools/android-sdk')
    parser.add_argument('--java', type=Path, default=Path.home() / '.codex/tools/android-jdk')
    parser.add_argument('--android-dotnet', type=Path, default=Path.home() / '.codex/tools/dotnet-android/dotnet.exe')
    parser.add_argument('--modes', nargs='+', default=['--navigation-only', '--mountain-installation-only',
                        '--performance-only', '--unit-layers-only', '--movement-morale-only', '--client-only'])
    args = parser.parse_args()
    root, runtime, out = (p.resolve() for p in (args.workspace, args.runtime, args.output))
    if root / 'build' not in out.parents:
        parser.error('Output must be inside workspace/build')
    qa = out / 'qa'
    if args.prepare_choice_fixture:
        mod = next((root / '颓垣饿鸠/dist/0.1.42').glob('*.ew4mod'))
        with zipfile.ZipFile(mod) as package:
            raw = package.read('rewrite/c15-opening.json')
        mapping = {'c15v3.h_open.game/n024': 'march'}
        for event in json.loads(raw)['conquest7']:
            choices = event.get('popup', {}).get('choices', [])
            if len(choices) == 1 and choices[0]['id'] == 'ack' and not choices[0].get('condition'):
                mapping['event/' + event['id']] = 'ack'
            if event['id'].startswith('c15v3.response.invite.') and {c['id'] for c in choices} == {'stay', 'enter'}:
                stay = next(c for c in choices if c['id'] == 'stay')
                if not stay.get('condition') and all(e['type'] == 'state' for e in stay.get('effects', [])):
                    # Preserve the selected Yunnan viewpoint; response effects
                    # still execute through event_choice before AI resumes.
                    mapping['event/' + event['id']] = 'stay'
        fixture_path = Path(__file__).parent / 'NavigationRegression/fixtures/tyej0142-opening.json'
        save(fixture_path, mapping)
        save(out / 'choice-fixture-source.json', dict(modVersion='0.1.42', resource='rewrite/c15-opening.json',
             resourceSha256=hashlib.sha256(raw).hexdigest(), entries=len(mapping),
             rule='Opening march, unconditional single ack events, and response invite stay branches preserving Yunnan; other choices remain undeclared',
             fixtureSha256=sha(fixture_path)))
        print(json.dumps(dict(explicitChoiceEntries=len(mapping))), flush=True)
    if args.check_manifest_guard:
        apk = next((root / 'build/tyej-perf13-20261202').glob('*.apk'))
        mod = next((root / '颓垣饿鸠/dist/0.1.42').glob('*.ew4mod'))
        result = subprocess.run(['python', str(Path(__file__).with_name('platform_pair.py')),
            str(root), str(runtime), str(out), '--run', '--apk', str(apk), '--mod', str(mod),
            '--label', 'manifest-guard', '--change-manifest', str(out / 'source-changes.json')],
            capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=120)
        rejected = result.returncode != 0 and 'isolate concurrent work first' in result.stderr
        save(out / 'manifest-guard.json', dict(rejectedMixedSource=rejected,
             createdTestDirectory=(qa / 'manifest-guard').exists(), exitCode=result.returncode))
        if not rejected or (qa / 'manifest-guard').exists():
            raise ValueError('Mixed-source guard did not reject before starting work')
        print('Mixed-source guard: rejected before build/run', flush=True)
    if args.prepare_shared:
        before = qa / 'shared-before/source'
        after = qa / 'shared-after/source'
        initial = load(qa / 'before/source-inputs.json')
        candidate = freeze(runtime, after)
        common = freeze(runtime, before)
        if common != candidate:
            raise ValueError('Concurrent drift during shared freeze')
        for name in TASK_FILES:
            shutil.copyfile(qa / 'before/source' / name, before / name)
            common[name] = initial[name]
        save(before.parent / 'source-inputs.json', common)
        save(out / 'source-changes.json', dict(initialInputs=len(initial), inputs=len(candidate), baselineInputs=len(common),
             taskChanges=[dict(path=p, before=common.get(p), after=candidate.get(p)) for p in sorted(common.keys() | candidate.keys())
                          if common.get(p) != candidate.get(p)],
             concurrentChanges=[dict(path=p, before=initial.get(p), after=common.get(p)) for p in sorted(initial.keys() | common.keys())
                                if initial.get(p) != common.get(p)],
             rejectedTiming='qa/turn mixed nine concurrent save changes; all samples excluded'))
        print(json.dumps(dict(sharedBaseline=len(common), sharedCandidate=len(candidate), taskChanges=len(TASK_FILES))), flush=True)
    fixture = qa / 'verify-root'
    if not fixture.exists():
        # Preserve original input files; all random accounts/outputs stay in qa.
        shutil.copytree(root / 'rewrite/data', fixture / 'rewrite/data')
        shutil.copytree(runtime / 'rewrite/data/rewrite', fixture / 'rewrite/data/rewrite', dirs_exist_ok=True)
        reports = fixture / 'reverse/reports'
        reports.mkdir(parents=True)
        for p in (root / 'reverse/reports').glob('*.json'):
            shutil.copyfile(p, reports / p.name)
        save(out / 'fixture-inputs.json', {p.relative_to(fixture).as_posix(): sha(p)
             for p in fixture.rglob('*') if p.is_file()})
    for name in ('maps/eastasia_rewrite/impassable/himalaya-cells.json',):
        dest = fixture / name
        if not dest.exists():
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(root / name, dest)
    assets = fixture / 'apk_work/original/assets'
    assets.mkdir(parents=True, exist_ok=True)
    for p in (root / 'apk_work/original/assets').iterdir():
        if p.is_file() and p.suffix in ('.xml', '.btl', '.map', '.bin') and not (assets / p.name).exists():
            shutil.copyfile(p, assets / p.name)
    if not (fixture / 'rewrite/mod-kit').exists():
        shutil.copytree(runtime / 'rewrite/mod-kit', fixture / 'rewrite/mod-kit')
    if args.verify:
        (fixture / 'rewrite/reports').mkdir(parents=True, exist_ok=True)
        dll = qa / 'verify-artifacts/bin/Ew4.Verify/release/Ew4.Verify.dll'
        rows = load(out / 'functional-checks.json') if (out / 'functional-checks.json').exists() else []
        for mode in args.modes:
            mode = '--' + mode.removeprefix('--')
            result = subprocess.run(['dotnet', str(dll), str(fixture), mode],
                                    capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=3600)
            log = qa / ('verify-' + mode[2:] + '.log')
            log.write_text(result.stdout + result.stderr, encoding='utf-8')
            lines = [line for line in result.stdout.splitlines() if line.startswith('{')]
            row = dict(mode=mode, exitCode=result.returncode,
                       result=json.loads(lines[-1]) if lines else None)
            rows = [r for r in rows if r['mode'] != mode] + [row]
            save(out / 'functional-checks.json', rows)
            print(json.dumps(row), flush=True)
            if result.returncode:
                raise RuntimeError('\n'.join((result.stdout + result.stderr).splitlines()[-12:]))
    if args.host_build:
        host = qa / 'host/source'
        frozen = load(qa / args.candidate / 'source-inputs.json')
        if {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)} != frozen:
            raise ValueError('Live runtime drifted from timed candidate')
        if not host.exists():
            for project in (runtime / 'rewrite').glob('Ew4.*'):
                if project.is_dir():
                    shutil.copytree(project, host / 'rewrite' / project.name,
                                    ignore=shutil.ignore_patterns('bin', 'obj', 'compat', 'build-info.json'))
            shutil.copyfile(runtime / 'rewrite/Frontend.Build.targets', host / 'rewrite/Frontend.Build.targets')
            shutil.copytree(runtime / 'tools/frontend', host / 'tools/frontend')
            shutil.copytree(fixture / 'rewrite/data', host / 'rewrite/data')
            shutil.copyfile(runtime / 'rewrite/data/runtime-content.json', host / 'rewrite/data/runtime-content.json')
            host_inputs = {}
            for project in ('Ew4.Android', 'Ew4.Web'):
                for p in (host / 'rewrite' / project).rglob('*'):
                    if p.is_file():
                        host_inputs[p.relative_to(host).as_posix()] = sha(p)
            for name in ('rewrite/Frontend.Build.targets', 'tools/frontend/build.cjs',
                         'tools/frontend/package.json', 'tools/frontend/package-lock.json'):
                host_inputs[name] = sha(host / name)
            save(out / 'host-inputs.json', host_inputs)
            save(out / 'test-inputs.json', {p.relative_to(runtime).as_posix(): sha(p)
                 for p in (runtime / 'rewrite/Ew4.Verify').glob('*') if p.suffix in ('.cs', '.csproj')})
        if any(sha(host / p) != h for p, h in load(out / 'host-inputs.json').items()):
            raise ValueError('Frozen host source changed')
        if args.refresh_host_runtime:
            for name, digest in frozen.items():
                if not (host / name).exists() or sha(host / name) != digest:
                    (host / name).parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(qa / args.candidate / 'source' / name, host / name)
            save(out / 'host-runtime-inputs.json', frozen)
        results = load(out / 'host-builds.json') if (out / 'host-builds.json').exists() else {}
        if args.refresh_host_runtime:
            results = {}
        for name, options in (('Web', []), ('Android', ['-t:Compile', '-p:RuntimeIdentifier=android-arm64',
                '-p:RuntimeIdentifiers=android-arm64', '-p:AndroidSdkDirectory=' + str(args.sdk.resolve()),
                '-p:JavaSdkDirectory=' + str(args.java.resolve())])):
            if results.get(name, {}).get('exitCode') == 0:
                continue
            command = [str(args.android_dotnet.resolve()) if name == 'Android' else 'dotnet',
                       'build', str(host / ('rewrite/Ew4.' + name) / ('Ew4.' + name + '.csproj')),
                       '-c', 'Release', '--artifacts-path', str(qa / ('host/' + name.lower() + '-artifacts')),
                       '--nologo', '-v:q', *options]
            result = subprocess.run(command, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=3600)
            (qa / ('host/' + name.lower() + '-build.log')).write_text(result.stdout + result.stderr, encoding='utf-8')
            results[name] = dict(exitCode=result.returncode, release=True, target='Compile' if name == 'Android' else 'Build',
                                 tail=(result.stdout + result.stderr).splitlines()[-8:])
            save(out / 'host-builds.json', results)
            print(json.dumps({name: results[name]}), flush=True)
            if result.returncode:
                raise RuntimeError('\n'.join((result.stdout + result.stderr).splitlines()[-12:]))
    if args.diagnose:
        measured = runtime / 'build' / out.name
        apk = next((root / 'build/tyej-perf13-20261202').glob('*.apk'))
        mod = next((root / '颓垣饿鸠/dist/0.1.42').glob('*.ew4mod'))
        for label, side, scenario, allocation in (('diagnostic', 'shared-after', 'conquest7', True),
                ('diagnostic-small-before', 'shared-before', 'campaign7_01', False),
                ('diagnostic-small-after', 'shared-after', 'campaign7_01', False)):
            dest = measured / 'qa' / label
            dll = measured / 'qa' / side / 'artifacts/bin/NavigationRegression/release/NavigationRegression.dll'
            command = ['dotnet', str(dll), str(apk), str(mod), str(dest), '--turn', '--turn-only', '--batch',
                '--no-trace', '--metrics', '--request-profile', '--scenario', scenario, '--rounds', '2',
                '--player-attacks', '1', '--cold-attack-conditions', '--ack-dialogues']
            if allocation:
                command.append('--allocation-profile')
            result = subprocess.run(command, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=3600)
            dest.with_suffix('.log').write_text(result.stdout + result.stderr, encoding='utf-8')
            print(json.dumps(dict(diagnostic=label, exitCode=result.returncode, notTimingEvidence=True)), flush=True)
            if result.returncode:
                raise RuntimeError('\n'.join((result.stdout + result.stderr).splitlines()[-12:]))
    if args.live_integration:
        stage = qa / 'live-integration'
        inputs = load(stage / 'source-inputs.json') if (stage / 'source').exists() else freeze(runtime, stage / 'source')
        certified = load(out / 'runtime-inputs.json')
        drift = [p for p in inputs.keys() | certified.keys() if inputs.get(p) != certified.get(p)]
        if any(p in TASK_FILES for p in drift):
            raise ValueError('Navigation task code changed after certification')
        driver = Path(__file__).parent / 'NavigationRegression/NavigationRegression.csproj'
        before_source = stage / 'latest-before/source'
        if not before_source.exists():
            shutil.copytree(stage / 'source', before_source)
            for name in TASK_FILES:
                shutil.copyfile(qa / 'shared-before/source' / name, before_source / name)
        apk = next((root / 'build/tyej-perf13-20261202').glob('*.apk'))
        mod = next((root / '颓垣饿鸠/dist/0.1.42').glob('*.ew4mod'))
        results, reads = {}, {}
        for side, source in (('before', before_source), ('after', stage / 'source')):
            artifacts = stage / ('latest-' + side + '-artifacts')
            result = subprocess.run(['dotnet', 'build', str(driver), '-c', 'Release', '--artifacts-path', str(artifacts),
                '-p:Ew4SourceRoot=' + str(source), '--nologo', '-v:q'], capture_output=True, text=True,
                encoding='utf-8', errors='replace', timeout=3600)
            (stage / (side + '-build.log')).write_text(result.stdout + result.stderr, encoding='utf-8')
            if result.returncode:
                raise RuntimeError(result.stdout + result.stderr)
            dest = stage / (side + '-run-' + str(len(list(stage.glob(side + '-run-*')))))
            command = ['dotnet', str(artifacts / 'bin/NavigationRegression/release/NavigationRegression.dll'),
                str(apk), str(mod), str(dest), '--turn', '--turn-only', '--batch', '--no-trace',
                '--metrics', '--scenario', 'conquest7', '--rounds', '2', '--player-attacks', '1',
                '--cold-attack-conditions', '--ack-dialogues']
            if args.story_choices:
                command += ['--story-choices', str(args.story_choices.resolve())]
            result = subprocess.run(command, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=3600)
            dest.with_suffix('.log').write_text(result.stdout + result.stderr, encoding='utf-8')
            if result.returncode:
                raise RuntimeError(str(dest) + '\n' + '\n'.join((result.stdout + result.stderr).splitlines()[-5:]))
            results[side] = load(dest / 'turn.json')
            reads[side] = load(dest / 'content-reads.json')
        compare(results['before'], results['after'])
        if reads['before'] != reads['after']:
            raise ValueError('Latest paired integration read different content')
        after = results['after']
        actual = {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
        if actual != inputs:
            raise ValueError('Live source changed again during integration check')
        save(out / 'live-inputs.json', inputs)
        save(out / 'live-integration.json', dict(errors=0, build=True, actualCompleteModTwoRoundsEquivalent=True,
            notTimingEvidence=True, sourceInputs=len(inputs), taskDrift=0,
            storyChoices=load(args.story_choices) if args.story_choices else {},
            driverSha256=sha(driver.with_name('Program.cs')),
            certifiedSnapshotDifferences=[dict(path=p, certified=certified.get(p), live=inputs.get(p)) for p in drift],
            finalHash=after['finalHash'], sessionHash=after['sessionHash'], RandomState=after['RandomState'],
            AiRandomState=after['AiRandomState']))
        print(json.dumps(dict(integrationEquivalent=True, foreignChanges=drift, taskDrift=0)), flush=True)


if __name__ == '__main__':
    main()
