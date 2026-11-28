@echo off
setlocal

set "DOTNET=dotnet"
if exist "%~dp0.tools\dotnet\dotnet.exe" set "DOTNET=%~dp0.tools\dotnet\dotnet.exe"

if /i "%DOTNET%"=="dotnet" (
  where dotnet >nul 2>nul
  if errorlevel 1 (
    echo .NET SDK was not found. Install the .NET SDK required by the Cities: Skylines II modding toolchain.
    exit /b 1
  )
)

set "DOTNET_CLI_HOME=%~dp0.tools\dotnet-home"
set "NUGET_PACKAGES=%~dp0.tools\nuget"
set "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"

"%DOTNET%" build "%~dp0FinanceExchange.Mod.csproj" -c Release
exit /b %errorlevel%
