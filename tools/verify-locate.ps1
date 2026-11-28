# 定位功能自检：玩家在游戏里点一次上市公司名字后运行本脚本，
# 直接读模组日志里的 [定位] 行，判断「点击事件是否到达 C#、链路死在哪一环」。
# 用法：tools\verify-locate.cmd            （默认读 ExchangeExtension.Mod.log 最后 400 行）
#       tools\verify-locate.cmd -Lines 2000

param(
    [int]$Lines = 400
)

$ErrorActionPreference = 'Stop'
$logPath = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II\Logs\ExchangeExtension.Mod.log'

if (-not (Test-Path $logPath)) {
    Write-Output '定位自检: UNKNOWN  找不到 ExchangeExtension.Mod.log（游戏是否启动过？）'
    exit 2
}

$tail = Get-Content $logPath -Tail $Lines -Encoding UTF8
$hits = $tail | Where-Object { $_ -match '\[定位\]' }
$ok = $hits | Where-Object { $_ -match 'locate ok' }
$bad = $hits | Where-Object { $_ -match 'locate:' -and $_ -notmatch 'locate ok' }

Write-Output ('日志文件: ' + $logPath)
Write-Output ('扫描行数: ' + $Lines + ' · [定位] 行数: ' + @($hits).Count + '（成功 ' + @($ok).Count + ' / 失败 ' + @($bad).Count + '）')
Write-Output ''

if (@($hits).Count -eq 0) {
    Write-Output '定位自检: FAIL'
    Write-Output '  日志里没有任何 [定位] 行 —— 点击事件根本没到达 C# 回调。'
    Write-Output '  排查方向：UI 侧 trigger 有没有发出（bindings.ts 的 locateCompany）、'
    Write-Output '  面板是否加载的是最新 ExchangeExtension.mjs。'
    exit 1
}

foreach ($line in ($hits | Select-Object -Last 5)) {
    Write-Output ('  ' + $line.Trim())
}
Write-Output ''

if (@($ok).Count -gt 0) {
    $last = ($ok | Select-Object -Last 1)
    $chain = if ($last -match 'chain=([a-z]+)') { $Matches[1] } else { '?' }
    $prem = if ($last -match 'premises=(\d+)') { $Matches[1] } else { '?' }
    $pv = if ($last -match 'pivot \(([^)]*)\) -> \(([^)]*)\)') { $Matches[1] + ' -> ' + $Matches[2] } else { '?' }
    Write-Output '定位自检: PASS'
    Write-Output ('  命中链路: ' + $chain + ' · 场所数: ' + $prem)
    Write-Output ('  pivot: ' + $pv)
    if ($pv -match '^(.+?) -> (.+)$' -and $Matches[1] -ne $Matches[2]) {
        Write-Output '  相机已移动（前后坐标不同）。'
    } else {
        Write-Output '  ⚠ pivot 前后相同：相机可能没被真正驱动，需要继续查 CameraController 写入语义。'
    }
    exit 0
}

Write-Output '定位自检: FAIL'
Write-Output '  点击到达了 C#，但链路在某一步失败（看上面最后几行的原因）。'
exit 1
