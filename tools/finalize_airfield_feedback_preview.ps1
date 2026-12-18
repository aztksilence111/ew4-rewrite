$ErrorActionPreference='Stop'
$airRepo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$airHome=Join-Path $airRepo '颓垣饿鸠/art/airfield-v1'
$airProtected=Get-Content -LiteralPath (Join-Path $airHome 'feedback-profile-preservation.json') -Raw | ConvertFrom-Json
$airChanged=@($airProtected.files | Where-Object {!(Test-Path -LiteralPath $_.path) -or (Get-FileHash -LiteralPath $_.path -Algorithm SHA256).Hash -ne $_.sha256})
if($airChanged.Count){throw 'Original profile content changed'}
$airMods=Invoke-RestMethod 'http://127.0.0.1:56180/api/mods'
$airExpected='64999fdd8f1ddb084e8b7785e48fccbb1af87e286d1db40f2c08ac29e186ae68'
if($airMods.active -ne $airExpected){throw 'Unexpected active mod'}
$airCatalog=Invoke-RestMethod 'http://127.0.0.1:56180/api/catalog' -Method Post -ContentType application/json -Body '{}'
$airState=Invoke-RestMethod 'http://127.0.0.1:56180/api/action' -Method Post -ContentType application/json -Body '{"op":"state"}'
if(!$airCatalog.ok -or $airCatalog.data.hasSave -or $airState.code -ne 'client.no_session'){throw 'Preview is not clean'}
$airPackage=Get-Content -LiteralPath (Join-Path $airHome 'package.json') -Raw | ConvertFrom-Json
$airServer=Get-Content -LiteralPath (Join-Path $airRepo '颓垣饿鸠/portraits/game-preview/profiles/opening/server.json') -Raw | ConvertFrom-Json
$airReceipt=[ordered]@{version='0.1.20';url='http://127.0.0.1:56180';pid=$airServer.pid;active=$airExpected;logicRevision=$airPackage.logicRevision;
    packageSha256=$airPackage.sha256;originalFiles=$airProtected.files.Count;changed=0;hasSave=$false;activeBattle=$false;
    secondPreviewUpdated=$false;webBuild='passed';android='No new APK or device validation';
    core=@{layers=72;scenarioArmies=81;saveCompatibility=11};modChecks=150;artChecks=34;
    video='demo/feedback-move-attack.mp4';videoSha256=(Get-FileHash -LiteralPath (Join-Path $airHome 'demo/feedback-move-attack.mp4')).Hash}
$airReceipt|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $airHome 'feedback-deployment.json') -Encoding utf8
$airReportPath=Join-Path $airHome 'feedback-preview.json'
$airReport=Get-Content -LiteralPath $airReportPath -Raw|ConvertFrom-Json
$airReport.video=Join-Path $airHome 'demo/feedback-move-attack.mp4'
$airReport|ConvertTo-Json -Depth 12|Set-Content -LiteralPath $airReportPath -Encoding utf8
$airReceipt|ConvertTo-Json -Depth 5 -Compress
