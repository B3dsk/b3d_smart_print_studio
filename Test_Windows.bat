@echo off
setlocal EnableExtensions
cd /d "%~dp0"
dotnet restore "B3D.SmartPrint.SelfTest\B3D.SmartPrint.SelfTest.csproj"
if errorlevel 1 goto fail
dotnet run --project "B3D.SmartPrint.SelfTest\B3D.SmartPrint.SelfTest.csproj" -c Release --no-restore
if errorlevel 1 goto fail
echo SELF TEST: SUCCESS
pause
exit /b 0
:fail
echo SELF TEST: FAILED
pause
exit /b 1
