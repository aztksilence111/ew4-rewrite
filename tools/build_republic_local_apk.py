"""Build a bundled-Mod normal or diagnostic APK from authoritative R sources."""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import xml.etree.ElementTree as ET
import zipfile

ROOT=Path(__file__).resolve().parents[1]
HOST=Path('C:/Users/WIN11/.codex/worktrees/r-performance-20261126/o4mod')
OUT=ROOT/'build/republic-local-apk-20261212'
QA=OUT/'qa'
SOURCE=QA/'source'
TOOLS=Path.home()/'.codex/tools'
APK=OUT/'欧陆战争4-颓垣饿鸠-本地测试-preview.20-campaign.4.apk'
DIAGNOSTICS=False
APP_ID='org.ew4.reconstruction.republic.localtest'
VERSION='1.0.6-test.20.4'
CODE=79
LABEL='欧陆战争4：颓垣饿鸠'
COVER_APPROVAL=None


def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def sha(p):
    digest=hashlib.sha256()
    with p.open('rb') as f:
        for block in iter(lambda:f.read(1024*1024),b''):digest.update(block)
    return digest.hexdigest()
def save(p,v):p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(v,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')


def prepare_cover():
    if COVER_APPROVAL is None:return None
    approval=read(COVER_APPROVAL)
    selected=next(row for row in approval['outputs'] if row['file']==approval['selectedMaster'])
    if selected['size']!=[1024,1024]:raise ValueError('Approved master must be 1024 square')
    for row in approval['outputs']:
        if sha(COVER_APPROVAL.parent/row['file'])!=row['sha256']:raise ValueError('Approved artwork changed: '+row['file'])
    icons=[]
    for density,size in [('mdpi',48),('hdpi',72),('xhdpi',96),('xxhdpi',144),('xxxhdpi',192)]:
        row=next(row for row in approval['outputs'] if row['size']==[size,size])
        for name in ['icon','round_icon']:
            dest=SOURCE/'rewrite/Ew4.Android/Resources'/('mipmap-'+density)/(name+'.png')
            dest.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(COVER_APPROVAL.parent/row['file'],dest)
            icons.append({'density':density,'name':name,'size':size,'source':str(COVER_APPROVAL.parent/row['file']),'sha256':row['sha256']})
    receipt={'approval':str(COVER_APPROVAL),'approvalSha256':sha(COVER_APPROVAL),'selectedMaster':str(COVER_APPROVAL.parent/selected['file']),
        'masterSha256':selected['sha256'],'icons':icons,'artworkModified':False,'authoritativeRIconsModified':False}
    save(OUT/'cover.json',receipt)
    return receipt


def prepare():
    if (OUT/'source-inputs.json').exists():raise FileExistsError('Source freeze already complete')
    SOURCE.mkdir(parents=True,exist_ok=True)
    ignore=shutil.ignore_patterns('bin','obj','node_modules','compat','reports','build','build-info.json','.git')
    for name in ['Ew4.Android','Ew4.Core','Ew4.Persistence','Ew4.Legacy','Ew4.Client','Ew4.Mods','Ew4.Web']:
        if not (SOURCE/'rewrite'/name).exists():shutil.copytree(HOST/'rewrite'/name,SOURCE/'rewrite'/name,ignore=ignore)
    shutil.copyfile(HOST/'rewrite/Frontend.Build.targets',SOURCE/'rewrite/Frontend.Build.targets')
    if not (SOURCE/'tools/frontend').exists():shutil.copytree(HOST/'tools/frontend',SOURCE/'tools/frontend')
    if not (SOURCE/'rewrite/data').exists():shutil.copytree(HOST/'rewrite/data',SOURCE/'rewrite/data')
    if not (SOURCE/'rewrite/mod-kit').exists():shutil.copytree(HOST/'rewrite/mod-kit',SOURCE/'rewrite/mod-kit',ignore=ignore)
    manifest_path=SOURCE/'rewrite/Ew4.Android/Properties/AndroidManifest.xml'
    manifest_text=manifest_path.read_text(encoding='utf-8-sig').replace('android:label="欧陆战争4 重构"','android:label="'+LABEL+'"')
    manifest_path.write_text(manifest_text,encoding='utf-8')
    cover=prepare_cover()
    baseline=read(ROOT/'颓垣饿鸠/source/baseline.json');installed=ROOT/baseline['installedMod']
    manifest=read(installed/'mod.json');key=sha(installed/'mod.json')
    if key!=read(installed.parent/'active.json'):raise ValueError('Active Mod changed')
    if manifest['version']!=baseline['version']:raise ValueError('Preview baseline differs')
    packaged=QA/'packaged-mod';packaged.mkdir()
    for name,digest in manifest['files'].items():
        source=installed/name
        if sha(source)!=digest:raise ValueError('Installed content mismatch: '+name)
        dest=packaged/name;dest.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source,dest)
    shutil.copyfile(installed/'mod.json',packaged/'mod.json')
    commanders=read(packaged/'legacy/commanders.json')['commanders'];byid={c['id']:c for c in commanders}
    xml={c.get('id'):c for c in ET.parse(packaged/'original/def_commander.xml').getroot()}
    for name in read(ROOT/'颓垣饿鸠/source/commander-ownership.json'):
        if int(byid[name]['drawlots']) or int(xml[name.rsplit('.',1)[1]].get('drawlots')):raise ValueError('Scenario copy in academy: '+name)
    if any(int(c['drawlots'])!=int(xml[str(c['legacy_id'])].get('drawlots')) for c in commanders):
        raise ValueError('Commander JSON/XML pool configuration differs')
    import sys
    sys.path.insert(0,str(ROOT/'颓垣饿鸠/tools/C15Response'))
    from audit import audit
    province=audit(packaged)
    save(OUT/'province-gate.json',province)
    descriptor={'key':key,'bytes':sum((packaged/n).stat().st_size for n in manifest['files'])}
    save(QA/'packaged-mod.json',descriptor)
    files={p.relative_to(SOURCE).as_posix():sha(p) for p in SOURCE.rglob('*') if p.is_file() and 'node_modules' not in p.parts}
    save(OUT/'source-inputs.json',{'host':str(HOST),'hostRevision':subprocess.check_output(['git','rev-parse','HEAD'],cwd=HOST,text=True).strip(),
        'runtime':'R1.0.6','modVersion':manifest['version'],'modKey':key,'modLogicRevision':manifest['logicRevision'],
        'modFiles':manifest['files'],'sourceFiles':files,'applicationId':APP_ID,
        'applicationVersion':CODE,'applicationDisplayVersion':VERSION,'diagnostics':DIAGNOSTICS,'cover':cover})
    print(json.dumps({'prepared':True,'modVersion':manifest['version'],'modFiles':len(manifest['files']),'runtime':'R1.0.6','diagnostics':DIAGNOSTICS,'provinceGate':province}),flush=True)


def build():
    dotnet=TOOLS/'dotnet-android/dotnet.exe';sdk=TOOLS/'android-sdk';java=TOOLS/'android-jdk'
    command=[str(dotnet),'build','rewrite/Ew4.Android/Ew4.Android.csproj','-c','Release','-t:SignAndroidPackage',
        '--artifacts-path',str(QA/'android-artifacts'),'-p:AndroidSdkDirectory='+str(sdk),'-p:JavaSdkDirectory='+str(java),
        '-p:Ew4PackagedModRoot='+str(QA/'packaged-mod'),'-p:Ew4PackagedModDescriptor='+str(QA/'packaged-mod.json'),
        '-p:Ew4PerformanceDiagnostics='+str(DIAGNOSTICS).lower(),'-p:ApplicationId='+APP_ID,
        '-p:ApplicationVersion='+str(CODE),'-p:ApplicationDisplayVersion='+VERSION,'--nologo','-v:minimal']
    env=dict(os.environ,JAVA_HOME=str(java),PYTHONUTF8='1')
    with (QA/'android-build.log').open('w',encoding='utf-8') as log:
        result=subprocess.run(command,cwd=SOURCE,env=env,stdout=log,stderr=subprocess.STDOUT,timeout=21600)
    if result.returncode:raise RuntimeError('\n'.join((QA/'android-build.log').read_text(encoding='utf-8',errors='replace').splitlines()[-18:]))
    packages=list((QA/'android-artifacts').rglob('*-Signed.apk'))
    if len(packages)!=1:raise ValueError('Expected one signed APK')
    if APK.exists():raise FileExistsError(APK)
    shutil.copyfile(packages[0],APK)
    print(json.dumps({'built':True,'bytes':APK.stat().st_size,'apk':str(APK)},ensure_ascii=False),flush=True)


def verify():
    inputs=read(OUT/'source-inputs.json');sdk=TOOLS/'android-sdk/build-tools/36.0.0'
    commands=[([str(sdk/'apksigner.bat'),'verify','--verbose','--print-certs',str(APK)],'signature.txt'),
        ([str(sdk/'zipalign.exe'),'-c','-P','16','-v','4',str(APK)],'alignment.txt'),
        ([str(sdk/'aapt2.exe'),'dump','badging',str(APK)],'badging.txt')]
    for cmd,name in commands:
        result=subprocess.run(cmd,capture_output=True,text=True,encoding='utf-8',errors='replace')
        (OUT/name).write_text(result.stdout+result.stderr,encoding='utf-8')
        if result.returncode:raise ValueError(name+' verification failed')
    badging=(OUT/'badging.txt').read_text(encoding='utf-8')
    assert "name='"+APP_ID+"'" in badging
    assert "versionCode='"+str(CODE)+"'" in badging
    assert "versionName='"+VERSION+"'" in badging
    assert "application-label:'"+LABEL+"'" in badging
    signature=(OUT/'signature.txt').read_text(encoding='utf-8')
    assert 'a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc' in signature
    assert all(any('Verified using v'+str(n)+' scheme' in line and 'true' in line for line in signature.splitlines()) for n in (2,3))
    checked=0
    with zipfile.ZipFile(APK) as archive:
        assert json.loads(archive.read('assets/performance-test.json'))['key']==inputs['modKey']
        for name,digest in inputs['modFiles'].items():
            assert hashlib.sha256(archive.read('assets/performance-mod/'+name)).hexdigest()==digest,name
            checked+=1
        assert hashlib.sha256(archive.read('assets/performance-mod/mod.json')).hexdigest()==inputs['modKey']
        compatibility=read(SOURCE/'rewrite/Ew4.Web/wwwroot/compat/manifest.json')
        for name,row in compatibility['files'].items():
            assert hashlib.sha256(archive.read('assets/www/compat/'+name)).hexdigest()==row['sha256'],name
        for name in ['menu-art.js','menus.js','pause-objectives.js','app.js','save-export.js','conquest-picker.js','battlefield.js','movement-diagnostics.js','performance.js']:
            assert archive.read('assets/www/'+name)==(SOURCE/'rewrite/Ew4.Web/wwwroot'/name).read_bytes(),name
        assert not any('ew4diag' in n.lower() for n in archive.namelist())
        for abi in ['arm64-v8a','x86_64']:assert 'lib/'+abi+'/libmonodroid.so' in archive.namelist()
        if inputs.get('cover'):
            from PIL import Image
            for row in inputs['cover']['icons']:
                prefix='res/mipmap-'+row['density']
                names=[name for name in archive.namelist() if name.startswith(prefix)
                    and name.rsplit('/',1)[-1]==row['name']+'.png']
                if len(names)!=1:raise ValueError('Missing or ambiguous packaged launcher icon: '+str(row))
                with Image.open(io.BytesIO(archive.read(names[0]))) as actual,Image.open(row['source']) as expected:
                    assert actual.size==expected.size==(row['size'],row['size'])
                    assert actual.convert('RGBA').tobytes()==expected.convert('RGBA').tobytes(),names[0]
        if DIAGNOSTICS:
            diagnostic=archive.read('assets/www/movement-diagnostics.js').decode('utf-8')
            assert all(x in diagnostic for x in ['开始采样','导出采样记录','metricsVersion:3'])
            assert 'requestTotals' in diagnostic and 'requestGroups' in diagnostic and 'aggregateRequest' in diagnostic
            if CODE>=81:assert '1800000' in diagnostic and '单次最长三十分钟' in diagnostic
            startup=(SOURCE/'rewrite/Ew4.Android/Startup.cs').read_text(encoding='utf-8-sig')
            assert 'web.AddJavascriptInterface(new PerformanceBridge(this), "Ew4PerformanceReport")' in startup
        save(OUT/'build-info.json',json.loads(archive.read('assets/www/build-info.json')))
        text=archive.read('assets/performance-mod/rewrite/operations/campaign1_05.lua').decode()
        assert 'route' not in text and 'function final(ctx) return secured(ctx) end' in text
    diagnostic_abis=verify_diagnostic_assemblies() if DIAGNOSTICS else []
    digest=sha(APK);APK.with_suffix('.apk.sha256').write_text(digest+'  '+APK.name+'\n',encoding='utf-8')
    receipt={'apk':str(APK),'bytes':APK.stat().st_size,'sha256':digest,'modVersion':inputs['modVersion'],'modKey':inputs['modKey'],
        'runtime':'R1.0.6','applicationId':inputs['applicationId'],'diagnostics':DIAGNOSTICS,'embeddedModFilesVerified':checked,
        'frontendFilesVerified':len(compatibility['files']),'abi':['arm64-v8a','x86_64'],'signatureVerified':True,'alignment16KiB':True,
        'xufuAnyCaptureOrder':True,'diagnosticAssemblyAbis':diagnostic_abis,'approvedCoverIconsVerified':len(inputs['cover']['icons']) if inputs.get('cover') else 0,
        'samplingLimitMinutes':30 if DIAGNOSTICS and CODE>=81 else 10 if DIAGNOSTICS else None,
        'phoneExecution':False,'errors':0}
    save(OUT/'verification.json',receipt);print(json.dumps(receipt,ensure_ascii=False),flush=True)


def verify_diagnostic_assemblies():
    codecs=sorted((TOOLS/'dotnet-android/packs/Microsoft.Android.Sdk.Windows').glob('*/tools/K4os.Compression.LZ4.dll'),
                  key=lambda p:tuple(int(x) for x in p.parts[-3].split('.')))
    verified=[]
    with zipfile.ZipFile(APK) as archive:
        for abi in ['arm64-v8a','x86_64']:
            elf=archive.read('lib/'+abi+'/libassemblies.'+abi+'.blob.so')
            header=struct.unpack_from('<16sHHIQQQIHHHHHH',elf)
            sections=[struct.unpack_from('<IIQQQQIIQQ',elf,header[6]+i*header[11]) for i in range(header[12])]
            names=elf[sections[header[13]][4]:sections[header[13]][4]+sections[header[13]][5]]
            section,=[s for s in sections if names[s[0]:].split(b'\0',1)[0]==b'payload']
            blob=elf[section[4]:section[4]+section[5]]
            magic,version,count,index_count,index_bytes=struct.unpack_from('<5I',blob)
            assert magic==0x41424158 and index_bytes==index_count*13
            assert version==({'arm64-v8a':0x80010003,'x86_64':0x80030003}[abi])
            descriptors=[struct.unpack_from('<7I',blob,20+index_bytes+i*28) for i in range(count)]
            cursor=20+index_bytes+count*28;assembly_names=[]
            for _ in range(count):
                size,=struct.unpack_from('<I',blob,cursor);cursor+=4
                assembly_names.append(blob[cursor:cursor+size].decode('utf-8'));cursor+=size
            probe=QA/'diagnostic-assemblies'/abi;probe.mkdir(parents=True,exist_ok=True)
            for assembly in ['Ew4.Android','Ew4.Client','Ew4.Core']:
                row=descriptors[assembly_names.index(assembly+'.dll')]
                _,start,size,*_=row;compressed=blob[start:start+size]
                assert compressed.startswith(b'XALZ')
                (probe/(assembly+'.lz4')).write_bytes(compressed)
            result=subprocess.run(['pwsh','-NoProfile','-File',str(ROOT/'tools/decode_android_assemblies.ps1'),
                '-Codec',str(codecs[-1]),'-Folder',str(probe)],capture_output=True,text=True)
            if result.returncode:raise ValueError('Assembly decoding failed: '+result.stderr[-800:])
            data=(probe/'Ew4.Android.dll').read_bytes()
            assert all(marker in data for marker in [b'PerformanceSession',b'StartPerformanceSession',b'SampleDevice',
                b'PickPerformanceExport',b'CompletePerformanceExport',b'PerformanceBridge'])
            assert 'Ew4PerformanceReport'.encode('utf-16-le') in data
            if CODE>=81:
                client=(probe/'Ew4.Client.dll').read_bytes()
                core=(probe/'Ew4.Core.dll').read_bytes()
                assert all(marker in client for marker in [b'CommitWorldBatch',b'AiRoundBatchWork',b'PrepareChangeFrom'])
                assert 'ai.roundBatch.coalescedActions'.encode('utf-16-le') in client
                assert all(marker in core for marker in [b'ValidateConstruction',b'BuildingBlock',b'ReuseValidation',b'RememberValidation',
                    b'StrategicGoalShortlist',b'landingRadius'])
                assert all(text.encode('utf-16-le') in core for text in
                    ('validation.units.reused','ai.strategy.globalFallback','ai.strategy.fullSearchRetries'))
            verified.append(abi)
    return verified


def cleanup_plan():
    inputs=read(OUT/'source-inputs.json')
    protected=[{'path':str(p.resolve()),'sha256':sha(p).upper()} for p in OUT.iterdir() if p.is_file()]
    protected += [{'path':str((HOST/name).resolve()),'sha256':sha(HOST/name).upper()}
                  for name in inputs['sourceFiles'] if (HOST/name).is_file() and not name.startswith('tools/frontend/')]
    protected += [{'path':str((ROOT/'颓垣饿鸠/source/baseline.json').resolve()),'sha256':sha(ROOT/'颓垣饿鸠/source/baseline.json').upper()}]
    if inputs.get('cover'):
        protected += [{'path':inputs['cover']['approval'],'sha256':inputs['cover']['approvalSha256']},
            {'path':inputs['cover']['selectedMaster'],'sha256':inputs['cover']['masterSha256']}]
        protected += [{'path':row['source'],'sha256':row['sha256']} for row in inputs['cover']['icons']]
    save(OUT/'cleanup-plan.json',{'schema':1,'workspace':str(ROOT),'receipt':str(OUT/'cleanup.json'),
        'targets':[{'path':str(QA),'testOnly':True}],'protectedFiles':protected})
    print(json.dumps({'cleanupPlan':str(OUT/'cleanup-plan.json'),'protectedFiles':len(protected)}),flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('action',choices=['prepare','build','verify','cleanup-plan'])
    parser.add_argument('--diagnostics',action='store_true')
    parser.add_argument('--sample-number',type=int,default=16)
    parser.add_argument('--cover-approval',type=Path)
    args=parser.parse_args()
    if args.cover_approval:COVER_APPROVAL=args.cover_approval.resolve()
    if args.sample_number<16:parser.error('Sample number must be at least 16')
    if args.diagnostics:
        DIAGNOSTICS=True
        OUT=ROOT/('build/tyej-perf'+str(args.sample_number)+'-20261213');QA=OUT/'qa';SOURCE=QA/'source'
        APK=OUT/('欧陆战争4-颓垣饿鸠-性能测试-perf'+str(args.sample_number)+'.apk')
        APP_ID='org.ew4.reconstruction.diagnostics.mt';VERSION='1.0.6-perf.'+str(args.sample_number);CODE=64+args.sample_number
        LABEL='欧陆战争4：颓垣饿鸠 性能测试'
    {'prepare':prepare,'build':build,'verify':verify,'cleanup-plan':cleanup_plan}[args.action]()
