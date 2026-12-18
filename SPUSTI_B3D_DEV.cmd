@echo off
setlocal
set "B3D_SELF=%~f0"
powershell.exe -NoLogo -NoProfile -Command "$s=[IO.File]::ReadAllText($env:B3D_SELF); & ([scriptblock]::Create(($s -split '###PS###',3)[2]))"
if errorlevel 1 (
  echo Ak chyba GitHub CLI: winget install --id GitHub.cli -e
  echo Prihlasenie: gh auth login --hostname github.com --web
  pause
  exit /b 1
)
exit /b 0
###PS###
$ErrorActionPreference='Stop'
$root=Join-Path $env:LOCALAPPDATA 'B3D\SmartPrint-DEV'
[IO.Directory]::CreateDirectory($root) | Out-Null
$api='repos/B3dsk/b3d_smart_print_studio/actions'
$env:GH_PROMPT_DISABLED='1'
$env:GH_HOST='github.com'
function ReadApi($endpoint) {
    $data=& $gh api $endpoint
    if($LASTEXITCODE -ne 0){throw 'GitHub nedostupny alebo chyba opravnenie.'}
    ($data -join [Environment]::NewLine) | ConvertFrom-Json
}
function Launch($dir) {
    $exe=Join-Path $dir 'B3D.SmartPrint.exe'
    $app=Start-Process -FilePath $exe -WorkingDirectory $dir -PassThru
    for($i=0;$i -lt 60;$i++){
        Start-Sleep -Milliseconds 500
        $app.Refresh()
        if($app.HasExited){throw 'Aplikacia sa predcasne ukoncila.'}
        if($app.MainWindowHandle -ne 0){Write-Host $app.MainWindowTitle;return}
    }
    Write-Warning 'Okno sa zatial nezobrazilo. Proces stale bezi.'
    exit 0
}
$old=Get-ChildItem -LiteralPath $root -Directory | Where-Object { $_.Name -match '^\d+$' -and (Test-Path (Join-Path $_.FullName 'ready.txt')) } | Sort-Object {[long]$_.Name} -Descending | Select-Object -First 1
$tmp=$null
try {
    if($env:B3D_DEV_OFFLINE -eq '1'){throw 'Offline rezim.'}
    Write-Host 'B3D SmartPrint DEV - kontrola aktualizacii...'
    $gh=(Get-Command gh.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $items=(ReadApi "$api/artifacts?per_page=100").artifacts
    $found=$null
    foreach($a in $items){
        if($a.expired -or $a.name -notmatch '^B3D-SmartPrint-.*DEV-win-x64$' -or $a.workflow_run.head_repository_id -ne 1485164421 -or $a.workflow_run.head_branch -ne 'dev/1.7-stl-orca-preview'){continue}
        $run=ReadApi "$api/runs/$([long]$a.workflow_run.id)"
        if($run.workflow_id -eq 442442637 -and $run.conclusion -eq 'success' -and $run.head_sha -eq $a.workflow_run.head_sha){$found=$a;break}
    }
    if(!$found){throw 'Ziadny dostupny uspesny DEV balik.'}
    $id=[long]$found.id
    if($old -and [long]$old.Name -eq $id){Launch $old.FullName;exit 0}
    $tmp=Join-Path $root ([guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($tmp) | Out-Null
    $zip=Join-Path $tmp 'build.zip'
    Write-Host "Stahujem DEV build $($run.run_number).$($run.run_attempt) (balik $id)..."
    $info=New-Object Diagnostics.ProcessStartInfo
    $info.FileName=$gh
    $info.Arguments="api $api/artifacts/$id/zip"
    $info.UseShellExecute=$false
    $info.RedirectStandardOutput=$true
    $p=[Diagnostics.Process]::Start($info)
    $stream=[IO.File]::Create($zip)
    try {$p.StandardOutput.BaseStream.CopyTo($stream)} finally {$stream.Dispose()}
    $p.WaitForExit()
    if($p.ExitCode -ne 0){throw 'Stiahnutie balika zlyhalo.'}
    $sha=[Security.Cryptography.SHA256]::Create()
    $read=[IO.File]::OpenRead($zip)
    try {$digest='sha256:'+([BitConverter]::ToString($sha.ComputeHash($read))).Replace('-','').ToLowerInvariant()}
    finally {$read.Dispose();$sha.Dispose()}
    if($digest -ne $found.digest){throw 'Kontrola SHA256 zlyhala.'}
    $folder=Join-Path $tmp 'app'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$folder)
    $dest=Join-Path $root "$id"
    if(!(Test-Path -LiteralPath $dest)){[IO.Directory]::Move($folder,$dest)}
    Launch $dest
    [IO.File]::WriteAllText((Join-Path $dest 'ready.txt'),"$id")
} catch {
    Write-Warning $_.Exception.Message
    if(!$old){exit 1}
    Write-Host 'Spustam poslednu lokalnu verziu.'
    Launch $old.FullName
} finally {
    if($tmp -and (Test-Path -LiteralPath $tmp)){Remove-Item -LiteralPath $tmp -Force -Recurse -ErrorAction SilentlyContinue}
}
exit 0
