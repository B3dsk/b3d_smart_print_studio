@echo off
setlocal EnableExtensions
cd /d "%~dp0"
echo VO VYVOJI - NEFUNKCNY A NEDOKONCENY PROTOTYP.
echo Len na vyvoj. Build ani test nepotvrdzuju pouzitelnost na tlac.
call "%~dp0Build_Windows.bat"
if errorlevel 1 goto fail
dotnet publish "B3D.SmartPrint\B3D.SmartPrint.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "publish-win-x64"
if errorlevel 1 goto fail
powershell.exe -NoProfile -File "%~dp0tools\Get-OrcaProfiles.ps1" -Destination "%~dp0publish-win-x64\OrcaProfiles"
if errorlevel 1 goto fail
copy /Y "%~dp0STAV_PROJEKTU.md" "%~dp0publish-win-x64\STAV_PROJEKTU.md" >nul
if errorlevel 1 goto fail
> "%~dp0publish-win-x64\PRECITAJ_MA_VYVOJ.txt" echo VO VYVOJI - NEFUNKCNY A NEDOKONCENY PROTOTYP. Len na vyvoj, nie na pripravu tlace.
echo PUBLISH: SUCCESS - DEV PROTOTYPE ONLY
pause
exit /b 0
:fail
echo PUBLISH: FAILED
pause
exit /b 1
