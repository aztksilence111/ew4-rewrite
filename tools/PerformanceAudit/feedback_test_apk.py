"""Package accepted sources and current Mod; do not rerun gameplay regressions."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import xml.etree.ElementTree as ET
import zipfile
import zlib


ROOT = Path('E:/Workplace/game/o4mod')
RUNTIME = Path('C:/Users/WIN11/.codex/worktrees/r-performance-20261126/o4mod')
OUT = ROOT / 'build/tyej-perf15-20261203'
QA = RUNTIME / 'build/tyej-perf15-20261203/qa'
SOURCE = QA / 'source'
APK = OUT / '欧陆战争4-颓垣饿鸠-性能测试-perf15.apk'
VERSION, CODE, APP_ID = '0.2.55-perf.15', 69, 'org.ew4.reconstruction.diagnostics.mt'
CERT = 'a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc'
TOOLS = Path.home() / '.codex/tools'
SDK, JAVA = TOOLS / 'android-sdk', TOOLS / 'android-jdk'
ENV = dict(os.environ, JAVA_HOME=str(JAVA), PYTHONUTF8='1')


def load(p):
    return json.loads(p.read_text(encoding='utf-8-sig'))


def save(p, value):
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(json.dumps(value, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')


def sha(p):
    with p.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest() if hasattr(hashlib, 'file_digest') else hashlib.sha256(stream.read()).hexdigest()


def run(command, name):
    with (QA / name).open('w', encoding='utf-8') as stream:
        result = subprocess.run([str(x) for x in command], cwd=SOURCE, env=ENV, stdout=stream, stderr=subprocess.STDOUT, timeout=21600)
    if result.returncode:
        raise RuntimeError(name + '\n' + '\n'.join((QA / name).read_text(encoding='utf-8', errors='replace').splitlines()[-10:]))


def package():
    if OUT.exists() or QA.exists():
        raise ValueError('Refusing to replace an existing package job')
    OUT.mkdir(parents=True)
    SOURCE.mkdir(parents=True)
    accepted = load(ROOT / 'build/r-phone-feedback-20261203/final-runtime-inputs.json')
    assert all(sha(RUNTIME / name) == digest for name, digest in accepted.items()), 'Accepted runtime drift'
    excluded = shutil.ignore_patterns('bin', 'obj', 'compat', 'reports', 'build-info.json')
    for name in ('Ew4.Core', 'Ew4.Persistence', 'Ew4.Legacy', 'Ew4.Client', 'Ew4.Mods', 'Ew4.Android', 'Ew4.Web'):
        shutil.copytree(RUNTIME / 'rewrite' / name, SOURCE / 'rewrite' / name, ignore=excluded)
    shutil.copy2(RUNTIME / 'rewrite/Frontend.Build.targets', SOURCE / 'rewrite/Frontend.Build.targets')
    shutil.copytree(RUNTIME / 'tools/frontend', SOURCE / 'tools/frontend')
    shutil.copytree(RUNTIME / 'rewrite/data', SOURCE / 'rewrite/data')
    shutil.copytree(RUNTIME / 'rewrite/mod-kit', SOURCE / 'rewrite/mod-kit', ignore=shutil.ignore_patterns('bin', 'obj'))
    mods = ROOT / '颓垣饿鸠/build/story-c15-native-preview/profile/mods'
    key = load(mods / 'active.json')
    installed = mods / key
    manifest = load(installed / 'mod.json')
    previous = load(ROOT / 'build/c15-feedback-20261203/completion.json')
    assert key == previous['key'] == sha(installed / 'mod.json') and manifest['version'] == previous['version']
    packaged = QA / 'packaged-mod'
    inventory = {}
    for name, digest in manifest['files'].items():
        data = (installed / name).read_bytes()
        assert hashlib.sha256(data).hexdigest() == digest, name
        target = (packaged / name).resolve()
        assert packaged.resolve() in target.parents
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        inventory[name] = dict(bytes=len(data), crc=zlib.crc32(data))
    shutil.copy2(installed / 'mod.json', packaged / 'mod.json')
    # Mandatory pre-package identity/pool guard, not a gameplay regression run.
    rows = load(packaged / 'legacy/commanders.json')['commanders']
    commanders = {row['id']: row for row in (rows.values() if isinstance(rows, dict) else rows)}
    xml = {row.attrib['id']: row.attrib for row in ET.parse(packaged / 'original/def_commander.xml').getroot()}
    assert all(int(row['drawlots']) == int(xml[str(row['legacy_id'])]['drawlots']) for row in commanders.values())
    for name in load(ROOT / '颓垣饿鸠/source/commander-ownership.json'):
        assert int(commanders[name]['drawlots']) == int(xml[name.rsplit('.', 1)[1]]['drawlots']) == 0
    save(QA / 'performance-test.json', dict(key=key, bytes=sum(x['bytes'] for x in inventory.values())))
    inputs = {p.relative_to(SOURCE).as_posix(): sha(p) for p in SOURCE.rglob('*')
              if p.is_file() and 'node_modules' not in p.relative_to(SOURCE).parts and 'data' not in p.relative_to(SOURCE).parts}
    save(OUT / 'source-inputs.json', dict(runtime=accepted, files=inputs, runtimeRoot=str(RUNTIME), installedMod=str(installed),
         modKey=key, modVersion=manifest['version'], modFiles=manifest['files'], version=VERSION, versionCode=CODE,
         applicationId=APP_ID, baseResources=len(load(SOURCE / 'rewrite/data/runtime-content.json')['files'])))
    print(json.dumps(dict(stage='building', runtimeInputs=len(accepted), modVersion=manifest['version'], modFiles=len(inventory))), flush=True)
    # MSBuild generates the compatible frontend once as part of packaging.
    run([TOOLS / 'dotnet-android/dotnet.exe', 'build', 'rewrite/Ew4.Android/Ew4.Android.csproj', '-c', 'Release',
         '-t:SignAndroidPackage', '--artifacts-path', QA / 'android-artifacts', '-p:AndroidSdkDirectory=' + str(SDK),
         '-p:JavaSdkDirectory=' + str(JAVA), '-p:Ew4PerformanceDiagnostics=true', '-p:Ew4PackagedModRoot=' + str(packaged),
         '-p:Ew4PackagedModDescriptor=' + str(QA / 'performance-test.json'), '-p:ApplicationId=' + APP_ID,
         '-p:ApplicationDisplayVersion=' + VERSION, '-p:ApplicationVersion=' + str(CODE), '--nologo', '-v:minimal'], 'android-build.log')
    packages = list((QA / 'android-artifacts').rglob('*-Signed.apk'))
    assert len(packages) == 1
    shutil.copy2(packages[0], APK)
    sidecar = packages[0].with_suffix('.apk.idsig')
    if sidecar.exists():
        shutil.copy2(sidecar, APK.with_suffix('.apk.idsig'))
    print(json.dumps(dict(stage='package-identity', bytes=APK.stat().st_size)), flush=True)
    build_tools = sorted((SDK / 'build-tools').iterdir())[-1]
    run([build_tools / 'apksigner.bat', 'verify', '--verbose', '--print-certs', APK], 'signature.log')
    run([build_tools / 'aapt2.exe', 'dump', 'badging', APK], 'badging.log')
    run([build_tools / 'zipalign.exe', '-c', '-P', '16', '4', APK], 'alignment.log')
    signature = (QA / 'signature.log').read_text(encoding='utf-8')
    assert CERT in signature
    assert all(f'Verified using v{n} scheme' in signature and any(f'Verified using v{n} scheme' in line and 'true' in line for line in signature.splitlines()) for n in (2, 3))
    badging = (QA / 'badging.log').read_text(encoding='utf-8')
    assert all(x in badging for x in (f"name='{APP_ID}'", f"versionCode='{CODE}'", f"versionName='{VERSION}'", '欧陆战争4：颓垣饿鸠 性能测试'))
    with zipfile.ZipFile(APK) as z:
        assert json.loads(z.read('assets/performance-test.json')) == load(QA / 'performance-test.json')
        assert hashlib.sha256(z.read('assets/performance-mod/mod.json')).hexdigest() == key
        for name, row in inventory.items():
            entry = z.getinfo('assets/performance-mod/' + name)
            assert entry.file_size == row['bytes'] and entry.CRC == row['crc'], name
        frontend = load(ROOT / 'build/r-phone-feedback-20261203/frontend-inputs.json')
        for name, digest in frontend.items():
            assert hashlib.sha256(z.read('assets/www/' + Path(name).name)).hexdigest() == digest
        assert 'metricsVersion:3' in z.read('assets/www/movement-diagnostics.js').decode('utf-8')
        assert all(any(n.startswith('lib/' + abi + '/') for n in z.namelist()) for abi in ('arm64-v8a', 'x86_64'))
        save(OUT / 'build-info.json', json.loads(z.read('assets/www/build-info.json')))
    assert all(sha(RUNTIME / name) == digest for name, digest in accepted.items()), 'Runtime changed during build'
    apk_hash = sha(APK)
    (OUT / 'SHA256SUMS.txt').write_text(apk_hash + '  ' + APK.name + '\n', encoding='utf-8')
    shutil.copy2(QA / 'signature.log', OUT / 'signature.txt')
    save(OUT / 'verification.json', dict(errors=0, version=VERSION, versionCode=CODE, applicationId=APP_ID,
         apkSha256=apk_hash, apkBytes=APK.stat().st_size, certificateSha256=CERT, modVersion=manifest['version'], modKey=key,
         modFiles=len(inventory), runtimeInputs=len(accepted), runtimeDrift=0, frontendFixFiles=4, nativeSampling=True,
         signatureV2V3=True, zip16KiBAligned=True, abi=['arm64-v8a', 'x86_64'], commanderPoolGuard=True,
         gameplayRegressionsRepeated=False, performanceBenchmarksRepeated=False, saveRegressionsRepeated=False,
         phoneExecution=False, priorAcceptance=['r-phone-feedback-20261203', 'c15-feedback-20261203'],
         buildTail=(QA / 'android-build.log').read_text(encoding='utf-8', errors='replace').splitlines()[-8:]))
    protected = [dict(path=str(RUNTIME / n), sha256=h.upper()) for n, h in inputs.items()]
    protected += [dict(path=str(installed / n), sha256=h.upper()) for n, h in manifest['files'].items()]
    protected += [dict(path=str(installed / 'mod.json'), sha256=key.upper())]
    protected += [dict(path=str(p), sha256=sha(p).upper()) for p in OUT.iterdir() if p.is_file()]
    save(OUT / 'cleanup-plan.json', dict(schema=1, workspace=str(RUNTIME), receipt=str(OUT / 'cleanup.json'),
         targets=[dict(path=str(RUNTIME / 'build/tyej-perf15-20261203'), testOnly=True)], protectedFiles=protected))
    print(json.dumps(dict(stage='ready', apk=str(APK), sha256=apk_hash, regressionsRepeated=False)), flush=True)


if __name__ == '__main__':
    package()
