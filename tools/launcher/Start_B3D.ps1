[CmdletBinding()]
param([switch]$Offline)
$ErrorActionPreference='Stop'
$root=Join-Path $env:LOCALAPPDATA 'B3D\SmartPrintLauncher'
$repo='B3dsk/b3d_smart_print_studio'
$asset='B3D-win-x64.zip'
New-Item -ItemType Directory -Force -Path $root | Out-Null
$mutex=New-Object Threading.Mutex($false,'Local\B3DReleaseLauncher')
$locked=$false
function Run-Gh([string[]]$a) {
    $out=& $script:gh @a
    if($LASTEXITCODE -ne 0){throw 'GitHub command failed.'}
    return $out
}
try {
    try{$locked=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$locked=$true}
    if(-not $locked){throw 'Spustac uz pracuje.'}
    if(Get-Process -Name B3D.SmartPrint -ErrorAction SilentlyContinue){throw 'Najprv zavri B3D.'}
    $last=Join-Path $root 'last-success.txt'
    if($Offline){
        $tag=(Get-Content -LiteralPath $last -Raw).Trim()
        Write-Host 'OFFLINE: aktualnost sa neoveruje.'
    }else{
        $cmd=Get-Command gh.exe -ErrorAction SilentlyContinue
        if(-not $cmd){throw 'Nainstaluj oficialny GitHub CLI: https://cli.github.com/ (jednorazovo).'}
        $script:gh=$cmd.Source
        & $script:gh auth status --hostname github.com 2>$null
        if($LASTEXITCODE -ne 0){Run-Gh @('auth','login','--hostname','github.com','--web','--git-protocol','https')}
        $tag=(Run-Gh @('release','view','--repo',$repo,'--json','tagName','--jq','.tagName') | Out-String).Trim()
    }
    if($tag -notmatch '^b3d-build-[0-9]+-[0-9]+$'){throw 'Neplatna alebo nedostupna verzia B3D.'}
    $folder=Join-Path $root $tag
    $exe=Join-Path $folder 'app\B3D.SmartPrint.exe'
    $zip=Join-Path $folder $asset
    $checksum=Join-Path $folder ($asset+'.sha256')
    function Test-Package {
        if(!(Test-Path -LiteralPath $zip) -or !(Test-Path -LiteralPath $checksum)){return $false}
        $expected=(Get-Content -LiteralPath $checksum -Raw).Trim()
        return ($expected -match '^[a-fA-F0-9]{64}$' -and (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -eq $expected)
    }
    if(!$Offline){
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
        Run-Gh @('release','download',$tag,'--repo',$repo,'--pattern',($asset+'.sha256'),'--dir',$folder,'--clobber')
        if(!(Test-Package)){Run-Gh @('release','download',$tag,'--repo',$repo,'--pattern',$asset,'--dir',$folder,'--clobber')}
    }
    if(!(Test-Package)){throw 'Kontrolny SHA256 balika nesuhlasi.'}
    # Re-extract the verified archive every launch; never execute modified cached binaries.
    $stage=Join-Path $folder ('stage-'+[guid]::NewGuid().ToString('N'))
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive=[IO.Compression.ZipFile]::OpenRead($zip)
    try{
        $base=[IO.Path]::GetFullPath($stage)+[IO.Path]::DirectorySeparatorChar
        $total=[long]0
        foreach($entry in $archive.Entries){
            $target=[IO.Path]::GetFullPath((Join-Path $stage $entry.FullName))
            $total+=$entry.Length
            if(!$target.StartsWith($base,[StringComparison]::OrdinalIgnoreCase) -or $entry.FullName.Contains(':') -or (($entry.ExternalAttributes -shr 16) -band 61440) -eq 40960 -or $total -gt 2147483648){throw 'Neplatny archiv.'}
        }
        [IO.Compression.ZipFile]::ExtractToDirectory($zip,$stage)
    }finally{$archive.Dispose()}
    if(!(Test-Path -LiteralPath (Join-Path $stage 'B3D.SmartPrint.exe'))){throw 'V baliku chyba EXE.'}
    $app=Join-Path $folder 'app'
    if(Test-Path -LiteralPath $app){Remove-Item -LiteralPath $app -Recurse -Force}
    Move-Item -LiteralPath $stage -Destination $app
    Start-Process -FilePath $exe -WorkingDirectory $app
    Set-Content -LiteralPath $last -Value $tag
    Write-Host "Spustene: $tag"
}catch{Write-Host $_.Exception.Message -ForegroundColor Red;exit 1}
finally{if($locked){$mutex.ReleaseMutex()};$mutex.Dispose()}
