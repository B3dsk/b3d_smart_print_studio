@echo off
setlocal EnableExtensions
cd /d "%~dp0"
echo B3D SmartPrint Studio DEV - bez overenia na fyzickej tlaciarni.
echo Len na vyvoj. Build ani test nepotvrdzuju pouzitelnost na tlac.
if not exist "runtime\logs" mkdir "runtime\logs"
set "LOG=%~dp0runtime\logs\last_build.log"
set "SUCCESS=0"
echo B3D SmartPrint Studio - Build + Test
where dotnet >nul 2>&1
if errorlevel 1 (echo ERROR: dotnet SDK missing. & goto fail)
dotnet --version
if errorlevel 1 goto fail
echo ===== Restoring entire solution (application AND self-test) =====
dotnet restore "B3D.SmartPrint.sln" --force
if errorlevel 1 goto fail
echo ===== Building entire solution =====
dotnet build "B3D.SmartPrint.sln" -c Release --no-restore
if errorlevel 1 goto fail
echo ===== Running self-test =====
dotnet run --project "B3D.SmartPrint.SelfTest\B3D.SmartPrint.SelfTest.csproj" -c Release --no-restore
if errorlevel 1 goto fail
set "SUCCESS=1"
echo BUILD AND TEST: SUCCESS
pause
exit /b 0
:fail
echo BUILD OR TEST FAILED. Copy complete terminal output.
echo For dedicated test command use Test_Windows.bat
pause
exit /b 1
