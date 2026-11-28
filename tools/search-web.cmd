@echo off
set "QUERY=%*"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0search-web.ps1" -Query "%QUERY%"
