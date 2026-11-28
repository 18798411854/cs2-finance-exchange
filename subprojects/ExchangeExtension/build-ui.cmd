@echo off
setlocal

REM Reuse the portable Node.js from the repository root; dependencies are
REM reached through the node_modules junction inside this ui folder.
REM Keep this file ASCII-only (see build-csharp.cmd for why).
for %%I in ("%~dp0..\..") do set "ROOT=%%~fI"

set "NODE=%ROOT%\.tools\node\node.exe"
set "WEBPACK=%~dp0ui\node_modules\webpack-cli\bin\cli.js"

if not exist "%NODE%" (
  echo Bundled Node.js was not found at "%NODE%".
  exit /b 1
)

if not exist "%~dp0ui\node_modules" (
  echo Shared node_modules link is missing.
  echo Run tools\link-shared-node-modules.cmd once, then build again.
  exit /b 1
)

set "PATH=%ROOT%\.tools\node;%PATH%"
set "npm_config_cache=%ROOT%\.tools\npm-cache"

pushd "%~dp0ui"
"%NODE%" "%WEBPACK%" --config "%~dp0ui\webpack.config.js"
set "BUILD_RESULT=%errorlevel%"
popd
exit /b %BUILD_RESULT%
