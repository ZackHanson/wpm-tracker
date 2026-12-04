@echo off
setlocal
set "EXE=%~dp0src\WpmTracker.App\bin\Release\net9.0-windows\WpmTracker.exe"
if not exist "%EXE%" (
    echo Building WPM Tracker...
    dotnet build "%~dp0WpmTracker.sln" -c Release
    if errorlevel 1 exit /b 1
)
start "" "%EXE%"
