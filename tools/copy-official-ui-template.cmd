@echo off
setlocal

set "TEMPLATE=D:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\npx-create-csii-ui-mod\template"

if not exist "%TEMPLATE%\types\api.d.ts" (
  echo Official UI template was not found at "%TEMPLATE%".
  exit /b 1
)

robocopy "%TEMPLATE%\types" "%~dp0..\ui\types" /E /NFL /NDL /NJH /NJS /NP
if errorlevel 8 exit /b %errorlevel%

if not exist "%~dp0..\ui\tools" mkdir "%~dp0..\ui\tools"
copy /Y "%TEMPLATE%\tools\css-presence.js" "%~dp0..\ui\tools\css-presence.js" >nul
exit /b 0
