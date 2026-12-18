@echo off
setlocal EnableExtensions
echo B3D SmartPrint Studio - vyvojovy prototyp
echo Stahujem aktualnu verziu z GitHubu, prosim cakajte...

powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference = 'Stop'; $dir = Join-Path $env:LOCALAPPDATA 'B3D SmartPrint Studio'; $exe = Join-Path $dir 'B3D.SmartPrint.exe'; $tmp = Join-Path $dir 'B3D.SmartPrint.download'; try { New-Item -ItemType Directory -Force -Path $dir | Out-Null; Invoke-WebRequest -UseBasicParsing -Uri ('https://github.com/B3dsk/b3d_smart_print_studio/releases/download/dev/B3D.SmartPrint.exe?v=' + [DateTime]::UtcNow.Ticks) -OutFile $tmp; if ((Get-Item $tmp).Length -lt 1MB) { throw 'Stiahnuty subor je prilis maly.' }; Move-Item -Force -Path $tmp -Destination $exe; Start-Process -FilePath $exe -WorkingDirectory $dir } catch { Write-Host ('Nepodarilo sa aktualizovat alebo spustit aplikaciu: ' + $_.Exception.Message); Write-Host 'Skontrolujte internet, vydanie na GitHube a zatvorte beziacu aplikaciu.'; Remove-Item -Force -ErrorAction SilentlyContinue $tmp; exit 1 }"
if errorlevel 1 (
  echo.
  pause
  exit /b 1
)
exit /b 0
