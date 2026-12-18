param([Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $Executable).Path
$digest = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()
$bat = Join-Path $PSScriptRoot '../START_B3D.bat'
$launcher = [ScriptBlock]::Create(([IO.File]::ReadAllText($bat) -split '###PS###',3)[2])
$localData = $env:LOCALAPPDATA
$offline = $env:B3D_DEV_OFFLINE
$scratch = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$testRoot = Join-Path $scratch "B3D launcher $([guid]::NewGuid())"
$target = Join-Path (Join-Path $testRoot 'B3D SmartPrint Studio') 'B3D.SmartPrint.exe'

# Fake only the public HTTP responses. The window comes from the actual published EXE.
function Invoke-RestMethod([switch]$UseBasicParsing, $TimeoutSec, $Uri) {
    if ($Uri -notlike 'https://api.github.com/repos/B3dsk/b3d_smart_print_studio/releases/tags/dev?*') { throw $Uri }
    return @{assets=@(@{name='B3D.SmartPrint.exe'; state='uploaded'; digest="sha256:$digest"; id=1})}
}
function Invoke-WebRequest([switch]$UseBasicParsing, $TimeoutSec, $Uri, $OutFile) {
    if ($Uri -ne 'https://github.com/B3dsk/b3d_smart_print_studio/releases/download/dev/B3D.SmartPrint.exe?v=1') { throw $Uri }
    $script:downloads++
    if ($script:downloads -eq 1) { Copy-Item -LiteralPath $source -Destination $OutFile }
    else { [IO.File]::WriteAllText($OutFile, 'truncated') }
}
function Stop-TestStudio {
    $app = Get-Process -Name B3D.SmartPrint | Where-Object { $_.Path -eq $target }
    if (!$app -or $app.MainWindowTitle -notlike 'B3D SmartPrint Studio*') { throw 'Studio window missing' }
    $app.Kill()
    $app.WaitForExit()
}
try {
    $env:LOCALAPPDATA = $testRoot
    $env:B3D_DEV_OFFLINE = '0'
    $script:downloads = 0
    & $launcher
    Stop-TestStudio
    & $launcher
    Stop-TestStudio
    if ($script:downloads -ne 1) { throw 'Unchanged EXE downloaded again' }

    $digest = '0' * 64
    & $launcher
    Stop-TestStudio
    if ($script:downloads -ne 2) { throw 'Update was not attempted' }
    $env:B3D_DEV_OFFLINE = '1'
    cmd.exe /d /c 'START_B3D.bat <nul'
    if ($LASTEXITCODE -ne 0) { throw 'Offline BAT failed' }
    Stop-TestStudio

    [IO.File]::WriteAllText($target, 'modified')
    $rejected = $false
    try { & $launcher } catch { $rejected = $_.Exception.Message -eq 'Offline rezim.' }
    if (!$rejected) { throw 'Corrupt offline cache was not refused' }
    Write-Host 'PASS launcher download, reuse, corrupt update, offline start, corrupt cache refusal'
} finally {
    $env:LOCALAPPDATA = $localData
    $env:B3D_DEV_OFFLINE = $offline
    Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
}
