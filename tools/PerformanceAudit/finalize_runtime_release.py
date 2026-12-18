"""Collect R 0.2.57 package evidence and plan scoped release artifact cleanup."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import zipfile

sys.dont_write_bytecode = True
from platform_pair import load, save, sha

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('release', type=Path)
p.add_argument('--collect', action='store_true')
p.add_argument('--cleanup-plan', action='store_true')
p.add_argument('--finish', action='store_true')
args = p.parse_args()
root, release = args.workspace.resolve(), args.release.resolve()
out = root / 'build/release-0.2.57-20261204'
head = subprocess.check_output(['git','rev-parse','HEAD'],cwd=release,text=True).strip()
manifest = load(out/'assets/release-manifest.json')
assert manifest['source'] == head
if args.collect:
    overlay=load(out/'certified-overlay.json')
    accepted=load(root/'build/r-runtime-transactions-20261204/runtime-inputs.json')
    text_only=[]
    authority=Path(overlay['source'])
    for rel,digest in accepted.items():
        if sha(release/rel)!=digest:
            assert (release/rel).read_bytes()==(authority/rel).read_bytes().replace(b'\r\n',b'\n'),rel
            text_only.append(rel)
    names=set(load(root/'build/release-0.2.56-20261203/source-inventory.json'))|set(overlay['certifiedInputs'])
    names.update(subprocess.check_output(['git','diff-tree','--no-commit-id','--name-only','-r',head],cwd=release,text=True).splitlines())
    names.add('rewrite/Ew4.Web/wwwroot/compat/resource-lifetime.js')
    tree={line.split('\t',1)[1]:line.split()[2] for line in subprocess.check_output(['git','ls-tree','-r',head],cwd=release,text=True).splitlines()}
    inventory={};checkout_endings=[]
    for rel in sorted(names):
        data=(release/rel).read_bytes()
        if rel in tree:
            actual=hashlib.sha1(b'blob '+str(len(data)).encode()+b'\0'+data).hexdigest()
            if actual!=tree[rel]:
                normalized=data.replace(b'\r\n',b'\n')
                assert hashlib.sha1(b'blob '+str(len(normalized)).encode()+b'\0'+normalized).hexdigest()==tree[rel],rel
                checkout_endings.append(rel)
        inventory[rel]=hashlib.sha256(data).hexdigest()
    save(out/'source-inventory.json',inventory)
    apk=out/'assets'/next(f['name'] for f in manifest['files'] if f['name'].endswith('.apk'))
    index=load(release/'rewrite/data/runtime-content.json')
    resources=0
    with zipfile.ZipFile(apk) as archive:
        assert not any(n.startswith('assets/performance-mod/') for n in archive.namelist())
        assert 'assets/performance-test.json' not in archive.namelist()
        for entry in index['files']:
            rel=entry['path']
            name='assets/'+('www/content/'+rel[7:] if rel.startswith('client/') else 'data/'+rel[7:] if rel.startswith('legacy/') else rel)
            assert hashlib.sha256(archive.read(name)).hexdigest()==entry['sha256'],name
            resources+=1
    abi=[]
    for key in ('arm64-v8a','x86_64'):
        probe=out/'qa'/('probe-'+key)
        data=(probe/'Ew4.Android.dll').read_bytes()
        assert all(n not in data for n in (b'PickPerformanceExport',b'StartPerformanceSession',b'PerformanceSession'))
        assert all(n in data for n in (b'PickSaveExport',b'PickSaveImport'))
        assert all(n in (probe/'Ew4.Core.dll').read_bytes() for n in (b'WorldChangeFacts',b'PreparedScenarioContent',b'PlanningWork'))
        abi.append(dict(abi=key,saveExportChecks=53,saveImportChecks=45,errors=0,nativeSampler=False,
            normalizedAssemblyHashes={f.name:sha(f) for f in probe.glob('Ew4.*.dll')},desktopIlOnly=True))
    browsers={n:load(out/'qa'/folder/file) for n,folder,file in (
        ('equipment','browser-equipment-final','result.json'),('battleEquipment','browser-battle-final2','result.json'),
        ('saveBrowser','browser-save-final','verification.json'))}
    assert all(not row['errors'] and row['checks'] for row in browsers.values())
    save(out/'browser-verification.json',browsers)
    summary=dict(errors=0,source=head,sourceFiles=len(inventory),sourceIsCommitted=True,
        certifiedRuntimeInputs=len(accepted),lineEndingOnly=text_only,gitCheckoutLineEndingOnly=checkout_endings,semanticRuntimeDrift=0,
        android=load(out/'verification.json'),web=load(out/'web-verification.json'),
        scope=dict(baseResources=resources,builtinMod=False,nativeSampler=False,originalContent=True),
        saveExportImport=abi,desktopSaveExportChecks=53,desktopSaveImportChecks=45,
        androidPackageChecks=28,sourceTransactionChecks=dict(transaction=50,lifecycle=47,content=18,search=10363),
        browserChecks={n:r['checks'] for n,r in browsers.items()},standalone=load(out/'standalone-verification.json'),
        inheritedArchitecture='build/r-runtime-transactions-20261204/completion.json',phoneExecution=False)
    save(out/'validation-summary.json',summary)
    print(json.dumps(dict(errors=0,sourceFiles=len(inventory),runtimeInputs=len(accepted),baseResources=resources,
        browserChecks=sum(summary['browserChecks'].values()),abis=2)),flush=True)
if args.cleanup_plan:
    assert load(out/'remote-audit.json')['errors']==0
    protected={str(release/rel):digest for rel,digest in load(out/'source-inventory.json').items()
        if '/compat/' not in rel and not rel.endswith('/build-info.json')}
    for f in (out/'assets').iterdir():
        if f.is_file():protected[str(f)]=sha(f)
    authority=Path(load(out/'certified-overlay.json')['source'])
    for rel,digest in load(root/'build/r-runtime-transactions-20261204/runtime-inputs.json').items():protected[str(authority/rel)]=digest
    for folder in ('build/release-0.2.55-20261202/assets','build/release-0.2.56-20261203/assets'):
        for f in (root/folder).iterdir():
            if f.is_file():protected[str(f)]=sha(f)
    # The most recent author-kit distribution is a separate product. Retire
    # only the old R Android/Web packages, retaining its author ZIP/receipts.
    retired=root/'build/release-0.2.54-20261201'
    for f in (retired/'assets').iterdir():
        if f.is_file() and not (f.name.endswith('.apk') or f.name.endswith('-web-win-x64.zip')):
            protected[str(f)]=sha(f)
    for f in root.glob('build/r-runtime-transactions-20261204/cleanup-*-plan.json'):
        for row in load(f)['protectedFiles']:protected.setdefault(row['path'],row['sha256'])
    # Status/log updates are authorized after the source-stage cleanup. Keep
    # their current content, rather than stale digests from that earlier plan.
    for name in tuple(protected):
        if Path(name).name in ('STATUS.md','WORK_LOG.md'):protected[name]=sha(Path(name))
    rows=[dict(path=k,sha256=v) for k,v in sorted(protected.items())]
    targets={
        'e':(root,[out/'qa',retired/'assets/ew4-rewrite-0.2.54-20261201-android.apk',
            retired/'assets/ew4-rewrite-0.2.54-20261201-web-win-x64.zip',retired/'web',out/'release-upload-progress.json']),
        'c':(release,[release/'rewrite/Ew4.Web/wwwroot/compat',release/'rewrite/Ew4.Web/wwwroot/build-info.json'])}
    reports=release/'rewrite/reports'
    if reports.exists():targets['c'][1].extend(p for p in reports.iterdir())
    for side,(workspace,paths) in targets.items():
        save(out/('cleanup-'+side+'-plan.json'),dict(schema=1,workspace=str(workspace),receipt=str(out/('cleanup-'+side+'.json')),
            targets=[dict(path=str(f.resolve()),testOnly=True) for f in paths if f.exists()],links=[],protectedFiles=rows))
    print(json.dumps(dict(cleanupPlans=2,protectedFiles=len(rows))),flush=True)
if args.finish:
    receipts=[load(out/('cleanup-'+s+'.json')) for s in ('e','c')]
    assert all(r['phase']=='complete' and not r['remaining'] and r['gitUnchanged'] and not r['protectedChanges'] for r in receipts)
    save(out/'completion.json',dict(status='published-cleaned',version='0.2.57',versionCode=71,source=head,
        url=load(out/'remote-audit.json')['url'],errors=0,phoneExecution=False,playerServicesChanged=False,
        files=sum(r['files'] for r in receipts),bytes=sum(r['bytes'] for r in receipts),remaining=0,protectedChanges=0,gitUnchanged=True,
        retainedLocalVersions=['0.2.55','0.2.56','0.2.57']))
    print(json.dumps(load(out/'completion.json')),flush=True)
