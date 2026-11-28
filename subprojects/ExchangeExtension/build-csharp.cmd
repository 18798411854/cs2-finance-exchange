@echo off
setlocal

REM Reuse the portable .NET SDK from the repository root (no extra download).
REM NOTE: keep this file ASCII-only. Non-ASCII comments make cmd.exe mis-parse
REM the script under an OEM code page (it can even split a quoted line in half).
for %%I in ("%~dp0..\..") do set "ROOT=%%~fI"

set "DOTNET=dotnet"
if exist "%ROOT%\.tools\dotnet\dotnet.exe" set "DOTNET=%ROOT%\.tools\dotnet\dotnet.exe"

if /i "%DOTNET%"=="dotnet" (
  where dotnet >nul 2>nul
  if errorlevel 1 (
    echo .NET SDK was not found. Install the .NET SDK required by the Cities: Skylines II modding toolchain.
    exit /b 1
  )
)

set "DOTNET_CLI_HOME=%ROOT%\.tools\dotnet-home"
set "NUGET_PACKAGES=%ROOT%\.tools\nuget"
set "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"

"%DOTNET%" build "%~dp0ExchangeExtension.Mod.csproj" -c Release
exit /b %errorlevel%
