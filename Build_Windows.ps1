$ErrorActionPreference = 'Stop'
Write-Host 'VO VYVOJI - NEFUNKCNY A NEDOKONCENY PROTOTYP. Len na vyvoj.'
Set-Location -LiteralPath $PSScriptRoot
$logDirectory = Join-Path $PSScriptRoot 'runtime\logs'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$logPath = Join-Path $logDirectory 'last_build.log'
Set-Content -LiteralPath $logPath -Value ('B3D build started: ' + (Get-Date -Format o)) -Encoding UTF8
function Invoke-DotnetStep {
    param([string[]]$CommandArguments)
    ('> dotnet ' + ($CommandArguments -join ' ')) | Tee-Object -FilePath $logPath -Append
    & dotnet @CommandArguments 2>&1 | Tee-Object -FilePath $logPath -Append
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed with exit code $LASTEXITCODE" }
}
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK missing.' }
    Invoke-DotnetStep -CommandArguments @('--version')
    Invoke-DotnetStep -CommandArguments @('restore', 'B3D.SmartPrint.sln', '--force')
    Invoke-DotnetStep -CommandArguments @('build', 'B3D.SmartPrint.sln', '-c', 'Release', '--no-restore')
    Invoke-DotnetStep -CommandArguments @('run', '--project', 'B3D.SmartPrint.SelfTest\B3D.SmartPrint.SelfTest.csproj', '-c', 'Release', '--no-build', '--no-restore')
    'BUILD AND TEST: SUCCESS' | Tee-Object -FilePath $logPath -Append
    exit 0
} catch {
    ('BUILD OR TEST FAILED: ' + $_.Exception.Message) | Tee-Object -FilePath $logPath -Append
    Write-Host ('Log: ' + $logPath)
    exit 1
}
