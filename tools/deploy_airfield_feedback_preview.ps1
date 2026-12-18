$ErrorActionPreference='Stop'
$airRepo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$airHome=Join-Path $airRepo '颓垣饿鸠/art/airfield-v1'
$airProfile=Join-Path $airRepo '颓垣饿鸠/portraits/game-preview/profiles/opening'
$airRuntime=Join-Path $airRepo '颓垣饿鸠/runtime/airfield-20261106'
$airPublished=Join-Path $airRepo 'build/airfield-feedback-20261106/publish'
$airServer=Get-Content -LiteralPath (Join-Path $airProfile 'server.json') -Raw | ConvertFrom-Json
$airProcess=Get-CimInstance Win32_Process -Filter "ProcessId=$($airServer.pid)"
if($airProcess.ExecutablePath -ne (Join-Path $airRuntime 'Ew4.Web.exe') -or $airProcess.CommandLine -notlike '*56180*'){throw 'Preview process identity mismatch'}
$airState=Invoke-RestMethod 'http://127.0.0.1:56180/api/action' -Method Post -ContentType application/json -Body '{"op":"state"}'
if($airState.ok){throw 'Preview has an active battle; preserve it before replacing runtime'}
if($airState.code -ne 'client.no_session'){throw 'Cannot establish preview session state'}
$airProtected=@(Get-ChildItem -LiteralPath $airProfile -Recurse -File | Where-Object {
    $_.Name -notin @('active.json','server.json','server.log','server-error.log')
} | ForEach-Object {[pscustomobject]@{path=$_.FullName;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}})
@{files=$airProtected;previousActive=(Get-Content -LiteralPath (Join-Path $airProfile 'mods/active.json') -Raw);activeBattle=$false} |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $airHome 'feedback-profile-preservation.json') -Encoding utf8
Stop-Process -Id $airServer.pid
Wait-Process -Id $airServer.pid -ErrorAction SilentlyContinue
$airCopied=@()
Get-ChildItem -LiteralPath $airPublished -File | Where-Object {$_.Extension -in @('.dll','.exe','.json')} |
    ForEach-Object { $airTarget=Join-Path $airRuntime $_.Name
        if(!(Test-Path -LiteralPath $airTarget) -or (Get-FileHash -LiteralPath $_.FullName).Hash -ne (Get-FileHash -LiteralPath $airTarget).Hash){
            Copy-Item -LiteralPath $_.FullName -Destination $airTarget
            $airCopied+=$_.Name
        }
    }
& (Join-Path $airRepo '颓垣饿鸠/portraits/game-preview/Start.ps1') -Variant opening -Port 56180
@{copied=$airCopied;originalFiles=$airProtected.Count}|ConvertTo-Json -Compress
