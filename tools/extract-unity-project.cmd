@echo off
setlocal

set "ZIP=D:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\UnityModsProject.zip"
if not exist "%ZIP%" (
  echo Unity mod project template was not found.
  exit /b 1
)

tar -xf "%ZIP%" -C "%~dp0..\asset-project"
exit /b %errorlevel%
