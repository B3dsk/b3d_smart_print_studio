@echo off
setlocal EnableExtensions
cd /d "%~dp0"
call "%~dp0Build_Windows.bat"
if errorlevel 1 goto fail
dotnet publish "B3D.SmartPrint\B3D.SmartPrint.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "publish-win-x64"
if errorlevel 1 goto fail
echo PUBLISH: SUCCESS
pause
exit /b 0
:fail
echo PUBLISH: FAILED
pause
exit /b 1
