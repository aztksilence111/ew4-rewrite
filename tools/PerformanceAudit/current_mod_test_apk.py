"""Freeze the accepted current host and installed Mod, then build a local diagnostic APK."""
import argparse
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import xml.etree.ElementTree as ET
import zipfile

from platform_pair import load, save, sha, source_files
from mod_diagnostic_package import payload


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('root', type=Path)
    parser.add_argument('runtime', type=Path)
    parser.add_argument('--prepare', action='store_true')
    parser.add_argument('--build', action='store_true')
    parser.add_argument('--verify', action='store_true')
    parser.add_argument('--checks', action='store_true')
    parser.add_argument('--save-checks', action='store_true')
    parser.add_argument('--collect', action='store_true')
    parser.add_argument('--cleanup-plan', action='store_true')
    parser.add_argument('--finish', action='store_true')
    args = parser.parse_args()
    root, runtime = args.root.resolve(), args.runtime.resolve()
    out = root / 'build/tyej-perf14-20261203'
    qa, source = out / 'qa', out / 'qa/source'
    apk = out / '欧陆战争4-颓垣饿鸠-性能测试-perf14.apk'
    version, code, app_id = '0.2.55-perf.14', 68, 'org.ew4.reconstruction.diagnostics.mt'
    tools_root = Path.home() / '.codex/tools'
    dotnet, sdk, java = tools_root / 'dotnet-android/dotnet.exe', tools_root / 'android-sdk', tools_root / 'android-jdk'
    build_tools = sorted((sdk / 'build-tools').iterdir())[-1]
    env = dict(os.environ, JAVA_HOME=str(java), PYTHONUTF8='1')

    def run(command, name, cwd=source):
        with (qa / name).open('w', encoding='utf-8') as stream:
            p = subprocess.run([str(v) for v in command], cwd=cwd, env=env,
                               stdout=stream, stderr=subprocess.STDOUT, timeout=21600)
        if p.returncode:
            raise RuntimeError(name + '\n' + '\n'.join((qa / name).read_text(encoding='utf-8', errors='replace').splitlines()[-12:]))

    if args.finish:
        receipt = load(out / 'cleanup.json')
        assert receipt['phase'] == 'complete' and not receipt['remaining'] and not receipt['protectedChanges'] and receipt['gitUnchanged']
        inputs, verified = load(out / 'source-inputs.json'), load(out / 'verification.json')
        assert sha(apk) == verified['apkSha256']
        assert inputs['runtime'] == {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
        verified.update(status='ready-for-phone-test', cleanup={k: receipt[k] for k in ('files', 'bytes', 'remaining', 'protectedChanges', 'gitUnchanged')})
        save(out / 'verification.json', verified)
        save(out / 'completion.json', dict(status='awaiting-phone-feedback', errors=0, apk=apk.name,
             apkSha256=verified['apkSha256'], version=version, versionCode=code, modVersion=inputs['modVersion'],
             runtimeInputs=len(inputs['runtime']), runtimeDrift=0, phoneExecution=False,
             playerDataChanged=False, playerServiceChanged=False, cleanup=verified['cleanup']))
        print(json.dumps(dict(status=verified['status'], cleanup=verified['cleanup'])), flush=True)
        return

    if args.prepare:
        if out.exists():
            raise ValueError('Do not overwrite an existing package job')
        source.mkdir(parents=True)
        accepted = load(root / 'build/r-auto-battle-20261203/runtime-inputs.json')
        current = {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
        if current != accepted:
            raise ValueError('Current host differs from final automatic-battle acceptance')
        excluded = {'bin', 'obj', 'compat', 'node_modules', 'reports', 'build', '.git',
                    'saves', 'profiles', 'profile', 'content-mods', 'startup-assets'}
        for project in (runtime / 'rewrite').glob('Ew4.*'):
            if project.is_dir():
                shutil.copytree(project, source / 'rewrite' / project.name,
                    ignore=lambda folder, names: [n for n in names if n in excluded or n == 'build-info.json'])
        shutil.copy2(runtime / 'rewrite/Frontend.Build.targets', source / 'rewrite/Frontend.Build.targets')
        shutil.copytree(runtime / 'tools/frontend', source / 'tools/frontend')
        shutil.copytree(runtime / 'rewrite/data', source / 'rewrite/data')
        shutil.copytree(runtime / 'rewrite/mod-kit', source / 'rewrite/mod-kit', ignore=shutil.ignore_patterns('bin', 'obj', 'node_modules'))
        index = load(source / 'rewrite/data/runtime-content.json')
        for row in index['files']:
            p = source / 'rewrite/data' / row['path']
            if p.stat().st_size != row['bytes'] or sha(p) != row['sha256']:
                raise ValueError('Base resource index mismatch: ' + row['path'])
        mods = root / '颓垣饿鸠/build/story-c15-native-preview/profile/mods'
        key = load(mods / 'active.json')
        installed = mods / key
        manifest = load(installed / 'mod.json')
        if sha(installed / 'mod.json') != key or manifest['version'] != '0.1.43-preview.3':
            raise ValueError('Unexpected latest installed Mod identity')
        packaged = qa / 'packaged-mod'
        packaged.mkdir()
        for name, digest in manifest['files'].items():
            target = (packaged / name).resolve()
            if packaged.resolve() not in target.parents or sha(installed / name) != digest:
                raise ValueError('Invalid installed Mod file: ' + name)
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(installed / name, target)
        shutil.copy2(installed / 'mod.json', packaged / 'mod.json')
        save(qa / 'performance-test.json', dict(key=key, bytes=sum((packaged / name).stat().st_size for name in manifest['files'])))
        with zipfile.ZipFile(qa / 'current.ew4mod', 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=1) as z:
            for name in sorted([*manifest['files'], 'mod.json']):
                z.write(packaged / name, name)
        rows = load(packaged / 'legacy/commanders.json')['commanders']
        rows = rows.values() if isinstance(rows, dict) else rows
        commanders = {row['id']: row for row in rows}
        xml = {row.attrib['id']: row.attrib for row in ET.parse(packaged / 'original/def_commander.xml').getroot()}
        for row in commanders.values():
            if int(row['drawlots']) != int(xml[str(row['legacy_id'])]['drawlots']):
                raise ValueError('Commander JSON/XML drawlots mismatch: ' + row['id'])
        for name in load(root / '颓垣饿鸠/source/commander-ownership.json'):
            if int(commanders[name]['drawlots']) != 0 or int(xml[name.rsplit('.', 1)[1]]['drawlots']) != 0:
                raise ValueError('Scenario-only commander in recruitment pool: ' + name)
        for name in ('probe_android_managed.py', 'decode_android_assemblies.ps1', 'test_diagnostic_request_metrics.cjs'):
            dest = source / 'tools' / name
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(runtime / 'tools' / name, dest)
        inputs = {p.relative_to(source).as_posix(): sha(p) for p in source.rglob('*')
            if p.is_file() and 'node_modules' not in p.relative_to(source).parts}
        save(out / 'source-inputs.json', dict(files=inputs, runtime=current, runtimeRoot=str(runtime),
            installedMod=str(installed), modKey=key, modVersion=manifest['version'], modFiles=manifest['files'],
            modBaseRevision=manifest['baseRevision'], modLogicRevision=manifest['logicRevision'],
            version=version, versionCode=code, applicationId=app_id, baseResources=len(index['files']),
            addedDiagnosticContext=['playerAiEnabled', 'autoBattle', 'autoBattleTurnsRemaining', 'endingTurn']))
        save(out / 'performance-test.json', load(qa / 'performance-test.json'))
        if current != {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}:
            raise ValueError('Runtime changed during source freeze')
        print(json.dumps(dict(prepared=True, runtimeInputs=len(current), baseResources=len(index['files']), modVersion=manifest['version'], modResources=len(manifest['files']))), flush=True)
    inputs = load(out / 'source-inputs.json')
    if any(sha(source / name) != digest for name, digest in inputs['files'].items()):
        raise ValueError('Frozen package input changed')
    if args.build:
        if apk.exists():
            raise ValueError('Do not replace a delivered APK')
        run(['node', 'tools/frontend/build.cjs'], 'frontend-build.log')
        run([dotnet, 'build', 'rewrite/Ew4.Android/Ew4.Android.csproj', '-c', 'Release', '-t:SignAndroidPackage',
             '--artifacts-path', qa / 'android-artifacts', '-p:AndroidSdkDirectory=' + str(sdk), '-p:JavaSdkDirectory=' + str(java),
             '-p:Ew4PerformanceDiagnostics=true', '-p:Ew4PackagedModRoot=' + str(qa / 'packaged-mod'),
             '-p:Ew4PackagedModDescriptor=' + str(qa / 'performance-test.json'), '-p:ApplicationId=' + app_id,
             '-p:ApplicationDisplayVersion=' + version, '-p:ApplicationVersion=' + str(code), '--nologo', '-v:minimal'], 'android-build.log')
        packages = list((qa / 'android-artifacts').rglob('*-Signed.apk'))
        if len(packages) != 1:
            raise ValueError('Expected one signed APK')
        shutil.copy2(packages[0], apk)
        sidecar = packages[0].with_suffix('.apk.idsig')
        if sidecar.exists():
            shutil.copy2(sidecar, apk.with_suffix('.apk.idsig'))
        save(out / 'build-info.json', load(source / 'rewrite/Ew4.Web/wwwroot/build-info.json'))
        print(json.dumps(dict(built=True, bytes=apk.stat().st_size, sha256=sha(apk))), flush=True)
    if args.verify:
        run([build_tools / 'apksigner.bat', 'verify', '--verbose', '--print-certs', apk], 'signature.log')
        run([build_tools / 'aapt2.exe', 'dump', 'badging', apk], 'badging.log')
        run([build_tools / 'zipalign.exe', '-c', '-P', '16', '4', apk], 'alignment.log')
        signature = (qa / 'signature.log').read_text(encoding='utf-8')
        assert 'a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc' in signature
        assert all(f'Verified using v{s} scheme' in signature for s in (2, 3))
        assert all('true' in line for line in signature.splitlines() if 'Verified using v2 scheme' in line or 'Verified using v3 scheme' in line)
        badging = (qa / 'badging.log').read_text(encoding='utf-8')
        assert f"name='{app_id}'" in badging and f"versionCode='{code}'" in badging and f"versionName='{version}'" in badging
        assert '欧陆战争4：颓垣饿鸠 性能测试' in badging
        checks = 0
        def check(value, name):
            nonlocal checks
            if not value:
                raise ValueError(name)
            checks += 1
        with zipfile.ZipFile(apk) as z:
            check(z.testzip() is None, 'APK CRC')
            check(json.loads(z.read('assets/performance-test.json')) == load(out / 'performance-test.json'), 'Bundled descriptor')
            for name in [*inputs['modFiles'], 'mod.json']:
                check(z.read('assets/performance-mod/' + name) == (qa / 'packaged-mod' / name).read_bytes(), name)
            check(z.read('assets/runtime-content.json') == (source / 'rewrite/data/runtime-content.json').read_bytes(), 'Base resource index')
            for row in load(source / 'rewrite/data/runtime-content.json')['files']:
                n = row['path']
                n = 'www/content/' + n[7:] if n.startswith('client/') else 'data/' + n[7:] if n.startswith('legacy/') else n
                check(__import__('hashlib').sha256(z.read('assets/' + n)).hexdigest() == row['sha256'], n)
            for path in (source / 'rewrite/Ew4.Web/wwwroot').rglob('*'):
                if path.is_file():
                    check(z.read('assets/www/' + path.relative_to(source / 'rewrite/Ew4.Web/wwwroot').as_posix()) == path.read_bytes(), str(path))
            compat = json.loads(z.read('assets/www/compat/manifest.json'))
            for name, hashes in compat['files'].items():
                check(__import__('hashlib').sha256(z.read('assets/www/' + name)).hexdigest() == hashes['sourceSha256']
                    and __import__('hashlib').sha256(z.read('assets/www/compat/' + name)).hexdigest() == hashes['sha256'], name)
            check('正在读取操作'.encode() not in z.read('assets/www/app.js'), 'Silent selection')
            check(all(n.encode() in z.read('assets/www/app.js') for n in inputs['addedDiagnosticContext']), 'Automatic battle diagnostic context')
            for abi, machine in [('arm64-v8a', 183), ('x86_64', 62)]:
                natives = [n for n in z.namelist() if n.startswith('lib/' + abi + '/') and n.endswith('.so')]
                check(bool(natives), abi)
                for name in natives:
                    data = z.read(name)
                    h = struct.unpack_from('<16sHHIQQQIHHHHHH', data)
                    check(h[2] == machine, name)
                    for i in range(h[10]):
                        segment = struct.unpack_from('<IIQQQQQQ', data, h[5] + i * h[9])
                        if segment[0] == 1:
                            check(segment[7] >= 16384 and segment[2] % 16384 == segment[3] % 16384, name)
                blobs = [p for p in (qa / 'android-artifacts').rglob('assemblies.' + abi + '.blob.so')
                         if p.parent.name == abi and p.parent.parent.name == abi]
                check(len(blobs) == 1 and payload(z.read('lib/' + abi + '/libassemblies.' + abi + '.blob.so')) == blobs[0].read_bytes(), abi + ' exact assembly store')
        check(all(sha(source / name) == h for name, h in inputs['files'].items()), 'Frozen source identity')
        result = dict(errors=0, checks=checks, apk=apk.name, apkBytes=apk.stat().st_size, apkSha256=sha(apk),
                      applicationId=app_id, version=version, versionCode=code, signing='mt-default',
                      modKey=inputs['modKey'], modVersion=inputs['modVersion'], modResources=len(inputs['modFiles']),
                      baseResources=inputs['baseResources'], runtimeInputs=len(inputs['runtime']),
                      abi=['arm64-v8a', 'x86_64'], alignmentKiB=16, diagnostics=True, phoneExecution=False)
        save(out / 'package-verification.json', result)
        (out / 'SHA256SUMS.txt').write_text(result['apkSha256'] + '  ' + apk.name + '\n', encoding='utf-8')
        print(json.dumps(result), flush=True)
    if args.checks:
        run(['dotnet', 'build', 'rewrite/Ew4.ModChecks/Ew4.ModChecks.csproj', '-c', 'Release',
             '--artifacts-path', qa / 'checks-artifacts', '--nologo', '-v:q'], 'modchecks-build.log')
        run(['node', 'tools/test_diagnostic_request_metrics.cjs'], 'sampling-checks.log')
        rows = {}
        for abi in ('arm64-v8a', 'x86_64'):
            probe = qa / ('probe-' + abi) / 'runtime'
            run(['python', root / 'tools/probe_android_managed.py', apk, '--dotnet', dotnet,
                 '--checks-directory', qa / 'checks-artifacts/bin/Ew4.ModChecks/release', '--output', probe,
                 '--fixture-root', source, '--abi', abi, '--include-entry-assembly'], 'probe-' + abi + '.log', cwd=root)
            check_dir = qa / 'checks-artifacts/bin/Ew4.ModChecks/release'
            run(['dotnet', probe / 'Ew4.ModChecks.dll', source, '--packaged-mod-only', qa / 'current.ew4mod',
                 qa / ('packaged-check-' + abi)], 'packaged-check-' + abi + '.log')
            for dll, marker in [('Ew4.Core.dll', b'AutoBattleTurnsRemaining'), ('Ew4.Persistence.dll', b'Prepared'),
                                ('Ew4.Legacy.dll', b'MakeRoom'), ('Ew4.Android.dll', b'PerformanceSession')]:
                assert marker in (probe / dll).read_bytes(), 'Missing current code: ' + marker.decode()
            rows[abi] = dict(extracted=load(probe.parent / 'extracted-assemblies.json'),
                package=json.loads(next(s for s in reversed((qa / ('probe-' + abi + '.log')).read_text(encoding='utf-8').splitlines()) if s.startswith('{'))),
                bundled=json.loads(next(s for s in reversed((qa / ('packaged-check-' + abi + '.log')).read_text(encoding='utf-8').splitlines()) if s.startswith('{'))))
        save(out / 'runtime-verification.json', dict(errors=0, results=rows, desktopClrOnly=True, phoneExecution=False))
        print(json.dumps(dict(runtimeVerifiedAbis=list(rows), errors=0)), flush=True)
    if args.save_checks:
        rows = {}
        for abi in ('arm64-v8a', 'x86_64'):
            probe = qa / ('probe-' + abi) / 'runtime'
            run(['dotnet', probe / 'Ew4.ModChecks.dll', source, '--save-progress-only',
                 qa / ('save-check-' + abi)], 'save-check-' + abi + '.log')
            rows[abi] = json.loads(next(s for s in reversed((qa / ('save-check-' + abi + '.log')).read_text(encoding='utf-8').splitlines()) if s.startswith('{')))
            assert rows[abi]['errors'] == 0
        save(out / 'save-verification.json', dict(errors=0, results=rows, desktopClrOnly=True))
        print(json.dumps(dict(saveExportImportVerifiedAbis=list(rows), errors=0)), flush=True)
    if args.collect:
        runtime_checks = load(out / 'runtime-verification.json')
        assert not runtime_checks['errors']
        signature = (qa / 'signature.log').read_text(encoding='utf-8')
        assert all(f'Verified using v{s} scheme (APK Signature Scheme v{s}): true' in signature for s in (2, 3))
        assert inputs['runtime'] == {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
        assert all((runtime / p).is_file() and sha(runtime / p) == h for p, h in inputs['files'].items()), 'Live source drift'
        assert sha(Path(inputs['installedMod']) / 'mod.json') == inputs['modKey']
        assert all(sha(Path(inputs['installedMod']) / p) == h for p, h in inputs['modFiles'].items())
        baseline = load(root / 'build/release-0.2.55-20261202/source-inventory.json')
        changes = {p: h for p, h in inputs['files'].items() if baseline.get(p) != h}
        with zipfile.ZipFile(out / 'source-delta.zip', 'w', compression=zipfile.ZIP_DEFLATED) as z:
            for name in sorted(changes):
                z.write(source / name, name)
            for name in ('current_mod_test_apk.py', 'platform_pair.py', 'mod_diagnostic_package.py'):
                z.write(root / 'tools/PerformanceAudit' / name, 'packaging-tools/' + name)
        save(out / 'runtime-inputs.json', inputs['runtime'])
        save(out / 'source-delta.json', dict(baseline='release-0.2.55-20261202', files=changes,
             archiveSha256=sha(out / 'source-delta.zip')))
        accepted = load(root / 'build/r-auto-battle-20261203/source-inputs.json')
        frontend_differences = [p for p, h in inputs['files'].items()
            if p.startswith('rewrite/Ew4.Web/wwwroot/') and p in accepted and h != accepted[p]]
        assert frontend_differences == ['rewrite/Ew4.Web/wwwroot/app.js'], frontend_differences
        save(out / 'ui-inheritance.json', dict(automaticBattleAccepted=True, modernFrontendDifferences=frontend_differences,
             reason='Four diagnostic context scalars only; automatic battle JS/CSS and images match accepted UI',
             newVisualChanges=False))
        shutil.copy2(qa / 'signature.log', out / 'signature.txt')
        shutil.copy2(source / 'rewrite/Ew4.Web/wwwroot/compat/manifest.json', out / 'frontend-compatibility.json')
        sampling = json.loads((qa / 'sampling-checks.log').read_text(encoding='utf-8').splitlines()[-1])
        packaged = load(out / 'package-verification.json')
        checks = packaged['checks'] + sum(v for k, v in sampling.items() if k != 'errors' and isinstance(v, int))
        checks += sum(row['package']['androidPackageChecks'] + row['bundled']['checks'] for row in runtime_checks['results'].values())
        saves = load(out / 'save-verification.json')
        assert saves['errors'] == 0
        checks += sum(row['checks'] for row in saves['results'].values())
        save(out / 'verification.json', dict(status='verified-awaiting-cleanup', errors=0, checks=checks,
             apkSha256=sha(apk), sourceFiles=len(inputs['files']), runtimeInputs=len(inputs['runtime']), runtimeDrift=0,
             changedFromRelease=len(changes), build=load(out / 'build-info.json'),
             automaticBattle=True, saveExport=True, worldSaveVersion=9, nativeSampling=True,
             bothAbiPackageCodeVerified=True, samePackageImportBundledOpening=True,
             phoneExecution=False, uploaded=False, installed=False, sourceArchiveSha256=sha(out / 'source-delta.zip')))
        print(json.dumps(dict(verified=True, checks=checks, changedFromRelease=len(changes), runtimeDrift=0)), flush=True)
    if args.cleanup_plan:
        protected = {str(runtime / p): h for p, h in inputs['files'].items()}
        protected.update({str(Path(inputs['installedMod']) / p): h for p, h in inputs['modFiles'].items()})
        protected[str(Path(inputs['installedMod']) / 'mod.json')] = inputs['modKey']
        for p in out.iterdir():
            if p.is_file() and not p.name.startswith('cleanup'):
                protected[str(p)] = sha(p)
        for name in ('current_mod_test_apk.py', 'platform_pair.py', 'mod_diagnostic_package.py'):
            p = root / 'tools/PerformanceAudit' / name
            protected[str(p)] = sha(p)
        save(out / 'cleanup-plan.json', dict(schema=1, workspace=str(root), receipt=str(out / 'cleanup.json'),
             targets=[dict(path=str(qa), testOnly=True)],
             protectedFiles=[dict(path=p, sha256=h.upper()) for p, h in sorted(protected.items())]))
        print(json.dumps(dict(cleanupTargets=1, protectedFiles=len(protected))), flush=True)


if __name__ == '__main__':
    main()
