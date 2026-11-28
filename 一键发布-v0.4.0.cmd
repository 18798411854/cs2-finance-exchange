@echo off
chcp 65001 >nul
title 天际线金融交易所 v0.4.0 发布助手
setlocal enabledelayedexpansion

set "ROOT=%~dp0"
set "PKG=%ROOT%release\v0.4.0"
set "ZIP=%ROOT%release\FinanceExchange-v0.4.0.zip"
set "NOTES=%ROOT%release\v0.4.0\更新说明-v0.4.0.txt"

echo ============================================================
echo   天际线金融交易所  v0.4.0  发布助手
echo ============================================================
echo.

if not exist "%PKG%" (
  echo [错误] 找不到发布包目录: %PKG%
  pause & exit /b 1
)
if not exist "%NOTES%" (
  echo [错误] 找不到发布说明: %NOTES%
  pause & exit /b 1
)

echo 本次要发布的 4 个模组（版本均为 0.4.0）:
echo.
echo    1) FinanceExchange      页面 162563
echo    2) CitizenFinance       页面 162565
echo    3) ExchangeExtension    页面 162566
echo    4) NaturalDisaster      页面 163672
echo.
echo 发布包: %ZIP%
echo 内容目录: %PKG%
echo.

echo ------------------------------------------------------------
echo   第 1 步：把「更新说明 v0.4.0」复制到剪贴板
echo ------------------------------------------------------------
type "%NOTES%" | clip
if errorlevel 1 (
  echo   [警告] 复制剪贴板失败，请手动打开该文件复制:
  echo          %NOTES%
) else (
  echo   完成 —— 更新说明已在剪贴板，填 Release notes 时直接 Ctrl+V
)
echo.

echo ------------------------------------------------------------
echo   第 2 步：打开发布包目录（上传时从这里选文件）
echo ------------------------------------------------------------
start "" "%PKG%"
echo   已打开: %PKG%
echo.

echo ------------------------------------------------------------
echo   第 3 步：按回车打开 4 个模组的 Paradox 编辑页面
echo            （依次在新标签页打开，逐个 Upload new version）
echo ------------------------------------------------------------
pause >nul
start "" "https://mods.paradoxplaza.com/mods/162563/edit"
timeout /t 2 >nul
start "" "https://mods.paradoxplaza.com/mods/162565/edit"
timeout /t 2 >nul
start "" "https://mods.paradoxplaza.com/mods/162566/edit"
timeout /t 2 >nul
start "" "https://mods.paradoxplaza.com/mods/163672/edit"

echo.
echo   浏览器已打开 4 个页面。
echo.
echo ------------------------------------------------------------
echo   每个页面要做的 4 个动作（4 个模组一样）
echo ------------------------------------------------------------
echo.
echo     1. 点 "Upload new version"（或 "New version"）
echo     2. 版本号填:  0.4.0
echo     3. 上传对应目录里的全部文件:
echo          FinanceExchange     -^>  %PKG%\FinanceExchange\
echo          CitizenFinance      -^>  %PKG%\CitizenFinance\
echo          ExchangeExtension   -^>  %PKG%\ExchangeExtension\
echo          NaturalDisaster     -^>  %PKG%\NaturalDisaster\
echo     4. Release notes 粘贴（Ctrl+V，已在剪贴板）
echo.
echo   全部提交后，页面状态会从 Draft 变成 Published。
echo.
echo ------------------------------------------------------------
echo   发布后自检
echo ------------------------------------------------------------
echo.
echo     - 4 个页面显示的版本都应为 0.4.0
echo     - FinanceExchange 页面描述里应能看到「应收利息逐日累积」
echo     - 本地游戏若已开着，重启一次让 0.4.0 生效
echo.
echo ============================================================
echo   完成。此窗口可以关闭。
echo ============================================================
pause
