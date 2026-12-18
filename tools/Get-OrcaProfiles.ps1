param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$revision = '74449c731fb5ebcbb13dd950aa2016feef83a76c'
$target = [IO.Path]::GetFullPath($Destination)
if (Test-Path (Join-Path $target $revision)) { return }
if (Test-Path $target) { throw "Cieľ už existuje: $target" }
$temp = Join-Path ([IO.Path]::GetDirectoryName($target)) ([guid]::NewGuid().ToString('N'))
New-Item $temp -ItemType Directory -Force | Out-Null
try {
    $archive = Join-Path $temp 'source.tar.gz'
    Invoke-WebRequest "https://codeload.github.com/OrcaSlicer/OrcaSlicer/tar.gz/$revision" -OutFile $archive
    $source = "OrcaSlicer-$revision"
    tar -xf $archive -C $temp "$source/resources/profiles" "$source/LICENSE.txt"
    if ($LASTEXITCODE -ne 0) { throw 'Rozbalenie profilov zlyhalo.' }
    $profiles = Join-Path $temp "$source/resources/profiles"
    # Preserve vendor manifests, parent presets and G-code templates at their upstream paths.
    Get-ChildItem $profiles -File -Recurse | Where-Object Extension -ne '.json' | Remove-Item
    Copy-Item (Join-Path $temp "$source/LICENSE.txt") $profiles
    if (!(Test-Path (Join-Path $profiles 'BBL/machine/Bambu Lab P1S 0.4 nozzle.json'))) { throw 'Neúplný katalóg.' }
    New-Item (Join-Path $profiles $revision) -ItemType File | Out-Null
    [IO.Directory]::Move($profiles, $target)
} finally {
    Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
}
