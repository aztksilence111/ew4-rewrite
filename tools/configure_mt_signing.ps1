[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$KeyStore,
    [Parameter(Mandatory)][string]$Alias,
    [Parameter(Mandatory)][string]$StorePassword,
    [Parameter(Mandatory)][string]$KeyPassword,
    [string]$ReferenceApk = '',
    [string]$ExpectedCertificateSha256 = '',
    [string]$JavaRoot = (Join-Path $env:USERPROFILE '.codex/tools/android-jdk'),
    [string]$BuildTools = (Join-Path $env:USERPROFILE '.codex/tools/android-sdk/build-tools/36.0.0')
)
$ErrorActionPreference = 'Stop'
$keyInput = (Resolve-Path -LiteralPath $KeyStore).Path
$java = Join-Path $JavaRoot 'bin/java.exe'
if ($ReferenceApk) {
    $reference = (Resolve-Path -LiteralPath $ReferenceApk).Path
    $signature = @(& $java -jar (Join-Path $BuildTools 'lib/apksigner.jar') verify --verbose --print-certs $reference 2>&1)
    if ($LASTEXITCODE) { throw '参考APK签名验证失败。' }
    $matches = [regex]::Matches(($signature -join "`n"), 'certificate SHA-256 digest:\s*([0-9a-fA-F]{64})')
    if ($matches.Count -ne 1) { throw '参考APK须有唯一签名证书。' }
    $referenceCertificate = $matches[0].Groups[1].Value.ToLowerInvariant()
    if ($ExpectedCertificateSha256 -and $ExpectedCertificateSha256.Replace(':','').ToLowerInvariant() -ne $referenceCertificate) { throw '参考APK与指定MT证书指纹不一致。' }
    $ExpectedCertificateSha256 = $referenceCertificate
}
$certificate = $ExpectedCertificateSha256.Replace(':','').ToLowerInvariant()
if ($certificate -notmatch '^[0-9a-f]{64}$') { throw '须提供经MT默认选项签名的参考APK或其证书SHA-256。' }
if ($certificate -eq '82e8ba69b415d50193f7a6c2fd95d9d67f39d396bc321c1f0b03cf4bfb7c9df1') { throw '这是旧R版自有证书，不是本次要切换的MT默认证书。' }
if ($certificate -ne 'a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc') {
    throw '证书不是用户MT样本已确认的AOSP testkey签名身份。请核对MT签名选项。'
}
$keyInfo = @(& (Join-Path $JavaRoot 'bin/keytool.exe') '-J-Duser.language=en' -list -v -keystore $keyInput -alias $Alias -storepass $StorePassword 2>&1)
if ($LASTEXITCODE -or ($keyInfo -join "`n") -notmatch 'PrivateKeyEntry' -or ($keyInfo -join '').Replace(':','').ToLowerInvariant() -notmatch $certificate) {
    throw '密钥库须包含与参考MT证书匹配的私钥；单独证书或APK不能用来签名。'
}
$keyRoot = Join-Path $env:USERPROFILE '.codex/keys'
$target = Join-Path $keyRoot 'mt-default.keystore'
$jsonPath = Join-Path $keyRoot 'mt-default-signing.json'
$propsPath = Join-Path $keyRoot 'mt-default-signing.props'
foreach ($path in @($target,$jsonPath,$propsPath)) { if (Test-Path -LiteralPath $path) { throw '保留既有MT签名配置；请先核对现有文件，不自动覆盖。' } }
New-Item -ItemType Directory -Path $keyRoot -Force | Out-Null
Copy-Item -LiteralPath $keyInput -Destination $target
$utf8 = [Text.UTF8Encoding]::new($false)
$profile = [ordered]@{schema=1;profile='mt-default';certificateSha256=$certificate;alias=$Alias;storePassword=$StorePassword;keyPassword=$KeyPassword;
    keystoreSha256=(Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant();referenceApkSha256=$(if($ReferenceApk){(Get-FileHash -LiteralPath $reference -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null})}
[IO.File]::WriteAllText($jsonPath,($profile|ConvertTo-Json),$utf8)
function Xml([string]$Value) { [Security.SecurityElement]::Escape($Value) }
$props = '<Project><PropertyGroup><AndroidKeyStore>true</AndroidKeyStore><AndroidSigningKeyStore>'+ (Xml $target) +
    '</AndroidSigningKeyStore><AndroidSigningKeyAlias>'+ (Xml $Alias) +'</AndroidSigningKeyAlias><AndroidSigningStorePass>'+ (Xml $StorePassword) +
    '</AndroidSigningStorePass><AndroidSigningKeyPass>'+ (Xml $KeyPassword) +'</AndroidSigningKeyPass><Ew4SigningCertificateSha256>'+ $certificate +
    '</Ew4SigningCertificateSha256><Ew4SigningProfile>mt-default</Ew4SigningProfile></PropertyGroup></Project>'
[IO.File]::WriteAllText($propsPath,$props,$utf8)
[ordered]@{profile='mt-default';certificateSha256=$certificate;configured=$true;privateConfiguration=$keyRoot}|ConvertTo-Json -Compress
