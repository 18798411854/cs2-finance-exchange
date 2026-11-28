@echo off
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0generate-building-asset.ps1" -OutputDirectory "%~dp0..\asset-project\Assets\FinanceExchange"
