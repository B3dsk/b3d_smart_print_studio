@echo off
setlocal EnableExtensions
cd /d "%~dp0"
echo VO VYVOJI - NEFUNKCNY A NEDOKONCENY PROTOTYP.
echo Len na vyvoj. Build ani test nepotvrdzuju pouzitelnost na tlac.

set "LOGDIR=%~dp0runtime\logs"
if not exist "%LOGDIR%" mkdir "%LOGDIR%" >nul 2>&1
set "LOG=%LOGDIR%\launcher.log"

echo [%date% %time%] B3D SmartPrint Studio - VO VYVOJI - NEFUNKCNY PROTOTYP >> "%LOG%"

rem 1) Prefer published self-contained build.
if exist "%~dp0publish-win-x64\B3D.SmartPrint.exe" (
  echo Launching published build... >> "%LOG%"
  start "B3D SmartPrint Studio" "%~dp0publish-win-x64\B3D.SmartPrint.exe"
  exit /b 0
)

rem 2) Prefer an already compiled Release build.
if exist "%~dp0B3D.SmartPrint\bin\Release\net8.0-windows\B3D.SmartPrint.exe" (
  echo Launching Release build... >> "%LOG%"
  start "B3D SmartPrint Studio" "%~dp0B3D.SmartPrint\bin\Release\net8.0-windows\B3D.SmartPrint.exe"
  exit /b 0
)

rem 3) Development fallback: build and run with installed .NET SDK.
where dotnet >nul 2>&1
if errorlevel 1 goto missing_dotnet

echo No compiled executable found. Building application... 
dotnet restore "%~dp0B3D.SmartPrint\B3D.SmartPrint.csproj" >> "%LOG%" 2>&1
if errorlevel 1 goto build_failed

dotnet build "%~dp0B3D.SmartPrint\B3D.SmartPrint.csproj" -c Release --no-restore >> "%LOG%" 2>&1
if errorlevel 1 goto build_failed

if exist "%~dp0B3D.SmartPrint\bin\Release\net8.0-windows\B3D.SmartPrint.exe" (
  start "B3D SmartPrint Studio" "%~dp0B3D.SmartPrint\bin\Release\net8.0-windows\B3D.SmartPrint.exe"
  exit /b 0
)

goto build_failed

:missing_dotnet
echo.
echo B3D SmartPrint Studio sa neda spustit.
echo Nie je dostupny skompilovany EXE ani .NET SDK.
echo.
echo Pre vyvoj nainstaluj .NET SDK 9.x alebo pouzi publikovany self-contained build.
echo Detaily: "%LOG%"
pause
exit /b 2

:build_failed
echo.
echo B3D SmartPrint Studio sa nepodarilo zostavit.
echo Detaily su v: "%LOG%"
echo Pre uplny test spusti Build_Windows.bat.
pause
exit /b 1
