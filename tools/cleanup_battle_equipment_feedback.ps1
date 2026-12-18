$ErrorActionPreference = 'Stop'
$taskWorkspace = [IO.Path]::GetFullPath('E:/Workplace/game/o4mod')
$taskTestRoot = Join-Path $taskWorkspace 'build/battle-equipment-20261111'
$taskReceipt = Join-Path $taskWorkspace 'build/maintenance-20261111/battle-equipment-cleanup.json'
$taskSince = (Get-Item -LiteralPath (Join-Path $taskWorkspace 'rewrite/Ew4.Verify/BattleEquipmentChecks.cs')).CreationTime
$taskProtected = @(Get-Content -LiteralPath (Join-Path $taskTestRoot 'protected.json') -Raw | ConvertFrom-Json)
$taskGitBefore = (& git -C $taskWorkspace diff --binary) -join "`n"
$taskStatusBefore = (& git -C $taskWorkspace status --porcelain=v1 -uno) -join "`n"
$taskProcess = Get-CimInstance Win32_Process -Filter 'ProcessId = 37612'
if ($taskProcess) {
    if ($taskProcess.CommandLine -notlike '*build/battle-equipment-20261111/release-compile/bin/Ew4.Web/debug/Ew4.Web.dll*' -or
        $taskProcess.CommandLine -notlike '*127.0.0.1:56234*') { throw 'Unexpected test process identity' }
    Stop-Process -Id 37612
}
$taskTargets = @($taskTestRoot, (Join-Path $taskWorkspace 'build/equipment-icons-review.png'))
$taskReportRoots = @('rewrite/reports/equipment-fix-20261021','rewrite/reports/consumables-20261021')
foreach ($taskReportRoot in $taskReportRoots) {
    $taskFolder = Join-Path $taskWorkspace $taskReportRoot
    $taskTargets += @(Get-ChildItem -LiteralPath $taskFolder -Recurse -File | Where-Object LastWriteTime -ge $taskSince | ForEach-Object FullName)
}
$taskTargets = @($taskTargets | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -Unique)
$taskFiles = 0L; $taskBytes = 0L
foreach ($taskTarget in $taskTargets) {
    $taskResolved = (Resolve-Path -LiteralPath $taskTarget).Path
    if (-not $taskResolved.StartsWith($taskWorkspace + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw "Outside workspace: $taskResolved" }
    $taskCheck = Get-Item -LiteralPath $taskResolved
    while ($taskCheck.FullName -ne $taskWorkspace) {
        if ($taskCheck.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point: $($taskCheck.FullName)" }
        $taskCheck = $taskCheck.Parent
        if ($null -eq $taskCheck) { $taskCheck = Get-Item -LiteralPath (Split-Path -Parent $taskResolved) }
    }
    $taskNested = @(Get-ChildItem -LiteralPath $taskResolved -Recurse -Force -ErrorAction SilentlyContinue)
    if (@($taskNested | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Nested reparse point' }
    $taskConsumers = @(Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -and $_.CommandLine.Contains($taskResolved) -and $_.ProcessId -ne $PID })
    if ($taskConsumers.Count) { throw "Active consumer: $taskResolved" }
    $taskMeasured = if (Test-Path -LiteralPath $taskResolved -PathType Container) { @($taskNested | Where-Object { -not $_.PSIsContainer }) } else { @(Get-Item -LiteralPath $taskResolved) }
    $taskFiles += $taskMeasured.Count
    $taskBytes += [long](($taskMeasured | Measure-Object Length -Sum).Sum)
    Remove-Item -LiteralPath $taskResolved -Recurse -Force
}
foreach ($taskReportRoot in $taskReportRoots) {
    Get-ChildItem -LiteralPath (Join-Path $taskWorkspace $taskReportRoot) -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
        if ($_.CreationTime -ge $taskSince -and -not (Get-ChildItem -LiteralPath $_.FullName -Force)) { Remove-Item -LiteralPath $_.FullName }
    }
}
$taskChanged = @($taskProtected | Where-Object { -not (Test-Path -LiteralPath $_.path) -or (Get-FileHash -LiteralPath $_.path -Algorithm SHA256).Hash -ne $_.sha256 })
$taskGitAfter = (& git -C $taskWorkspace diff --binary) -join "`n"
$taskStatusAfter = (& git -C $taskWorkspace status --porcelain=v1 -uno) -join "`n"
if ($taskChanged.Count -or $taskGitBefore -ne $taskGitAfter -or $taskStatusBefore -ne $taskStatusAfter) { throw 'Protected files or Git changed during cleanup' }
$taskResidual = @($taskTargets | Where-Object { Test-Path -LiteralPath $_ })
$taskResult = [ordered]@{ date='2026-11-11'; targets=$taskTargets.Count; files=$taskFiles; bytes=$taskBytes; residual=$taskResidual.Count; protected=$taskProtected.Count; protectedChanged=$taskChanged.Count; gitUnchanged=$true; checks=@{equipment=453;battleEquipment=1362;consumables=81;browser=36}; preview='http://127.0.0.1:5192/'; previewPid=24284; stoppedTestPid=37612; androidDeviceTest=$false }
New-Item -ItemType Directory -Path (Split-Path -Parent $taskReceipt) -Force | Out-Null
$taskResult | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $taskReceipt -Encoding utf8
$taskResult | ConvertTo-Json -Compress -Depth 4
