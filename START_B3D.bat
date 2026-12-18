@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "B3D_SELF=%~f0"
echo B3D SmartPrint Studio - kontrola aktualizacii...
powershell.exe -NoLogo -NoProfile -NonInteractive -Command "try { $body = ([IO.File]::ReadAllText($env:B3D_SELF) -split '###PS###',3)[2]; & ([ScriptBlock]::Create($body)) } catch { Write-Host $_.Exception.Message; exit 1 }"
if errorlevel 1 (
  echo Aplikaciu sa nepodarilo spustit. Zatvorte predchadzajuce okno a skontrolujte pripojenie na internet.
  pause
  exit /b 1
)
exit /b 0
###PS###
$ErrorActionPreference = 'Stop'
if ($env:B3D_WAIT_PID) { $pidToWait = [int]$env:B3D_WAIT_PID; Remove-Item Env:B3D_WAIT_PID; Wait-Process -Id $pidToWait -Timeout 30 -ErrorAction SilentlyContinue }
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Join-Path $env:LOCALAPPDATA 'B3D SmartPrint Studio'
[IO.Directory]::CreateDirectory($root) | Out-Null
$exe = Join-Path $root 'B3D.SmartPrint.exe'
$marker = "$exe.sha256"
$pending = "$exe.download"
$backup = "$exe.previous"

function Get-StudioHash([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '')
        } finally { $sha.Dispose() }
    } finally { $stream.Dispose() }
}

function Start-Studio {
    $app = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
    for ($i = 0; $i -lt 120; $i++) {
        $app.Refresh()
        if ($app.HasExited) { throw 'Aplikacia sa predcasne ukoncila.' }
        if ($app.MainWindowHandle -ne 0) { return }
        Start-Sleep -Milliseconds 250
    }
    Write-Warning 'Aplikacia stale startuje.'
}

# Serialize double clicks while checking, replacing and opening the same executable.
$lock = [IO.File]::Open((Join-Path $root 'launcher.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
    $hash = if ([IO.File]::Exists($exe)) { Get-StudioHash $exe }
    $cached = $hash -and [IO.File]::Exists($marker) -and $hash -eq [IO.File]::ReadAllText($marker).Trim()
    $installed = $false
    try {
        if ($env:B3D_DEV_OFFLINE -eq '1') { throw 'Offline rezim.' }
        $repo = 'B3dsk/b3d_smart_print_studio'
        $release = Invoke-RestMethod -UseBasicParsing -TimeoutSec 15 -Uri "https://api.github.com/repos/$repo/releases/tags/dev?v=$([DateTime]::UtcNow.Ticks)"
        $asset = $release.assets | Where-Object { $_.name -ceq 'B3D.SmartPrint.exe' -and $_.state -eq 'uploaded' }
        if (!$asset -or $asset.digest -notmatch '^sha256:([a-f0-9]{64})$') { throw 'Vydanie nema overitelny kontrolny sucet SHA-256.' }
        $expected = $Matches[1]
        if ($hash -ne $expected) {
            Write-Host 'Stahujem a overujem novu verziu z GitHubu...'
            $url = "https://github.com/$repo/releases/download/dev/B3D.SmartPrint.exe?v=$($asset.id)"
            Invoke-WebRequest -UseBasicParsing -TimeoutSec 600 -Uri $url -OutFile $pending
            if ((Get-StudioHash $pending) -ne $expected) {
                throw 'Stiahnuty subor nezodpoveda kontrolnemu suctu vydania.'
            }
            if ([IO.File]::Exists($exe)) { [IO.File]::Replace($pending, $exe, $backup) }
            else { [IO.File]::Move($pending, $exe) }
            $installed = $true
        }
    } catch {
        if (!$cached) { throw }
        Write-Warning $_.Exception.Message
        Write-Host 'Spustam poslednu overenu lokalnu verziu.'
        Start-Studio
        return
    } finally {
        Remove-Item -LiteralPath $pending -Force -ErrorAction SilentlyContinue
    }
    try {
        Start-Studio
    } catch {
        if (!$installed -or !$cached) { throw }
        Write-Warning 'Nova verzia sa nespustila. Obnovujem poslednu overenu verziu.'
        [IO.File]::Replace($backup, $exe, $pending)
        Remove-Item -LiteralPath $pending -Force -ErrorAction SilentlyContinue
        Start-Studio
        return
    }
    [IO.File]::WriteAllText($marker, $expected)
    Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue
} finally {
    $lock.Dispose()
}
