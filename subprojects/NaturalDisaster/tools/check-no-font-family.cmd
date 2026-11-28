@echo off
setlocal

REM Guard: the built CSS must not declare font-family (cohtml would pick a
REM non-CJK font and render every Chinese label as tofu boxes).
REM Keep this file ASCII-only.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0check-no-font-family.ps1"
exit /b %errorlevel%
