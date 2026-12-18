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
    # The HWND can exist before WPF assigns the window title.
    for ($i = 0; $i -lt 50; $i++) {
        $app = Get-Process -Name B3D.SmartPrint -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $target }
        if ($app -and $app.MainWindowTitle -like 'B3D SmartPrint Studio*') { break }
        Start-Sleep -Milliseconds 100
    }
    if (!$app -or $app.MainWindowTitle -notlike 'B3D SmartPrint Studio*') { throw "Studio window missing. Title '$($app.MainWindowTitle)'." }
    $app.Kill()
    $app.WaitForExit()
}
try {
    $env:LOCALAPPDATA = $testRoot
    $env:B3D_DEV_OFFLINE = '0'
    $stage = 'first download'
    $script:downloads = 0
    & $launcher
    Stop-TestStudio
    $stage = 'reuse'
    & $launcher
    Stop-TestStudio
    if ($script:downloads -ne 1) { throw 'Unchanged EXE downloaded again' }

    $stage = 'interrupted update'
    $digest = '0' * 64
    & $launcher
    Stop-TestStudio
    if ($script:downloads -ne 2) { throw 'Update was not attempted' }
    $stage = 'offline batch file'
    $env:B3D_DEV_OFFLINE = '1'
    $result = cmd.exe /d /c 'START_B3D.bat <nul' 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Offline BAT failed. $result" }
    Stop-TestStudio

    $stage = 'modified cache'
    [IO.File]::WriteAllText($target, 'modified')
    $rejected = $false
    try { & $launcher } catch { $rejected = $_.Exception.Message -eq 'Offline rezim.' }
    if (!$rejected) { throw 'Corrupt offline cache was not refused' }
    Write-Host 'PASS launcher download, reuse, corrupt update, offline start, corrupt cache refusal'
} catch {
    $message = "$stage - $($_.Exception.Message) $($_.ScriptStackTrace)" -replace '[\r\n]+',' '
    Write-Host "::error title=Launcher check::$message"
    throw
} finally {
    $env:LOCALAPPDATA = $localData
    $env:B3D_DEV_OFFLINE = $offline
    Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
}
