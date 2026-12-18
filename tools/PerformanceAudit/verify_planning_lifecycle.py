"""Run affected contracts and both host compilers, retaining only compact receipts."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import time

sys.dont_write_bytecode = True
from platform_pair import load, save, sha, source_files

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('runtime', type=Path)
p.add_argument('--checks', action='store_true')
p.add_argument('--hosts', action='store_true')
p.add_argument('--phase', default='r-planning-lifecycle-20261204')
p.add_argument('--modes', nargs='+', default=('planning-lifecycle', 'scenario', 'scenario-armies', 'snapshot', 'player-ai',
             'persistence', 'lua-condition-work', 'performance', 'client'))
args = p.parse_args()
root, runtime = args.workspace.resolve(), args.runtime.resolve()
name = args.phase
out = root / 'build' / name
qa = runtime / 'build' / name / 'qa'
qa.mkdir(parents=True, exist_ok=True)
expected = load(out / 'runtime-inputs.json')
deadline = time.monotonic() + 21600
def identity():
    return {f.relative_to(runtime).as_posix(): sha(f) for f in source_files(runtime)}
if identity() != expected:
    raise ValueError('Runtime drift before checks')
def execute(command, label):
    result = subprocess.run(command, capture_output=True, text=True, encoding='utf-8', errors='replace',
                            timeout=max(1, deadline - time.monotonic()))
    (qa / (label + '.log')).write_text(result.stdout + result.stderr, encoding='utf-8')
    if result.returncode:
        raise RuntimeError('\n'.join((result.stdout + result.stderr).splitlines()[-16:]))
    return result.stdout
results = load(out / 'verification.json') if (out / 'verification.json').exists() else {}
if args.checks:
    reports = root / 'rewrite/reports'
    before = {str(f.resolve()) for f in reports.glob('*/*') if f.is_dir()}
    execute(['dotnet', 'build', str(runtime / 'rewrite/Ew4.Verify/Ew4.Verify.csproj'), '-c', 'Release',
             '--artifacts-path', str(qa / 'checks'), '-v:q'], 'checks-build')
    results.setdefault('checks', {})
    for mode in args.modes:
        text = execute(['dotnet', str(qa / 'checks/bin/Ew4.Verify/release/Ew4.Verify.dll'), str(root),
                        '--' + mode + '-only'], 'checks-' + mode)
        rows = [json.loads(line) for line in text.splitlines() if line.startswith('{')]
        if not rows or any(row.get('errors') != 0 for row in rows):
            raise ValueError('Missing or failed check result: ' + mode)
        results['checks'][mode] = rows
        save(out / 'verification.json', results)
        print(json.dumps({mode: rows}), flush=True)
    after = {str(f.resolve()) for f in reports.glob('*/*') if f.is_dir()}
    previous = load(out / 'new-test-directories.json') if (out / 'new-test-directories.json').exists() else []
    save(out / 'new-test-directories.json', sorted(set(previous) | (after - before)))
if args.hosts:
    results['hosts'] = {}
    user = Path.home()
    for platform, command in (
        ('Web', ['dotnet', 'build', str(runtime / 'rewrite/Ew4.Web/Ew4.Web.csproj'), '-c', 'Release',
                 '--artifacts-path', str(qa / 'web'), '-v:q']),
        ('Android', [str(user / '.codex/tools/dotnet-android/dotnet.exe'), 'build',
            str(runtime / 'rewrite/Ew4.Android/Ew4.Android.csproj'), '-c', 'Release',
            '--artifacts-path', str(qa / 'android'), '-v:q', '-t:Compile', '-p:RuntimeIdentifier=android-arm64',
            '-p:RuntimeIdentifiers=android-arm64', '-p:AndroidSdkDirectory=' + str(user / '.codex/tools/android-sdk'),
            '-p:JavaSdkDirectory=' + str(user / '.codex/tools/android-jdk')])):
        text = execute(command, platform.lower() + '-build')
        results['hosts'][platform] = dict(success=True, target='Compile ARM64' if platform == 'Android' else 'Build Release',
            tail=text.splitlines()[-6:])
        save(out / 'verification.json', results)
        print(json.dumps({platform: results['hosts'][platform]}), flush=True)
if identity() != expected:
    raise ValueError('Runtime drift after checks')
results['runtimeInputs'] = len(expected)
results['runtimeDrift'] = 0
save(out / 'verification.json', results)
