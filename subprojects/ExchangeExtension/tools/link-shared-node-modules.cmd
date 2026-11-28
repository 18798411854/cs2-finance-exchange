@echo off
setlocal

REM Create a directory junction so this sub-project shares the main project's
REM dependency tree instead of downloading its own copy (no admin rights needed).
REM Keep this file ASCII-only.
REM
REM Note: "mklink /J" can fail depending on how cmd is invoked, so the junction
REM is created through PowerShell's New-Item -ItemType Junction instead.
for %%I in ("%~dp0..\..\..") do set "ROOT=%%~fI"

set "SHARED=%ROOT%\ui\node_modules"
set "LINK=%~dp0..\ui\node_modules"

if not exist "%SHARED%" (
  echo Shared node_modules was not found at "%SHARED%".
  echo Build the main project UI once so that its node_modules exists.
  exit /b 1
)

if exist "%LINK%" (
  echo Already linked: %LINK%
  exit /b 0
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "New-Item -ItemType Junction -Path '%LINK%' -Target '%SHARED%' | Out-Null"
if errorlevel 1 (
  echo Failed to create the junction.
  exit /b 1
)

echo Linked %LINK% -^> %SHARED%
exit /b 0
