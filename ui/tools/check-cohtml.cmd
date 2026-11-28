@echo off
setlocal

rem cohtml compliance check for the root ui product (built artifacts).
rem The subproject checker only scans its own folder, so this covers the main mod UI.
rem Keep this file ASCII-only.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0check-cohtml.ps1" %*
exit /b %errorlevel%
