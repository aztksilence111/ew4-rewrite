param(
    [string]$Root = (Split-Path $PSScriptRoot -Parent),
    [string]$RuntimeRoot = '',
    [string]$Destination = '',
    [string]$BuildRoot = '',
    [string]$ExamplePackage = '',
    [string]$ExistingKitArchive = '',
    [string]$SnapshotInventory = '',
    [string]$SigningKeyStore = (Join-Path $env:USERPROFILE '.codex/keys/mt-default.keystore'),
    [string]$SigningConfiguration = (Join-Path $env:USERPROFILE '.codex/keys/mt-default-signing.json'),
    [string]$AndroidBuildTools = (Join-Path $env:USERPROFILE '.codex/tools/android-sdk/build-tools/36.0.0'),
    [string]$SigningJavaHome = (Join-Path $env:USERPROFILE '.codex/tools/android-jdk'),
    [Parameter(Mandatory)][string]$SourceRef,
    [Parameter(Mandatory)][string]$GameVersion,
    [Parameter(Mandatory)][string]$KitVersion,
    [Parameter(Mandatory)][string]$Date
)
$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path -LiteralPath $Root).Path
if (!(Test-Path -LiteralPath $SigningConfiguration -PathType Leaf) -or !(Test-Path -LiteralPath $SigningKeyStore -PathType Leaf)) {
    throw 'MT默认签名尚未核对配置：需要 mt-default.keystore 与 mt-default-signing.json；不再自动使用旧发行密钥。'
}
$signingProfile = Get-Content -LiteralPath $SigningConfiguration -Raw -Encoding utf8 | ConvertFrom-Json
if ($signingProfile.profile -ne 'mt-default' -or $signingProfile.certificateSha256 -notmatch '^[0-9a-fA-F]{64}$' -or
    [string]::IsNullOrWhiteSpace($signingProfile.alias) -or $null -eq $signingProfile.storePassword -or $null -eq $signingProfile.keyPassword) {
    throw 'MT签名配置须包含已核对的证书SHA-256、alias、storePassword与keyPassword。'
}
if ($signingProfile.certificateSha256.ToLowerInvariant() -ne 'a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc') {
    throw '作者包证书不是用户MT默认签名样本对应的AOSP testkey。'
}
if ($GameVersion -notmatch '^\d+\.\d+\.\d+$' -or $KitVersion -notmatch '^\d+\.\d+\.\d+$' -or $Date -notmatch '^\d{8}$') { throw 'Invalid version/date' }
if (!$RuntimeRoot) { $RuntimeRoot = Join-Path $Root "build/release-$GameVersion-$Date/web" }
if (!$Destination) { $Destination = Join-Path $Root "build/author-kit-$GameVersion-$Date/EW4-Mod-Author-$GameVersion-win-x64" }
if (!$BuildRoot) { $BuildRoot = Join-Path $Root "build/author-kit-build-$GameVersion-$Date" }
$RuntimeRoot = (Resolve-Path -LiteralPath $RuntimeRoot).Path
$Destination = [IO.Path]::GetFullPath($Destination)
$BuildRoot = [IO.Path]::GetFullPath($BuildRoot)
$archivePath = $Destination + '.zip'
foreach ($path in @($Destination, $BuildRoot, $archivePath)) {
    if (Test-Path -LiteralPath $path) { throw ('Preserved existing build/output: ' + $path) }
}
$utf8 = New-Object Text.UTF8Encoding($false)
$utf8Bom = New-Object Text.UTF8Encoding($true)
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Write-Json([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 30), $utf8)
}
function Sha256([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Copy-Tree([string]$Source, [string]$Target) {
    New-Item -ItemType Directory -Path $Target -Force | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $Source -Force) {
        Copy-Item -LiteralPath $item.FullName -Destination $Target -Recurse -Force
    }
}

# Pin all inputs either to an authenticated frozen snapshot or a Git release.
$snapshotHash = $null
if ($SnapshotInventory) {
    $SnapshotInventory = (Resolve-Path -LiteralPath $SnapshotInventory).Path
    $snapshotHash = Sha256 $SnapshotInventory
    $snapshot = Get-Content -LiteralPath $SnapshotInventory -Raw -Encoding utf8 | ConvertFrom-Json
    foreach ($entry in $snapshot.PSObject.Properties) {
        $inputPath = [IO.Path]::GetFullPath((Join-Path $Root $entry.Name))
        if (!$inputPath.StartsWith($Root + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or
            !(Test-Path -LiteralPath $inputPath -PathType Leaf) -or (Sha256 $inputPath) -ne $entry.Value) { throw ('Snapshot source mismatch: ' + $entry.Name) }
    }
    if ($SourceRef -notmatch '^[0-9a-f]{40}$') { throw 'Snapshot SourceRef must be the authenticated base commit.' }
} else {
    & git -C $Root diff --quiet $SourceRef -- 'rewrite/Ew4.ModTool/*.cs'
    if ($LASTEXITCODE -ne 0) { throw 'CLI source differs from the requested release; use a matching checkout.' }
    $SourceRef = (& git -C $Root rev-parse $SourceRef).Trim()
}
$releaseInfo = Get-Content -LiteralPath (Join-Path $RuntimeRoot 'release-info.json') -Raw | ConvertFrom-Json
if ($releaseInfo.version -ne $GameVersion -or $releaseInfo.source -ne $SourceRef -or
    ($snapshotHash -and ($releaseInfo.sourceKind -ne 'working-tree-snapshot' -or $releaseInfo.sourceSnapshotSha256 -ne $snapshotHash))) { throw 'Author package runtime version/source mismatch.' }
New-Item -ItemType Directory -Path $BuildRoot -Force | Out-Null
if ($ExistingKitArchive) {
    # A documentation/signing-only update reuses exactly the published CLI/runtime.
    # Extract only manifest-listed immutable files; never copy an author's project or outputs.
    $seed = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ExistingKitArchive).Path)
    try {
        $metaEntries = @($seed.Entries | Where-Object { $_.FullName -match '^[^/]+/author-kit\.json$' })
        if ($metaEntries.Count -ne 1) { throw 'Expected one author package root.' }
        $prefix = $metaEntries[0].FullName.Substring(0, $metaEntries[0].FullName.LastIndexOf('/') + 1)
        function Read-SeedJson([string]$Name) {
            $reader = New-Object IO.StreamReader($seed.GetEntry($prefix + $Name).Open(), [Text.Encoding]::UTF8)
            try { return ($reader.ReadToEnd() | ConvertFrom-Json) } finally { $reader.Dispose() }
        }
        $seedInfo = Read-SeedJson 'author-kit.json'
        if ($seedInfo.gameVersion -ne $GameVersion -or $seedInfo.sourceCommit -ne $releaseInfo.source) { throw 'Seed author package is for a different game/source.' }
        foreach ($entry in (Read-SeedJson 'files.sha256.json').files) {
            $target = [IO.Path]::GetFullPath((Join-Path $Destination $entry.path))
            if (!$target.StartsWith($Destination + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or $entry.path -match '^(project|exports|_work)/') { throw 'Unsafe seed entry.' }
            $zipEntry = $seed.GetEntry($prefix + $entry.path)
            if (!$zipEntry -or $zipEntry.Length -ne $entry.bytes) { throw ('Missing seed content: ' + $entry.path) }
            if ($entry.path -match '^signing/') {
                $stream = $zipEntry.Open()
                $hasher = [Security.Cryptography.SHA256]::Create()
                try { $hash = [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
                finally { $stream.Dispose(); $hasher.Dispose() }
                if ($hash -ne $entry.sha256) { throw ('Seed hash mismatch: ' + $entry.path) }
                continue
            }
            New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zipEntry, $target, $false)
            if ((Sha256 $target) -ne $entry.sha256) { throw ('Seed hash mismatch: ' + $entry.path) }
        }
    } finally { $seed.Dispose() }
} else {
    & dotnet publish (Join-Path $Root 'rewrite/Ew4.ModTool/Ew4.ModTool.csproj') `
        -c Release -r win-x64 --self-contained true `
        ('-p:Ew4RuntimeRoot=' + $RuntimeRoot) `
        --artifacts-path (Join-Path $BuildRoot 'compiler') `
        -o $Destination --nologo --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw 'Author CLI publish failed.' }
}

$libraries = @('Ew4.Mods', 'Ew4.Client', 'Ew4.Core', 'Ew4.Legacy', 'Ew4.Persistence',
    'MoonSharp.Interpreter', 'AssetRipper.TextureDecoder', 'StbImageSharp', 'StbImageWriteSharp')
$runtimeHashes = @()
foreach ($library in $libraries) {
    $sourceLibrary = Join-Path $RuntimeRoot ($library + '.dll')
    $targetLibrary = Join-Path $Destination ($library + '.dll')
    if ((Sha256 $sourceLibrary) -ne (Sha256 $targetLibrary)) { throw ('Published library mismatch: ' + $library) }
    $runtimeHashes += [ordered]@{ file = $library + '.dll'; sha256 = Sha256 $targetLibrary }
}
Copy-Tree (Join-Path $RuntimeRoot 'data') (Join-Path $Destination 'data')
foreach ($name in @('conquest-pages.json', 'city-names.json')) {
    Copy-Item -LiteralPath (Join-Path $RuntimeRoot ('wwwroot/' + $name)) -Destination (Join-Path $Destination ('data/frontend/' + $name)) -Force
}

if ($snapshotHash) {
    Copy-Tree (Join-Path $Root 'rewrite/mod-kit') (Join-Path $Destination 'reference')
} else {
    & git -C $Root archive --format=zip ('--output=' + (Join-Path $BuildRoot 'reference.zip')) $SourceRef rewrite/mod-kit
    if ($LASTEXITCODE -ne 0) { throw 'Cannot snapshot matching documentation.' }
    Expand-Archive -LiteralPath (Join-Path $BuildRoot 'reference.zip') -DestinationPath (Join-Path $BuildRoot 'reference-source')
    Copy-Tree (Join-Path $BuildRoot 'reference-source/rewrite/mod-kit') (Join-Path $Destination 'reference')
}
Copy-Tree (Join-Path $Root 'tools/author-kit') $Destination
$referenceGuide = Join-Path $Destination 'reference/docs/CONFIG_REFERENCE.md'
[IO.File]::WriteAllText($referenceGuide, ([IO.File]::ReadAllText($referenceGuide) + "`n`n作者工程、Mod 与 R 版 APK 内的实际位置见[JSON 路径指南](../../JSON_PATHS.zh-CN.md)，同签名重签见[Android 说明](../../ANDROID_SIGNING.zh-CN.md)。`n"), $utf8)
$skillGuide = Join-Path $Destination 'reference/examples/legacy-skill-parameters/README.md'
[IO.File]::WriteAllText($skillGuide, ([IO.File]::ReadAllText($skillGuide) + "`n`n作者工程放在 project/rewrite/definitions/legacy-skill-parameters.json；R 版 APK 内放在 assets/rewrite/definitions/legacy-skill-parameters.json，并在各自 rewrite/extension.json 注册。完整流程见[JSON 路径指南](../../../JSON_PATHS.zh-CN.md)。`n"), $utf8)
$readmePath = Join-Path $Destination 'README.zh-CN.md'
[IO.File]::WriteAllText($readmePath, ([IO.File]::ReadAllText($readmePath).Replace('0.2.34', $GameVersion)), $utf8)
foreach ($script in @('author.ps1', 'sign-apk.ps1')) {
    $launcherSource = [IO.File]::ReadAllText((Join-Path $Destination $script), [Text.Encoding]::UTF8)
    [IO.File]::WriteAllText((Join-Path $Destination $script), ($launcherSource -replace "`r?`n", "`r`n"), $utf8Bom)
}
foreach ($cmd in Get-ChildItem -LiteralPath $Destination -File -Filter '*.cmd') {
    $cmdSource = [IO.File]::ReadAllText($cmd.FullName)
    [IO.File]::WriteAllText($cmd.FullName, ($cmdSource -replace "`r?`n", "`r`n"), [Text.Encoding]::ASCII)
}

$project = Join-Path $Destination 'project'
New-Item -ItemType Directory -Path (Join-Path $project 'rewrite') -Force | Out-Null
Write-Json (Join-Path $project 'author-project.json') ([ordered]@{ id = 'my-mod'; name = '我的Mod'; version = '1.0.0' })
# The runtime carries the complete inert interface tree and local Markdown.
# Copy its exact files instead of forcing authors to assemble references by hand.
if (!(Test-Path -LiteralPath (Join-Path $Destination 'data/rewrite/README.md'))) { throw 'Matching runtime lacks bundled interface templates; publish the updated runtime first.' }
Copy-Tree (Join-Path $Destination 'data/rewrite') (Join-Path $project 'rewrite')
New-Item -ItemType Directory -Path (Join-Path $Destination 'exports') -Force | Out-Null
$sourceTarget = Join-Path $Destination 'source/Ew4.ModTool'
New-Item -ItemType Directory -Path $sourceTarget -Force | Out-Null
foreach ($source in Get-ChildItem -LiteralPath (Join-Path $Root 'rewrite/Ew4.ModTool') -File -Filter '*.cs') {
    Copy-Item -LiteralPath $source.FullName -Destination $sourceTarget
}
Copy-Item -LiteralPath (Join-Path $Root 'rewrite/Ew4.ModTool/Ew4.ModTool.csproj') -Destination $sourceTarget

# The user requested the verified MT-default identity in future author ZIPs.
# Keep its source outside Git; the distribution receives a verified copy.
$signing = Join-Path $Destination 'signing'
New-Item -ItemType Directory -Path (Join-Path $signing 'build-tools/lib') -Force | Out-Null
Copy-Item -LiteralPath $SigningKeyStore -Destination (Join-Path $signing 'android-signing.keystore')
foreach ($name in @('zipalign.exe', 'libwinpthread-1.dll', 'NOTICE.txt')) {
    Copy-Item -LiteralPath (Join-Path $AndroidBuildTools $name) -Destination (Join-Path $signing 'build-tools')
}
Copy-Item -LiteralPath (Join-Path $AndroidBuildTools 'lib/apksigner.jar') -Destination (Join-Path $signing 'build-tools/lib')
& (Join-Path $SigningJavaHome 'bin/jlink.exe') --add-modules java.base,java.logging,jdk.crypto.ec `
    --strip-debug --no-header-files --no-man-pages --output (Join-Path $signing 'java')
if ($LASTEXITCODE -ne 0) { throw 'Cannot create the standalone signing Java runtime.' }
$certificate = $signingProfile.certificateSha256.ToLowerInvariant()
$keyCheck = & (Join-Path $SigningJavaHome 'bin/keytool.exe') '-J-Duser.language=en' -list -keystore $SigningKeyStore -alias $signingProfile.alias -storepass $signingProfile.storePassword 2>&1
if ($LASTEXITCODE -ne 0 -or (($keyCheck -join '').Replace(':', '').ToLowerInvariant() -notmatch $certificate)) { throw '密钥证书与已核对的MT默认签名指纹不一致。' }
Write-Json (Join-Path $signing 'signing-info.json') ([ordered]@{
    schema = 1; profile = 'mt-default'; keystoreFile = 'android-signing.keystore'; alias = $signingProfile.alias;
    storePassword = $signingProfile.storePassword; keyPassword = $signingProfile.keyPassword;
    certificateSha256 = $certificate; keystoreSha256 = Sha256 $SigningKeyStore;
    packageName = 'org.ew4.reconstruction'; buildToolsVersion = '36.0.0';
    purpose = 'Use the verified MT Manager default signing identity for future APKs.'
})
[IO.File]::WriteAllText((Join-Path $signing 'THIRD_PARTY_NOTICES.md'), @'
# Signing components

Android SDK Build Tools 36.0.0 apksigner and zipalign: Android Open Source Project; Apache License 2.0 and bundled component notices in build-tools/NOTICE.txt. Source: https://android.googlesource.com/platform/tools/apksig/ and https://android.googlesource.com/platform/build/ .

Minimal Java runtime generated with jlink from Microsoft Build of OpenJDK 17.0.14+7. Modules: java.base, java.logging, jdk.crypto.ec. GPLv2 with Classpath Exception and bundled component notices: java/legal/. Corresponding upstream source: https://github.com/microsoft/openjdk-jdk17u/tree/jdk-17.0.14-ga .

The keystore uses the verified MT Manager default identity requested by the owner. The exact certificate SHA-256 is recorded in signing-info.json. It does not match earlier EW4 releases unless their certificate has the same fingerprint.
'@, $utf8)

$exampleReceipt = $null
if ($ExamplePackage) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $ExamplePackage = (Resolve-Path -LiteralPath $ExamplePackage).Path
    $exampleRoot = Join-Path $Destination 'examples/needs-repair/optimized-2.0.2'
    $exampleProject = Join-Path $exampleRoot 'project'
    New-Item -ItemType Directory -Path $exampleProject -Force | Out-Null
    Copy-Item -LiteralPath $ExamplePackage -Destination (Join-Path $exampleRoot 'original.ew4mod')
    $zip = [IO.Compression.ZipFile]::OpenRead($ExamplePackage)
    try {
        $reader = New-Object IO.StreamReader($zip.GetEntry('mod.json').Open(), [Text.Encoding]::UTF8)
        try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
        foreach ($entry in $manifest.files.PSObject.Properties) {
            $target = [IO.Path]::GetFullPath((Join-Path $exampleProject $entry.Name))
            if (!$target.StartsWith($exampleProject + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Example entry leaves project directory.' }
            New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($entry.Name), $target, $false)
            if ((Sha256 $target) -ne $entry.Value) { throw ('Example resource hash mismatch: ' + $entry.Name) }
        }
        Write-Json (Join-Path $exampleProject 'author-project.json') ([ordered]@{ id = $manifest.id; name = $manifest.name; version = $manifest.version })
        $known = Get-Content -LiteralPath (Join-Path $Root 'reverse/reports/mobile-optimized-mod-inspection-20261109.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        Write-Json (Join-Path $exampleRoot 'known-issues.json') ([ordered]@{
            expectedGameVersion = '0.2.34'; originalSha256 = Sha256 $ExamplePackage;
            originalLogicRevision = $manifest.logicRevision; recomputedLogicRevision034 = $known.logicRevisionActual034;
            invalidDamageMultiplierCount = $known.invalidDamageMultiplierCount;
            invalidDamageMultipliers = $known.invalidDamageMultipliers
        })
        $exampleText = @'
# 待作者修复的原始示例

original.ew4mod 为本次手机用户原包，保留原字节。project/ 为其中7个覆盖资源的可编辑副本，未改变数值，另附作者配置文件。

这个示例不是已修复成品。27条轻步兵 damage_multipliers 写成了数组，但接口要求以目标类别为键的对象。五个倍率对应何种类别，需由作者按原设计确认，不能直接猜顺序。

将 project 文件夹拖到作者包根目录的 01-check-project.cmd，即可看到27条具体定位。修好后再拖到 02-build-mod.cmd，让工具生成清单、完整校验并导出。known-issues.json 保存每个错误条目的索引、ID与原数组。

原始清单的规则指纹与0.2.34实际计算结果不一致；内容修好后由官方工具重生成，不要只手动替换哈希。第一位用户的游戏版本尚未确认；本作者包的目标版本固定为0.2.34。
'@
        [IO.File]::WriteAllText((Join-Path $exampleRoot 'README.zh-CN.md'), $exampleText, $utf8)
        $exampleReceipt = [ordered]@{ originalSha256 = Sha256 $ExamplePackage; resourceFiles = @($manifest.files.PSObject.Properties).Count; repaired = $false }
    }
    finally { $zip.Dispose() }
}

Write-Json (Join-Path $Destination 'author-kit.json') ([ordered]@{
    schema = 1; authorKitVersion = $KitVersion; gameVersion = $GameVersion; ruleApi = 3; platform = 'Windows x64'; selfContained = $true;
    updatePolicy = 'Check compatibility each game release; rebuild when base assets, rule fingerprint dependencies, Mod formats or interfaces change.';
    sourceCommit = $SourceRef; repository = 'https://github.com/aztksilence111/ew4-rewrite';
    sourceKind = $(if($snapshotHash){'working-tree-snapshot'}else{'git-commit'}); sourceSnapshotSha256 = $snapshotHash;
    baseRevision = '57c4aa3fb9627dcfb201bb168e5d1897679d0143439fa4d46e8ad58858b8426c';
    runtimeLibraries = $runtimeHashes; needsRepairExample = $exampleReceipt;
    androidSigning = [ordered]@{ bundled = $true; certificateSha256 = $certificate; entry = '03-sign-apk.cmd'; standalone = $true }
})
$immutable = @(Get-ChildItem -LiteralPath $Destination -Recurse -File | Where-Object {
    $relative = $_.FullName.Substring($Destination.Length + 1).Replace('\', '/')
    $relative -notmatch '^(project|exports|_work)/' -and $relative -notmatch '^examples/needs-repair/[^/]+/project/'
} | Sort-Object FullName | ForEach-Object {
    [ordered]@{ path = $_.FullName.Substring($Destination.Length + 1).Replace('\', '/'); bytes = $_.Length; sha256 = Sha256 $_.FullName }
})
Write-Json (Join-Path $Destination 'files.sha256.json') ([ordered]@{ schema = 1; files = $immutable })
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($Destination, $archivePath, [IO.Compression.CompressionLevel]::Optimal, $true)
$result = [ordered]@{ gameVersion = $GameVersion; authorKitVersion = $KitVersion; kit = $Destination; zip = $archivePath;
    zipBytes = (Get-Item -LiteralPath $archivePath).Length; zipSha256 = Sha256 $archivePath;
    immutableFiles = $immutable.Count; runtimeLibrariesMatched = $runtimeHashes.Count; example = $exampleReceipt }
Write-Json (Join-Path (Split-Path $Destination -Parent) 'build-summary.json') $result
[IO.File]::WriteAllText(($archivePath + '.sha256'), ((Sha256 $archivePath) + '  ' + [IO.Path]::GetFileName($archivePath) + "`n"), $utf8)
$result | ConvertTo-Json -Depth 5
