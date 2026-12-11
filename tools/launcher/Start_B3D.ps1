[CmdletBinding()]
param([switch]$Offline)
$ErrorActionPreference='Stop'
Write-Host 'VO VYVOJI - NEFUNKCNY A NEDOKONCENY PROTOTYP. Len na vyvoj, nie na pripravu tlace.' -ForegroundColor Yellow
$root=Join-Path $env:LOCALAPPDATA 'B3D\SmartPrintLauncher'
$repo='B3dsk/b3d_smart_print_studio'
$asset='B3D-win-x64.zip'
New-Item -ItemType Directory -Force -Path $root | Out-Null
$mutex=New-Object Threading.Mutex($false,'Local\B3DReleaseLauncher')
$locked=$false
$CacheRoot=$root
Add-Type -AssemblyName System.Net.Http
Add-Type -AssemblyName System.IO.Compression
function Assert-NoLinks([string]$path){
    $current=$path
    while($current){
        if(Test-Path -LiteralPath $current){if(([IO.File]::GetAttributes($current) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Priečinok spúšťača obsahuje presmerovanie. Spustenie sa zastavilo.'}}
        $current=[IO.Path]::GetDirectoryName($current)
    }
}
Assert-NoLinks $CacheRoot
function Assert-Url([uri]$uri){
    if($uri.Scheme -ne 'https' -or -not $uri.IsDefaultPort -or $uri.UserInfo -or $uri.Fragment){throw 'Aktualizačná adresa nie je povolená.'}
}
function Receive-File([string]$address,[string]$destination,[long]$limit){
    $first=[uri]$address;Assert-Url $first;$uri=$first
    $handler=New-Object Net.Http.HttpClientHandler;$handler.AllowAutoRedirect=$false
    $client=New-Object Net.Http.HttpClient($handler)
    $client.DefaultRequestHeaders.UserAgent.ParseAdd('PCSC-OwnerLauncher/1.0')
    $client.DefaultRequestHeaders.CacheControl=New-Object Net.Http.Headers.CacheControlHeaderValue
    $client.DefaultRequestHeaders.CacheControl.NoCache=$true
    $deadline=New-Object Threading.CancellationTokenSource;$deadline.CancelAfter([TimeSpan]::FromMinutes(10))
    $response=$null;$input=$null;$output=$null
    try{
        for($hop=0;$hop -le 4;$hop++){
            $response=$client.GetAsync($uri,[Net.Http.HttpCompletionOption]::ResponseHeadersRead,$deadline.Token).GetAwaiter().GetResult()
            $status=[int]$response.StatusCode
            if($status -in @(301,302,303,307,308)){
                $location=$response.Headers.Location
                if($null -eq $location){throw 'Chýba cieľ presmerovania.'}
                $next=New-Object Uri($uri,$location);Assert-Url $next
                $cdn=($first.Host -eq 'github.com' -and $next.Host -in @('release-assets.githubusercontent.com','objects.githubusercontent.com'))
                if($next.Host -ne $first.Host -and -not $cdn){throw 'Aktualizácia sa presmerovala na nepovolený server.'}
                $response.Dispose();$response=$null;$uri=$next;continue
            }
            $response.EnsureSuccessStatusCode()|Out-Null
            break
        }
        if($null -eq $response -or [int]$response.StatusCode -ge 300){throw 'Príliš veľa presmerovaní.'}
        if($null -ne $response.Content.Headers.ContentLength -and $response.Content.Headers.ContentLength -gt $limit){throw 'Balík prekročil povolenú veľkosť.'}
        $input=$response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
        $output=New-Object IO.FileStream($destination,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        $buffer=New-Object byte[] 81920;$total=[long]0
        while(($read=$input.ReadAsync($buffer,0,$buffer.Length,$deadline.Token).GetAwaiter().GetResult()) -gt 0){
            $total+=$read;if($total -gt $limit){throw 'Prenos prekročil povolenú veľkosť.'}
            $output.Write($buffer,0,$read)
        }
    }finally{
        if($null -ne $output){$output.Dispose()};if($null -ne $input){$input.Dispose()};if($null -ne $response){$response.Dispose()}
        $deadline.Dispose();$client.Dispose();$handler.Dispose()
    }
}
function Open-Zip([string]$file){
    $stream=[IO.File]::OpenRead($file)
    try{return (New-Object IO.Compression.ZipArchive($stream,[IO.Compression.ZipArchiveMode]::Read,$false))}catch{$stream.Dispose();throw}
}
function Ensure-GitHubCli {
    if($script:GitHubCli){return}
    $toolRoot=Join-Path $CacheRoot 'github-cli-2.106.1';Assert-NoLinks $toolRoot
    [IO.Directory]::CreateDirectory($toolRoot)|Out-Null
    $archive=Join-Path $toolRoot 'gh.zip'
    $expected='13a7ffb0aee8d0a172a6749916dd6d7b6b5013d4c3b08ef0533c6be769f61425'
    if(-not (Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected){
        Write-Host 'Pripravujem oficialny GitHub CLI pre pristup k sukromnemu vydaniu...'
        $download=Join-Path $toolRoot ([guid]::NewGuid().ToString('N')+'.tmp')
        try{
            Receive-File 'https://github.com/cli/cli/releases/download/v2.106.1/gh_2.106.1_windows_amd64.zip' $download 104857600
            if((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $expected){throw 'Kontrolny odtlacok GitHub CLI nesuhlasi.'}
            Move-Item -LiteralPath $download -Destination $archive -Force
        }finally{if(Test-Path -LiteralPath $download){Remove-Item -LiteralPath $download -Force}}
    }
    # Kontrolujeme aj rozbaleny EXE pri kazdom spusteni, nie iba ZIP v cache.
    $exe=Join-Path $toolRoot 'gh.exe';Assert-NoLinks $exe
    $zip=Open-Zip $archive
    try{
        $entry=@($zip.Entries|Where-Object {$_.FullName -eq 'bin/gh.exe'})
        if($entry.Count -ne 1){throw 'GitHub CLI archiv nema ocakavany obsah.'}
        $stream=$entry[0].Open();$hash=[Security.Cryptography.SHA256]::Create()
        try{$digest=[BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose();$hash.Dispose()}
        if(-not (Test-Path -LiteralPath $exe) -or (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash -ne $digest){
            $stream=$entry[0].Open();$output=[IO.File]::Create($exe)
            try{$stream.CopyTo($output)}finally{$output.Dispose();$stream.Dispose()}
            if((Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash -ne $digest){throw 'GitHub CLI sa nepodarilo overit.'}
        }
    }finally{$zip.Dispose()}
    $script:GitHubCli=$exe
}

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
        Assert-NoLinks $root
        Ensure-GitHubCli
        $script:gh=$script:GitHubCli
        & $script:gh auth status --hostname github.com 2>$null
        if($LASTEXITCODE -ne 0){Write-Host 'Prihlasenie do GitHubu (jednorazovo).'; Run-Gh @('auth','login','--hostname','github.com','--web','--git-protocol','https')}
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
