"""Freeze current R sources and reuse verified unchanged content for a test APK."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import zipfile

parser = argparse.ArgumentParser(__doc__)
parser.add_argument('root', type=Path)
parser.add_argument('source', type=Path)
parser.add_argument('--revision', type=int, choices=[9], required=True)
args = parser.parse_args()
root, source = args.root.resolve(), args.source.resolve()
out = root/f'build/tyej-perf{args.revision}-20261128'
assert not out.exists(), 'Do not overwrite an existing package job'
qa, frozen = out/'qa', out/'qa/source'
frozen.mkdir(parents=True)
allowed = {'.cs','.csproj','.js','.cjs','.css','.html','.targets','.props','.xml','.png','.txt','.md','.json','.lua'}
for folder in ['rewrite', 'tools/frontend']:
    for p in (source/folder).rglob('*'):
        if not p.is_file() or {'bin','obj','compat','node_modules','reports','data'}.intersection(p.relative_to(source).parts): continue
        if p.suffix not in allowed or p.name == 'build-info.json': continue
        dest = frozen/p.relative_to(source)
        dest.parent.mkdir(parents=True,exist_ok=True)
        shutil.copy2(p,dest)
previous = root/f'build/tyej-perf{args.revision-1}-20261128/欧陆战争4-颓垣饿鸠-性能测试-perf{args.revision-1}.apk'
previous_receipt = json.loads((previous.parent/'package-verification.json').read_text(encoding='utf-8'))
assert hashlib.sha256(previous.read_bytes()).hexdigest() == previous_receipt['apkSha256']
with zipfile.ZipFile(previous) as z:
    for name in z.namelist():
        if name.endswith('/'): continue
        if name.startswith('assets/www/content/'): rel='rewrite/data/client/'+name[19:]
        elif name.startswith('assets/original/'): rel='rewrite/data/original/'+name[16:]
        elif name.startswith('assets/data/'): rel='rewrite/data/legacy/'+name[12:]
        elif name.startswith('assets/rewrite/'): rel='rewrite/data/rewrite/'+name[15:]
        elif name=='assets/runtime-content.json': rel='rewrite/data/runtime-content.json'
        elif name.startswith('assets/www/') and '/compat/' not in name: rel='rewrite/Ew4.Web/wwwroot/'+name[11:]
        else: continue
        p=(frozen/rel).resolve()
        assert p.is_relative_to(frozen.resolve())
        if rel.startswith('rewrite/data/') or not p.exists():
            p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(z.read(name))
    (qa/'performance-test.json').write_bytes(z.read('assets/performance-test.json'))
mod=root/'颓垣饿鸠/dist/0.1.42/颓垣饿鸠-民国Mod-0.1.42.ew4mod'
with zipfile.ZipFile(mod) as z:
    for name in z.namelist():
        if name.endswith('/'): continue
        p=(qa/'packaged-mod'/name).resolve();assert p.is_relative_to(qa.resolve())
        p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(z.read(name))
for name in ['probe_android_managed.py','decode_android_assemblies.ps1','test_diagnostic_request_metrics.cjs','test_navigation_performance.cjs','verify_performance_rendering.cjs']:
    p=source/'tools'/name
    if not p.exists(): p=root/'tools'/name
    dest=frozen/'tools'/name;dest.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,dest)
files={p.relative_to(frozen).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in frozen.rglob('*')
       if p.is_file() and not {'data','compat'}.intersection(p.relative_to(frozen).parts) and p.name!='build-info.json'}
shutil.copytree(root/'tools/frontend/node_modules',frozen/'tools/frontend/node_modules')
inputs=dict(sourceRoot=str(source),files=files,version=f'0.2.50-perf.{args.revision}',versionCode=53+args.revision,
            modSha256=hashlib.sha256(mod.read_bytes()).hexdigest(),packagedMod=json.loads((qa/'performance-test.json').read_bytes()),
            previousApkSha256=previous_receipt['apkSha256'])
(out/'source-inputs.json').write_text(json.dumps(inputs,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(json.dumps(dict(frozenFiles=len(files),version=inputs['version'],versionCode=inputs['versionCode'])))
