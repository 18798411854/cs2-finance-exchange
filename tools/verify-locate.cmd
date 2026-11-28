@echo off
REM Locate self-check: reads the [定位] lines from ExchangeExtension.Mod.log
powershell -ExecutionPolicy Bypass -NoProfile -File "%~dp0verify-locate.ps1" %*
exit /b %errorlevel%
