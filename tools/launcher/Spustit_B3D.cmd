@echo off
setlocal
powershell.exe -NoLogo -NoProfile -File "%~dp0Start_B3D.ps1" %*
if errorlevel 1 (
  pause
  exit /b 1
)
