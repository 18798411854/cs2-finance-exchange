@echo off
setlocal

REM Renders the built panel offline for every tab against a range of snapshot
REM shapes. It runs in seconds and catches render-time defects without a game
REM restart. It canNOT catch cohtml-specific DOM behaviour (that is how the
REM native <select> crash slipped through), so it complements verify-in-game.
REM Keep this file ASCII-only.

REM This script lives in <sub>\tools\, so three levels up reach the repository root.
for %%I in ("%~dp0..\..\..") do set "ROOT=%%~fI"

set "NODE=%ROOT%\.tools\node\node.exe"
if not exist "%NODE%" (
  echo Bundled Node.js was not found at "%NODE%".
  exit /b 1
)

set "NODE_PATH=%ROOT%\ui\node_modules"

"%NODE%" "%~dp0panel-repro.cjs" "%~dp0..\dist\ExchangeExtension\ExchangeExtension.mjs"
exit /b %errorlevel%
