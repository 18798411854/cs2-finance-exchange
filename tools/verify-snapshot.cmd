@echo off
setlocal

REM Static check of the main mod snapshot contract: compares the keys the writer
REM actually emits with the expected list, so "added a field but forgot the JSON"
REM fails the build instead of silently reaching the UI.
REM Keep this file ASCII-only.

set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PS%" set "PS=powershell.exe"

"%PS%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0verify-snapshot.ps1"
exit /b %errorlevel%
