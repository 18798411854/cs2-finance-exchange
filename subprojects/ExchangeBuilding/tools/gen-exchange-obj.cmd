@echo off
setlocal

REM Generate the trading-centre mesh (.obj + .mtl) for the future Unity import.
REM Not part of the product build; run it by hand. Keep this file ASCII-only.
REM
REM Usage: tools\gen-exchange-obj.cmd [cells]   cells = 6..8 (default 8)

set CELLS=%1
if "%CELLS%"=="" set CELLS=8

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0gen-exchange-obj.ps1" -Cells %CELLS%
exit /b %errorlevel%