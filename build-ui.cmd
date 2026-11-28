@echo off
setlocal

set "NPM=npm"
if exist "%~dp0.tools\node\npm.cmd" (
  set "NPM=%~dp0.tools\node\npm.cmd"
  set "PATH=%~dp0.tools\node;%PATH%"
  set "npm_config_cache=%~dp0.tools\npm-cache"
) else (
  where npm >nul 2>nul
  if errorlevel 1 (
    echo Node.js and npm were not found. Install Node.js 18 or newer.
    exit /b 1
  )
)

pushd "%~dp0ui"
if not exist "node_modules" call "%NPM%" install
if errorlevel 1 (
  popd
  exit /b 1
)

call "%NPM%" run build
set BUILD_RESULT=%errorlevel%
popd
exit /b %BUILD_RESULT%
