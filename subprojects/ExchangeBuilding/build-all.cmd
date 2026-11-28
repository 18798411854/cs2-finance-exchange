@echo off
setlocal

call "%~dp0build-csharp.cmd"
if errorlevel 1 exit /b 1

call "%~dp0build-ui.cmd"
if errorlevel 1 exit /b 1

echo Built to subprojects\ExchangeBuilding\dist\ExchangeBuilding
exit /b 0
