@echo off
setlocal

REM One-shot pipeline: obj -> Unity prefab -> CS2 asset pack (ModPostProcessor).
REM Preconditions: Unity 2022.3.62f2 installed AND activated, build-csharp.cmd already run.
REM Keep this file ASCII-only.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-unity-asset.ps1" %*
exit /b %errorlevel%