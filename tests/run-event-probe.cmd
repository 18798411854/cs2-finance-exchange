@echo off
setlocal

REM Event-effectiveness probe (docs/MARKET-EVENT-EXPANSION.md step 3).
REM Verifies EVERY catalog event on its own (price / citizens / flows / volume /
REM index / recovery / no-duplicate), so a single unrelated red test cannot hide it.
REM
REM   run-event-probe.cmd           -> assertions (exit code 1 if any event is ineffective)
REM   run-event-probe.cmd report    -> print the measurement table only (parameter tuning)
REM
REM Keep this file ASCII-only.

set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PS%" set "PS=powershell.exe"

"%PS%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0run-event-probe.ps1" %1
exit /b %errorlevel%
