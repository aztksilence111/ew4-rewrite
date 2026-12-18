"""Build original and bundled-Mod diagnostic APKs from one current R snapshot."""
import importlib.util
import io
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import zipfile

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('local_apk', ROOT / 'tools/build_republic_local_apk.py')
p = importlib.util.module_from_spec(spec)
spec.loader.exec_module(p)
OUT = ROOT / 'build/dual-test-apks-20261216'
p.OUT = OUT
p.QA = OUT / 'qa'
p.SOURCE = p.QA / 'source'
p.DIAGNOSTICS = True
p.VERSION = '1.0.6-perf.25'
p.CODE = 89
p.APP_ID = 'org.ew4.reconstruction.diagnostics.original'
p.LABEL = '欧陆战争4 原版内容 性能测试'
ORIGINAL = ROOT / 'build/tyej-perf23-original-final-20261215/欧陆战争4-R1.0.6-原版内容-性能测试.apk'
VARIANTS = [
    dict(kind='original', label=p.LABEL, appId=p.APP_ID, filename='欧陆战争4-原版内容-性能测试-perf25.apk'),
    dict(kind='mod', label='欧陆战争4：颓垣饿鸠 性能测试', appId='org.ew4.reconstruction.diagnostics.mt',
         filename='欧陆战争4：颓垣饿鸠-性能测试-perf25.apk'),
]


def run(command, log, cwd=None):
    env = dict(os.environ, JAVA_HOME=str(p.TOOLS / 'android-jdk'), PYTHONUTF8='1')
    with log.open('w', encoding='utf-8') as output:
        result = subprocess.run(command, cwd=cwd, env=env, stdout=output, stderr=subprocess.STDOUT, timeout=21600)
    if result.returncode:
        raise RuntimeError('\n'.join(log.read_text(encoding='utf-8', errors='replace').splitlines()[-24:]))


def prepare():
    p.prepare()
    # Reuse the previously verified original artwork, never the Mod launcher image.
    from PIL import Image
    icons = []
    with zipfile.ZipFile(ORIGINAL) as archive:
        for density in ('mdpi', 'hdpi', 'xhdpi', 'xxhdpi', 'xxxhdpi'):
            for name in ('icon', 'round_icon'):
                match, = [n for n in archive.namelist() if n.startswith('res/mipmap-' + density + '-')
                          and n.rsplit('/', 1)[-1] == name + '.png']
                target = p.SOURCE / 'rewrite/Ew4.Android/Resources' / ('mipmap-' + density) / (name + '.png')
                # Store canonical PNGs; aapt may have encoded compiled PNG chunks.
                with Image.open(io.BytesIO(archive.read(match))) as image:
                    image.convert('RGBA').save(target)
                icons.append(dict(density=density, name=name, source=str(target), sha256=p.sha(target)))
    p.save(OUT / 'original-cover.json', dict(referenceApk=str(ORIGINAL), referenceSha256=p.sha(ORIGINAL), icons=icons))
    stage = p.QA / 'packaged-mod'
    group_source = ROOT / '颓垣饿鸠/source/conquests/1916-legion/ai_groups.py'
    gs = importlib.util.spec_from_file_location('authored_groups', group_source)
    groups = importlib.util.module_from_spec(gs)
    gs.loader.exec_module(groups)
    receipt = groups.apply(stage)
    assert receipt['applied'] and receipt['countries'] == 65 and receipt['groups'] == 27
    extension_path = stage / 'rewrite/extension.json'
    extension = p.read(extension_path)
    setting = p.read(ROOT / '颓垣饿鸠/source/skills/ai-settings.json')['disableHostileAiActiveSkills']
    assert setting is False
    extension['disableHostileAiActiveSkills'] = setting
    p.save(extension_path, extension)
    helper = p.QA / 'seal-helper'
    helper.mkdir()
    (helper / 'Seal.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
<ItemGroup><ProjectReference Include="../source/rewrite/Ew4.Mods/Ew4.Mods.csproj" /></ItemGroup></Project>''', encoding='utf-8')
    (helper / 'Program.cs').write_text('''using System.Text.Json;
using Ew4.Mods;
var data = Path.GetFullPath(args[0]); var stage = Path.GetFullPath(args[1]);
byte[] BaseRead(string path) => File.ReadAllBytes(Path.Combine(data, path));
var baseline = new ModBase(BaseRead, Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(data, path).Replace('\\\\', '/')));
var manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllBytes(Path.Combine(stage, "mod.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var store = new ModStore(baseline, Path.Combine(args[2], "mods"), Path.Combine(args[2], "saves"));
store.Seal(stage, manifest.Id, "欧陆战争4：颓垣饿鸠", manifest.Version + "-groups.1", manifest.Scenarios, manifest.Warnings);
''', encoding='utf-8')
    run(['dotnet', 'run', '--project', str(helper), '-c', 'Release', '--',
         str(p.SOURCE / 'rewrite/data'), str(stage), str(p.QA / 'seal-profile')], p.QA / 'seal.log')
    manifest = p.read(stage / 'mod.json')
    inputs = p.read(OUT / 'source-inputs.json')
    changed = [n for n, digest in manifest['files'].items() if inputs['modFiles'].get(n) != digest]
    assert set(changed) == {'rewrite/ai-groups.json', 'rewrite/extension.json'}, changed
    inputs.update(baseModKey=inputs['modKey'], baseModVersion=inputs['modVersion'],
                  modKey=p.sha(stage / 'mod.json'), modVersion=manifest['version'], modFiles=manifest['files'],
                  modLogicRevision=manifest['logicRevision'], authoredAiGroups=receipt,
                  disableHostileAiActiveSkills=False, variants=VARIANTS,
                  version=p.VERSION, versionCode=p.CODE, benchmarkRun=False)
    p.save(OUT / 'source-inputs.json', inputs)
    p.save(p.QA / 'packaged-mod.json', dict(key=inputs['modKey'], bytes=sum((stage / n).stat().st_size for n in manifest['files'])))
    p.save(OUT / 'content-delta.json', dict(files=changed, aiGroups=receipt, disableHostileAiActiveSkills=False))
    print(json.dumps(dict(prepared=True, modKey=inputs['modKey'], version=p.VERSION)), flush=True)


def build_variant(variant):
    kind = variant['kind']
    if kind == 'mod':
        p.COVER_APPROVAL = ROOT / 'output/imagegen/tyej-apk-cover-v1/approved.json'
        cover = p.prepare_cover()
    else:
        cover = p.read(OUT / 'original-cover.json')
    manifest = p.SOURCE / 'rewrite/Ew4.Android/Properties/AndroidManifest.xml'
    manifest.write_text(re.sub(r'android:label="[^"]*"', 'android:label="' + variant['label'] + '"',
                              manifest.read_text(encoding='utf-8')), encoding='utf-8')
    artifacts = p.QA / (kind + '-artifacts')
    command = [str(p.TOOLS / 'dotnet-android/dotnet.exe'), 'build', 'rewrite/Ew4.Android/Ew4.Android.csproj',
               '-c', 'Release', '-t:SignAndroidPackage', '--artifacts-path', str(artifacts),
               '-p:AndroidSdkDirectory=' + str(p.TOOLS / 'android-sdk'),
               '-p:JavaSdkDirectory=' + str(p.TOOLS / 'android-jdk'), '-p:Ew4PerformanceDiagnostics=true',
               '-p:ApplicationId=' + variant['appId'], '-p:ApplicationVersion=' + str(p.CODE),
               '-p:ApplicationDisplayVersion=' + p.VERSION, '--nologo', '-v:minimal']
    if kind == 'mod':
        command += ['-p:Ew4PackagedModRoot=' + str(p.QA / 'packaged-mod'),
                    '-p:Ew4PackagedModDescriptor=' + str(p.QA / 'packaged-mod.json')]
    print(json.dumps(dict(building=kind), ensure_ascii=False), flush=True)
    log = p.QA / (kind + '-build.log')
    run(command, log, p.SOURCE)
    packages = list(artifacts.rglob('*-Signed.apk'))
    assert len(packages) == 1, packages
    apk = OUT / variant['filename']
    if apk.exists():
        raise FileExistsError(apk)
    shutil.copyfile(packages[0], apk)
    tail = log.read_text(encoding='utf-8', errors='replace').splitlines()[-10:]
    p.save(OUT / (kind + '-build.json'), dict(command=command, outputTail=tail))
    verify_variant(variant, apk, cover)


def verify_variant(variant, apk, cover):
    from PIL import Image
    kind = variant['kind']
    sdk = p.TOOLS / 'android-sdk/build-tools/36.0.0'
    outputs = {}
    for name, command in (
        ('signature', [str(sdk / 'apksigner.bat'), 'verify', '--verbose', '--print-certs', str(apk)]),
        ('alignment', [str(sdk / 'zipalign.exe'), '-c', '-P', '16', '4', str(apk)]),
        ('badging', [str(sdk / 'aapt2.exe'), 'dump', 'badging', str(apk)])):
        result = subprocess.run(command, capture_output=True, text=True, encoding='utf-8', errors='replace',
                                env=dict(os.environ, JAVA_HOME=str(p.TOOLS / 'android-jdk')))
        assert result.returncode == 0, (name, result.stdout, result.stderr)
        outputs[name] = result.stdout + result.stderr
    assert 'a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc' in outputs['signature']
    assert all(any('Verified using v' + str(n) + ' scheme' in line and 'true' in line
                   for line in outputs['signature'].splitlines()) for n in (2, 3))
    assert "name='" + variant['appId'] + "'" in outputs['badging']
    assert "application-label:'" + variant['label'] + "'" in outputs['badging']
    assert "versionCode='89'" in outputs['badging'] and "versionName='" + p.VERSION + "'" in outputs['badging']
    p.save(OUT / (kind + '-package-check.json'), outputs)
    inputs = p.read(OUT / 'source-inputs.json')
    with zipfile.ZipFile(apk) as archive:
        names = archive.namelist()
        for abi in ('arm64-v8a', 'x86_64'):
            assert 'lib/' + abi + '/libmonodroid.so' in names
        mod_files = [n for n in names if n.startswith('assets/performance-mod/')]
        if kind == 'original':
            assert not mod_files and 'assets/performance-test.json' not in names
        else:
            assert json.loads(archive.read('assets/performance-test.json'))['key'] == inputs['modKey']
            for name, digest in inputs['modFiles'].items():
                assert p.hashlib.sha256(archive.read('assets/performance-mod/' + name)).hexdigest() == digest, name
            assert p.hashlib.sha256(archive.read('assets/performance-mod/mod.json')).hexdigest() == inputs['modKey']
            assert json.loads(archive.read('assets/performance-mod/rewrite/extension.json'))['disableHostileAiActiveSkills'] is False
        for row in cover['icons']:
            match, = [n for n in names if n.startswith('res/mipmap-' + row['density']) and n.rsplit('/', 1)[-1] == row['name'] + '.png']
            with Image.open(io.BytesIO(archive.read(match))) as actual, Image.open(row['source']) as expected:
                assert actual.convert('RGBA').tobytes() == expected.convert('RGBA').tobytes()
        assert '1800000' in archive.read('assets/www/movement-diagnostics.js').decode('utf-8')
    digest = p.sha(apk)
    apk.with_suffix('.apk.sha256').write_text(digest + '  ' + apk.name + '\n', encoding='utf-8')
    receipt = dict(**variant, apk=str(apk), bytes=apk.stat().st_size, sha256=digest, version=p.VERSION,
                   versionCode=p.CODE, runtime='R1.0.6', diagnostics=True, samplingLimitMinutes=30,
                   embeddedMod=kind == 'mod', modKey=inputs['modKey'] if kind == 'mod' else None,
                   verifiedModFiles=len(mod_files), verifiedCoverIcons=10, abis=['arm64-v8a', 'x86_64'],
                   signatureVerified=True, alignment16KiB=True, benchmarkRun=False, installed=False, errors=0)
    p.save(OUT / (kind + '-verification.json'), receipt)
    print(json.dumps(receipt, ensure_ascii=False), flush=True)


def finalize():
    rows = [p.read(OUT / (v['kind'] + '-verification.json')) for v in VARIANTS]
    p.save(OUT / 'verification.json', dict(packages=rows, sameRuntimeSnapshot=True, errors=0))
    (OUT / 'SHA256SUMS.txt').write_text(''.join(r['sha256'] + '  ' + r['filename'] + '\n' for r in rows), encoding='utf-8')
    text = '# 原版与 Mod 本地采样测试 APK\n\n两包共用 2026-12-16 最新 R1.0.6 源码快照，版本 1.0.6-perf.25（89）。含最新国别交接、战斗落账和单位决策优化。\n\n'
    text += '| 内容 | APK | 大小 | 应用 ID | 封面 |\n| --- | --- | ---: | --- | --- |\n'
    for row in rows:
        text += '| ' + ('游戏原版内容，无内置 Mod' if row['kind'] == 'original' else '完整《颓垣饿鸠》Mod') + ' | [' + row['filename'] + '](' + row['filename'] + ') | ' + f"{row['bytes'] / 1048576:.1f} MiB" + ' | `' + row['appId'] + '` | ' + ('游戏原版封面' if row['kind'] == 'original' else '已确认的孙中山 Mod 封面') + ' |\n'
    text += '\n两个应用 ID 不同，可同时安装；沿用各自此前测试版 ID，安装将更新对应测试应用。两包均为 MT 签名，支持 arm64-v8a / x86_64、Android 8.0 及以上。\n\n'
    text += 'Mod 包保留完整内容及 1916 年 65 国、27 军团配置，明确允许敌方 AI 使用主动技能。内容在独立封包目录生成，未改写已安装 Mod 或玩家存档。\n\n'
    text += '两包均开放 30 分钟性能采样：主菜单设置或对局暂停菜单中开始采样，再导出采样记录。采样开关不改变游戏规则或绘制；本批未重新运行桌面性能基准，也未安装到设备。只进行了构建及一次封包完整性、身份、封面、签名和对齐检查。\n\n'
    text += '包身份与 SHA-256 见 [verification.json](verification.json) 和 [SHA256SUMS.txt](SHA256SUMS.txt)。这是测试版，不是普通正式发行包；不能据此宣称手机提速幅度。\n'
    (OUT / 'README.md').write_text(text, encoding='utf-8')
    p.cleanup_plan()


if __name__ == '__main__':
    prepare()
    for variant in VARIANTS:
        build_variant(variant)
    finalize()
