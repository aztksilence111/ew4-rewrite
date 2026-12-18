"""Verify the perf.8 APK against its frozen build and unchanged perf.7 content."""
import hashlib
import json
from pathlib import Path
import struct
import xml.etree.ElementTree as ET
import zipfile
import argparse

parser = argparse.ArgumentParser(__doc__)
parser.add_argument('root', type=Path)
parser.add_argument('--revision', type=int, choices=[8, 9], default=8)
args = parser.parse_args()
root = args.root.resolve()
revision = args.revision
version = f'0.2.50-perf.{revision}'
version_code = 53 + revision
out = root / f'build/tyej-perf{revision}-20261128'
qa = out / 'qa'
source = qa / 'source'
apk = out / f'欧陆战争4-颓垣饿鸠-性能测试-perf{revision}.apk'
old = root / f'build/tyej-perf{revision-1}-20261128/欧陆战争4-颓垣饿鸠-性能测试-perf{revision-1}.apk'
mod = root / '颓垣饿鸠/dist/0.1.42/颓垣饿鸠-民国Mod-0.1.42.ew4mod'
checks = 0


def check(condition, label):
    global checks
    assert condition, label
    checks += 1


def sha(data):
    return hashlib.sha256(data).hexdigest()


def elf_payload(data):
    h = struct.unpack_from('<16sHHIQQQIHHHHHH', data)
    sections = [struct.unpack_from('<IIQQQQIIQQ', data, h[6] + i*h[11]) for i in range(h[12])]
    strings = sections[h[13]]
    names = data[strings[4]:strings[4]+strings[5]]
    section, = [s for s in sections if names[s[0]:].split(b'\0', 1)[0] == b'payload']
    return data[section[4]:section[4]+section[5]]


with zipfile.ZipFile(apk) as z, zipfile.ZipFile(old) as previous, zipfile.ZipFile(mod) as original:
    check(z.testzip() is None, 'APK CRC')
    manifest = json.loads(original.read('mod.json'))
    check(z.read('assets/performance-mod/mod.json') == original.read('mod.json'), 'Same Mod identity')
    check(z.read('assets/performance-test.json') == previous.read('assets/performance-test.json'), 'Same installed Mod descriptor')
    for name, digest in manifest['files'].items():
        data = z.read('assets/performance-mod/' + name)
        check(data == original.read(name) and sha(data) == digest, name)
    commanders = json.loads(z.read('assets/performance-mod/legacy/commanders.json'))['commanders']
    xml = ET.fromstring(z.read('assets/performance-mod/original/def_commander.xml'))
    xml_rows = {str(c.attrib['id']): c.attrib for c in xml}
    rows = commanders.values() if isinstance(commanders, dict) else commanders
    json_rows = {row['id']: row for row in rows}
    rows = json_rows.values()
    for row in rows:
        row_id = str(row['legacy_id'])
        check(int(row['drawlots']) == int(xml_rows[row_id]['drawlots']), 'XML/JSON drawlots ' + row_id)
    identities = json.loads((root/'颓垣饿鸠/source/commander-ownership.json').read_text(encoding='utf-8-sig'))
    for copy_id in identities:
        check(int(json_rows[copy_id]['drawlots']) == 0 and int(xml_rows[copy_id.rsplit('.', 1)[1]]['drawlots']) == 0,
              'Scenario copy excluded '+copy_id)
    base = json.loads(z.read('assets/runtime-content.json'))
    check(z.read('assets/runtime-content.json') == previous.read('assets/runtime-content.json'), 'Same base descriptor')
    for entry in base['files']:
        p = entry['path']
        name = 'assets/' + ('www/content/'+p[7:] if p.startswith('client/') else 'data/'+p[7:] if p.startswith('legacy/') else p)
        check(z.read(name) == previous.read(name) and sha(z.read(name)) == entry['sha256'], name)
    frontend_count = 0
    for name in z.namelist():
        if not name.startswith('assets/www/') or name.endswith('/'): continue
        p = source / 'rewrite/Ew4.Web/wwwroot' / name[len('assets/www/'):]
        if p.is_file():
            check(z.read(name) == p.read_bytes(), name)
            frontend_count += 1
    compatibility = json.loads(z.read('assets/www/compat/manifest.json'))
    for name, entry in compatibility['files'].items():
        check(sha(z.read('assets/www/'+name)) == entry['sourceSha256'], name+' source')
        check(sha(z.read('assets/www/compat/'+name)) == entry['sha256'], name+' compat')
    for name, symbols in {'app.js': ['navigationInputUntil'], 'pixi-battle.js': ['textureUploadCalls', 'sourceAllocationRgbaBytes'],
                          'movement-diagnostics.js': ['resourceFrames', 'sourceAllocationRgbaBytes']}.items():
        for symbol in symbols: check(symbol.encode() in z.read('assets/www/'+name), symbol)
    libs = [n for n in z.namelist() if n.startswith('lib/') and n.endswith('.so')]
    check({n.split('/')[1] for n in libs} == {'arm64-v8a', 'x86_64'}, 'Both ABIs')
    for name in libs:
        data = z.read(name)
        h = struct.unpack_from('<16sHHIQQQIHHHHHH', data)
        check(h[2] == (183 if '/arm64-v8a/' in name else 62), name+' ELF')
        for i in range(h[10]):
            s = struct.unpack_from('<IIQQQQQQ', data, h[5]+i*h[9])
            if s[0] == 1: check(s[7] >= 16384 and s[2] % 16384 == s[3] % 16384, name+' alignment')
    for abi in ['arm64-v8a', 'x86_64']:
        raw = qa / f'android-artifacts/obj/Ew4.Android/release/app_shared_libraries/{abi}/{abi}/assemblies.{abi}.blob.so'
        check(elf_payload(z.read(f'lib/{abi}/libassemblies.{abi}.blob.so')) == raw.read_bytes(), abi+' actual store matches build')
        probe = qa/('probe-arm64' if abi == 'arm64-v8a' else 'probe-x64')/'runtime'
        for dll, symbols in {'Core': ['NavigationMovementContexts', 'MeasureAttributed', 'navigation.baseMaps'],
                             'Legacy': ['lua.newScript', 'lua.initialize', 'lua.run']}.items():
            data = (probe/f'Ew4.{dll}.dll').read_bytes()
            for symbol in symbols: check(symbol.encode() in data or symbol.encode('utf-16le') in data, abi+' '+symbol)
        if revision >= 9:
            for dll, symbols in {'Core': ['OverrideCache', 'scenario.frozenDefinitionHits'], 'Legacy': ['ConditionUnit', 'UnitConditionValue']}.items():
                data = (probe/f'Ew4.{dll}.dll').read_bytes()
                for symbol in symbols: check(symbol.encode() in data or symbol.encode('utf-16le') in data, abi+' '+symbol)

badging = (qa/'badging.txt').read_text(encoding='utf-8-sig')
check("name='org.ew4.reconstruction.diagnostics'" in badging and f"versionCode='{version_code}'" in badging and f"versionName='{version}'" in badging, 'Application identity/version')
signature = (qa/'signature.txt').read_text(encoding='utf-8-sig')
check('82e8ba69b415d50193f7a6c2fd95d9d67f39d396bc321c1f0b03cf4bfb7c9df1' in signature, 'Original signing certificate')
inputs = json.loads((out/'source-inputs.json').read_text(encoding='utf-8'))
for name, digest in inputs['files'].items(): check(sha((source/name).read_bytes()) == digest, 'Frozen input unchanged '+name)
result = dict(errors=0, checks=checks, version=version, versionCode=version_code, applicationId='org.ew4.reconstruction.diagnostics',
              apk=apk.name, apkBytes=apk.stat().st_size, apkSha256=sha(apk.read_bytes()), modSha256=sha(mod.read_bytes()),
              modKey=inputs['packagedMod']['key'], modResources=len(manifest['files']), baseResources=len(base['files']),
              frontendMatchedFiles=frontend_count, compatibilityFiles=len(compatibility['files']), nativeLibraries=len(libs),
              assemblyStoresMatchBuild=True, sameModAndSaveNamespaceAsPrevious=True, physicalPhoneTest=False,
              signature='82e8ba69b415d50193f7a6c2fd95d9d67f39d396bc321c1f0b03cf4bfb7c9df1')
(out/'package-verification.json').write_text(json.dumps(result, ensure_ascii=False, indent=2)+'\n', encoding='utf-8')
print(json.dumps({k:result[k] for k in ['errors','checks','apkBytes','apkSha256','modResources']}, ensure_ascii=False))
