$ErrorActionPreference='Stop'
$airRepo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$airHome=Join-Path $airRepo '颓垣饿鸠/art/airfield-v1'
$airQa=Join-Path $airHome 'motion-qa'
$airHost=Get-Content -LiteralPath (Join-Path $airQa 'server.json') -Raw|ConvertFrom-Json
$airProcess=Get-CimInstance Win32_Process -Filter "ProcessId=$($airHost.pid)"
if($airProcess -and ($airProcess.ExecutablePath -ne (Join-Path $airRepo 'build/airfield-motion-20261106/publish/Ew4.Web.exe') -or $airProcess.CommandLine -notlike '*57947*')){throw 'QA process identity changed'}
if($airProcess){Stop-Process -Id $airHost.pid;Wait-Process -Id $airHost.pid -ErrorAction SilentlyContinue}
$airTargets=@('build/airfield-motion-20261106','颓垣饿鸠/art/airfield-v1/motion-qa','颓垣饿鸠/art/airfield-v1/qa',
    '颓垣饿鸠/art/airfield-v1/stage','颓垣饿鸠/art/airfield-v1/Package/bin','颓垣饿鸠/art/airfield-v1/Package/obj')
foreach($airProject in @('Ew4.Core','Ew4.Persistence','Ew4.Legacy','Ew4.Client','Ew4.Mods','Ew4.Web','Ew4.Verify','Ew4.Android')){
    foreach($airFolder in @('bin','obj')){$airTargets+="rewrite/$airProject/$airFolder"}
}
$airStatusBefore=@(git -C $airRepo status --porcelain --untracked-files=no)
$airConsumers=@(Get-CimInstance Win32_Process | Where-Object {$_.Name -in @('Ew4.Web.exe','dotnet.exe','Ew4.Verify.exe','node.exe','python.exe','msedge.exe')})
$airInventory=@()
foreach($airRelative in $airTargets){
    $airPath=[IO.Path]::GetFullPath((Join-Path $airRepo $airRelative))
    if(!$airPath.StartsWith($airRepo+'\',[StringComparison]::OrdinalIgnoreCase) -or $airRelative -like '*runtime*' -or $airRelative -like '*profiles*'){throw 'Unsafe cleanup path'}
    if(!(Test-Path -LiteralPath $airPath)){continue}
    $airItems=@(Get-Item -LiteralPath $airPath;Get-ChildItem -LiteralPath $airPath -Recurse -Force)
    if($airItems.Attributes.Where({($_ -band [IO.FileAttributes]::ReparsePoint) -ne 0}).Count){throw "Linked cleanup target: $airRelative"}
    if(@(git -C $airRepo ls-files -- $airRelative).Count){throw "Tracked cleanup target: $airRelative"}
    foreach($airConsumer in $airConsumers){if($airConsumer.CommandLine -and $airConsumer.CommandLine.Replace('/','\').Contains($airPath+'\')){throw "Active consumer: $airRelative"}}
    $airFiles=@($airItems|Where-Object {!$_.PSIsContainer})
    $airInventory+=@{path=$airPath;files=$airFiles.Count;bytes=($airFiles|Measure-Object Length -Sum).Sum}
}
@{targets=$airInventory;phase='planned'}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $airHome 'motion-cleanup.json') -Encoding utf8
foreach($airTarget in $airInventory){Remove-Item -LiteralPath $airTarget.path -Recurse -Force}
$airRemaining=@($airInventory|Where-Object {Test-Path -LiteralPath $_.path})
$airStatusAfter=@(git -C $airRepo status --porcelain --untracked-files=no)
if(@(Compare-Object $airStatusBefore $airStatusAfter).Count){throw 'Tracked Git state changed during cleanup'}
$airReceipt=@{targets=$airInventory;files=($airInventory|Measure-Object files -Sum).Sum;bytes=($airInventory|Measure-Object bytes -Sum).Sum;
    remaining=$airRemaining.Count;errors=0;gitPreserved=$true;qaPortListening=[bool](Get-NetTCPConnection -LocalPort 57947 -State Listen -ErrorAction SilentlyContinue);
    previewStatus=(Invoke-WebRequest 'http://127.0.0.1:56180/' -UseBasicParsing).StatusCode}
$airReceipt|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $airHome 'motion-cleanup.json') -Encoding utf8
$airReceipt|Select-Object files,bytes,remaining,errors,gitPreserved,qaPortListening,previewStatus|ConvertTo-Json -Compress
