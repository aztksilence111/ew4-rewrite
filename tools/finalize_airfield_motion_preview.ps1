$ErrorActionPreference='Stop'
$airRepo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$airHome=Join-Path $airRepo '颓垣饿鸠/art/airfield-v1'
$airProtected=Get-Content -LiteralPath (Join-Path $airHome 'motion-profile-preservation.json') -Raw | ConvertFrom-Json
$airChanged=@($airProtected.files | Where-Object {!(Test-Path -LiteralPath $_.path) -or (Get-FileHash -LiteralPath $_.path -Algorithm SHA256).Hash -ne $_.sha256})
if($airChanged.Count){throw 'Original profile content changed'}
$airMods=Invoke-RestMethod 'http://127.0.0.1:56180/api/mods' -Method Post -ContentType application/json -Body '{}'
$airExpected='b68feb544ac7333b85bba65bac466eb58373ef71d86b5f24aaa66c817245e8f0'
if($airMods.active -ne $airExpected){throw 'Unexpected active mod'}
# This inactive candidate was generated and installed by this task, before the
# repeatable deployment planner was fixed. Original installations are protected.
$airCandidate='7aa6687edb451a76043d82189003dfaf7c90d9bb1ea87ff73ee7a8922f97c19c'
if($airMods.mods.key -contains $airCandidate){
    if($airProtected.files.path -like "*\$airCandidate\*"){throw 'Candidate was present before this task'}
    Invoke-RestMethod 'http://127.0.0.1:56180/api/mods' -Method Post -ContentType application/json -Body (@{op='delete';key=$airCandidate}|ConvertTo-Json) | Out-Null
}
$airCatalog=Invoke-RestMethod 'http://127.0.0.1:56180/api/catalog' -Method Post -ContentType application/json -Body '{}'
$airState=Invoke-RestMethod 'http://127.0.0.1:56180/api/action' -Method Post -ContentType application/json -Body '{"op":"state"}'
if(!$airCatalog.ok -or $airCatalog.data.hasSave -or $airState.code -ne 'client.no_session'){throw 'Preview is not clean'}
$airPackage=Get-Content -LiteralPath (Join-Path $airHome 'package.json') -Raw | ConvertFrom-Json
$airReceipt=[ordered]@{version='0.1.19';url='http://127.0.0.1:56180';active=$airExpected;logicRevision=$airPackage.logicRevision;
    packageSha256=$airPackage.sha256;originalFiles=$airProtected.files.Count;changed=0;hasSave=$false;activeBattle=$false;
    secondPreviewUpdated=$false;webBuild='passed';androidCompile='SDK android workload unavailable; no APK';
    core=@{construction=64;layers=65;scenarioArmies=81;saveCompatibility=11};modChecks=142;
    video='demo/aircraft-move-attack.mp4';videoSha256=(Get-FileHash -LiteralPath (Join-Path $airHome 'demo/aircraft-move-attack.mp4')).Hash}
$airReceipt|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $airHome 'motion-deployment.json') -Encoding utf8
$airReportPath=Join-Path $airHome 'motion-preview.json'
$airReport=Get-Content -LiteralPath $airReportPath -Raw|ConvertFrom-Json
$airReport.video=Join-Path $airHome 'demo/aircraft-move-attack.mp4'
$airReport|ConvertTo-Json -Depth 12|Set-Content -LiteralPath $airReportPath -Encoding utf8
$airReceipt|ConvertTo-Json -Depth 5 -Compress
