@echo off
setlocal

call "%~dp0build-csharp.cmd"
if errorlevel 1 exit /b 1

call "%~dp0build-ui.cmd"
if errorlevel 1 exit /b 1

call "%~dp0build-citizen.cmd"
if errorlevel 1 exit /b 1

call "%~dp0build-citizen-ui.cmd"
if errorlevel 1 exit /b 1

REM Contract guard (contract 19 v2.6): fail the build when the snapshot writer
REM forgets to emit a field that the expected list declares.
call "%~dp0tools\verify-snapshot.cmd"
if errorlevel 1 exit /b 1

echo Built to dist\FinanceExchange
echo Built to dist\CitizenFinance
exit /b 0
