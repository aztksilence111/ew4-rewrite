"""Build an isolated MT-signed Mod diagnostic APK and verify its actual contents."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import struct
import subprocess
import xml.etree.ElementTree as ET
import zipfile


def sha(data):
    return hashlib.sha256(data).hexdigest()


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def save(path, value):
    path.write_text(json.dumps(value, ensure_ascii=True, indent=2) + '\n', encoding='utf-8')


def payload(data):
    h = struct.unpack_from('<16sHHIQQQIHHHHHH', data)
    sections = [struct.unpack_from('<IIQQQQIIQQ', data, h[6] + i*h[11]) for i in range(h[12])]
    names = data[sections[h[13]][4]:sections[h[13]][4] + sections[h[13]][5]]
    section, = [s for s in sections if names[s[0]:].split(b'\0', 1)[0] == b'payload']
    return data[section[4]:section[4] + section[5]]


def main():
    p = argparse.ArgumentParser(__doc__)
    for name in ('root', 'build', 'previous', 'mod', 'sdk', 'java', 'dotnet'):
        p.add_argument('--' + name, required=True, type=Path)
    p.add_argument('--version', required=True)
    p.add_argument('--code', required=True, type=int)
    p.add_argument('--application-id', required=True)
    p.add_argument('--name', required=True)
    p.add_argument('--runtime-inputs', type=Path, help='Authenticated complete runtime manifest for this performance stage')
    p.add_argument('--prepare', action='store_true')
    p.add_argument('--build-apk', action='store_true')
    p.add_argument('--verify', action='store_true')
    a = p.parse_args()
    root, out, previous, mod, sdk, java, dotnet = (getattr(a, n).resolve() for n in
        ('root', 'build', 'previous', 'mod', 'sdk', 'java', 'dotnet'))
    assert root / 'build' in out.parents and out / 'qa/source' != root
    qa, source = out / 'qa', out / 'qa/source'
    apk = out / a.name
    assert Path(a.name).name == a.name and a.name.endswith('.apk')
    tools = sorted((sdk / 'build-tools').iterdir())[-1]

    def run(args, name, cwd=source):
        with (qa / name).open('w', encoding='utf-8') as log:
            subprocess.run([str(v) for v in args], cwd=cwd, stdout=log, stderr=subprocess.STDOUT,
                check=True, timeout=21600)

    if a.prepare:
        assert not (qa / 'packaged-mod').exists()
        prior = read(previous.parent / 'package-verification.json')
        assert sha(previous.read_bytes()) == prior['apkSha256']
        assert sha(mod.read_bytes()) == prior['modSha256']
        with zipfile.ZipFile(previous) as old, zipfile.ZipFile(mod) as sealed:
            descriptor = old.read('assets/performance-test.json')
            (qa / 'performance-test.json').write_bytes(descriptor)
            for name in sealed.namelist():
                if name.endswith('/'):
                    continue
                dest = (qa / 'packaged-mod' / name).resolve()
                assert (qa / 'packaged-mod').resolve() in dest.parents
                data = sealed.read(name)
                assert data == old.read('assets/performance-mod/' + name), name
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_bytes(data)
        # Keep the full frozen runtime surface, not only changed files.
        inputs = {q.relative_to(source).as_posix(): sha(q.read_bytes()) for q in source.rglob('*')
            if q.is_file() and not {'node_modules', 'bin', 'obj', 'compat'}.intersection(q.relative_to(source).parts)
            and q.name != 'build-info.json'}
        runtime = read(a.runtime_inputs or root / 'build/r-turn-continuation-20261202/runtime-inputs.json')
        assert all(inputs.get(n) == h for n, h in runtime.items()), 'Performance-certified runtime drift'
        save(out / 'source-inputs.json', dict(files=inputs, previousApkSha256=prior['apkSha256'],
            modSha256=prior['modSha256'], packagedMod=json.loads(descriptor),
            version=a.version, code=a.code, applicationId=a.application_id, signing='mt-default',
            sameModResources=True, independentInstall=True, certifiedRuntimeFiles=len(runtime)))
        print(json.dumps(dict(prepared=len(inputs), certifiedRuntimeFiles=len(runtime)), ensure_ascii=True), flush=True)
    inputs = read(out / 'source-inputs.json')
    assert all(sha((source/n).read_bytes()) == h for n,h in inputs['files'].items()), 'Frozen input changed'
    if a.build_apk:
        assert not apk.exists(), 'Do not overwrite delivered APKs'
        run([dotnet, 'build', source / 'rewrite/Ew4.Android/Ew4.Android.csproj', '-c', 'Release',
            '-t:SignAndroidPackage', '--artifacts-path', qa / 'android-artifacts',
            '-p:AndroidSdkDirectory=' + str(sdk), '-p:JavaSdkDirectory=' + str(java),
            '-p:Ew4PerformanceDiagnostics=true', '-p:Ew4PackagedModRoot=' + str(qa / 'packaged-mod'),
            '-p:Ew4PackagedModDescriptor=' + str(qa / 'performance-test.json'),
            '-p:ApplicationId=' + a.application_id, '-p:ApplicationDisplayVersion=' + a.version,
            '-p:ApplicationVersion=' + str(a.code), '--nologo', '-v', 'minimal'], 'android-build.log')
        packages = list((qa / 'android-artifacts').rglob('*-Signed.apk'))
        assert len(packages) == 1, [str(v) for v in packages]
        shutil.copy2(packages[0], apk)
        sidecar = packages[0].with_suffix('.apk.idsig')
        if sidecar.exists():
            shutil.copy2(sidecar, apk.with_suffix('.apk.idsig'))
        print(json.dumps(dict(built=True, bytes=apk.stat().st_size, sha256=sha(apk.read_bytes()))), flush=True)
    if not a.verify:
        return
    run([tools / 'apksigner.bat', 'verify', '--verbose', '--print-certs', apk], 'signature.txt')
    run([tools / 'aapt2.exe', 'dump', 'badging', apk], 'badging.txt')
    run([tools / 'zipalign.exe', '-c', '-P', '16', '4', apk], 'zipalign.txt')
    signature = (qa / 'signature.txt').read_text(encoding='utf-8')
    assert 'a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc' in signature
    assert all(f'Verified using v{s} scheme' in signature for s in (2,3))
    assert all('true' in line for line in signature.splitlines() if 'Verified using v2 scheme' in line or 'Verified using v3 scheme' in line)
    badging = (qa / 'badging.txt').read_text(encoding='utf-8')
    assert f"name='{a.application_id}'" in badging and f"versionCode='{a.code}'" in badging and f"versionName='{a.version}'" in badging
    assert '欧陆战争4：颓垣饿鸠 性能测试' in badging
    checks = 0
    def check(ok, label):
        nonlocal checks
        assert ok, label
        checks += 1
    with zipfile.ZipFile(apk) as z, zipfile.ZipFile(previous) as old, zipfile.ZipFile(mod) as sealed:
        check(z.testzip() is None, 'APK CRC')
        check(z.read('assets/performance-test.json') == old.read('assets/performance-test.json'), 'Original Mod descriptor')
        check(z.read('assets/performance-mod/mod.json') == sealed.read('mod.json'), 'Original Mod identity')
        manifest = json.loads(sealed.read('mod.json'))
        for name, digest in manifest['files'].items():
            data = z.read('assets/performance-mod/' + name)
            check(data == sealed.read(name) and sha(data) == digest, name)
        rows = json.loads(z.read('assets/performance-mod/legacy/commanders.json'))['commanders']
        rows = rows.values() if isinstance(rows, dict) else rows
        json_rows = {r['id']: r for r in rows}
        xml_rows = {e.attrib['id']: e.attrib for e in ET.fromstring(z.read('assets/performance-mod/original/def_commander.xml'))}
        for row in json_rows.values():
            check(int(row['drawlots']) == int(xml_rows[str(row['legacy_id'])]['drawlots']), row['id'])
        for name in read(root / '颓垣饿鸠/source/commander-ownership.json'):
            check(int(json_rows[name]['drawlots']) == int(xml_rows[name.rsplit('.',1)[1]]['drawlots']) == 0, name)
        base = json.loads(z.read('assets/runtime-content.json'))
        for item in base['files']:
            n = item['path']
            asset = 'assets/' + ('www/content/'+n[7:] if n.startswith('client/') else 'data/'+n[7:] if n.startswith('legacy/') else n)
            data = z.read(asset)
            check(len(data) == item['bytes'] and sha(data) == item['sha256'], asset)
        web = source / 'rewrite/Ew4.Web/wwwroot'
        for q in web.rglob('*'):
            if q.is_file():
                check(z.read('assets/www/' + q.relative_to(web).as_posix()) == q.read_bytes(), str(q))
        compat = json.loads(z.read('assets/www/compat/manifest.json'))
        for name, hashes in compat['files'].items():
            check(sha(z.read('assets/www/'+name)) == hashes['sourceSha256']
                and sha(z.read('assets/www/compat/'+name)) == hashes['sha256'], name)
        check('正在读取操作'.encode() not in z.read('assets/www/app.js'), 'Silent in-game selection')
        native = [n for n in z.namelist() if n.startswith('lib/') and n.endswith('.so')]
        check({n.split('/')[1] for n in native} == {'arm64-v8a','x86_64'}, 'Both ABIs')
        for name in native:
            data = z.read(name)
            h = struct.unpack_from('<16sHHIQQQIHHHHHH', data)
            check(h[2] == (183 if '/arm64-v8a/' in name else 62), name)
            for i in range(h[10]):
                s = struct.unpack_from('<IIQQQQQQ', data, h[5]+i*h[9])
                if s[0] == 1:
                    check(s[7] >= 16384 and s[2] % 16384 == s[3] % 16384, name)
        for abi in ('arm64-v8a','x86_64'):
            blobs = list((qa/'android-artifacts/obj/Ew4.Android').rglob(f'assemblies.{abi}.blob.so'))
            raw, = [q for q in blobs if q.parent.name == abi and q.parent.parent.name == abi]
            check(payload(z.read(f'lib/{abi}/libassemblies.{abi}.blob.so')) == raw.read_bytes(), abi+' store')
    check(all(sha((source/n).read_bytes()) == h for n,h in inputs['files'].items()), 'Frozen source drift')
    result = dict(errors=0, checks=checks, applicationId=a.application_id, version=a.version, versionCode=a.code,
        apk=apk.name, apkBytes=apk.stat().st_size, apkSha256=sha(apk.read_bytes()),
        signature='a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc',
        modKey=inputs['packagedMod']['key'], modSha256=inputs['modSha256'], modResources=len(manifest['files']),
        baseResources=len(base['files']), compatibilityFiles=len(compat['files']), nativeLibraries=len(native),
        sameModAsPrevious=True,
        sameModAsPerf9=inputs['modSha256']=='45d08ae4238302a7fd9929175a918e943e1031b77cc27bfc104f3133c149e7b5',
        independentInstall=a.application_id != 'org.ew4.reconstruction.diagnostics', phoneExecution=False)
    save(out/'package-verification.json', result)
    print(json.dumps(result, ensure_ascii=True), flush=True)


if __name__ == '__main__':
    main()
