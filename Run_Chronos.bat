@echo off
setlocal
cd /d "%~dp0"
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
where dotnet >nul 2>nul
if errorlevel 1 (
  echo .NET 10 SDK is required. Download it from https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)

call :StopChronos
if errorlevel 1 exit /b 1

echo Building Chronos...
dotnet build Chronos.csproj -c Release -nologo -v q
if errorlevel 1 (
  echo.
  echo BUILD FAILED.
  pause
  exit /b 1
)
set "EXE=%~dp0bin\Release\net10.0-windows\win-x64\Chronos.exe"
if not exist "%EXE%" (
  echo Could not find "%EXE%"
  pause
  exit /b 1
)
echo Starting Chronos - look for the monitor icon in the system tray.
start "" "%EXE%"
exit /b 0

:StopChronos
rem Closes a running Chronos cleanly (normal colours are restored) so its EXE is not locked.
tasklist /FI "IMAGENAME eq Chronos.exe" 2>nul | find /I "Chronos.exe" >nul
if errorlevel 1 exit /b 0
echo Closing the running Chronos...
powershell -NoProfile -Command "try { [System.Threading.EventWaitHandle]::OpenExisting('Chronos.ExitSignal').Set() | Out-Null } catch { }"
set /a WAITED=0
:WaitLoop
timeout /t 1 /nobreak >nul
tasklist /FI "IMAGENAME eq Chronos.exe" 2>nul | find /I "Chronos.exe" >nul
if errorlevel 1 exit /b 0
set /a WAITED+=1
if %WAITED% lss 5 goto WaitLoop
echo.
echo Chronos is still running. Exit it from its tray icon, then press any key.
pause >nul
tasklist /FI "IMAGENAME eq Chronos.exe" 2>nul | find /I "Chronos.exe" >nul
if errorlevel 1 exit /b 0
echo Chronos is still running - build cancelled.
pause
exit /b 1
