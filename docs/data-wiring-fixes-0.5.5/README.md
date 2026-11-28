# 数据接入审计 0.5.5 · 修复证据（R1 / R7 截图）

> 本目录只放**离线真实渲染**证据，不含游戏内截图（本轮**未启动游戏**）。
> 数据来源：`CashProbe.exe` —— 直接用 `src\Domain` 的真实领域层跑 40 拍城市模拟，
> 把快照里 13 个资金池键 + 持仓市值键**原样打印**成 JSON（`cash-snapshot.json`），
> 不含任何手写假数字。

## 1. 复现方法（离线，不启动游戏）

```powershell
# ① 用真实领域层产出"真实数据"
csc /nologo /target:exe /out:%TEMP%\CashProbe.exe /reference:System.dll `
    /reference:System.Core.dll <src\Domain\*.cs 的测试编译清单> %TEMP%\CashProbe.cs
%TEMP%\CashProbe.exe 40 > %TEMP%\cash-snapshot.json        # UTF-8

# ② 用**真实构建产物**（subprojects\ExchangeExtension\dist\ExchangeExtension\ExchangeExtension.mjs
#    + .css）服务端渲染监管页，cs2/api 桩按 binding group 分发：
#      group=FinanceExchange   → 主模组快照（CitizenTierCard 读它）
#      group=ExchangeExtension → 扩展快照
node render.cjs <bundle.mjs> <cash-snapshot.json> <outDir> <ui\node_modules> file:///<css>

# ③ headless Edge 截图
msedge --headless=new --screenshot=shot.png --window-size=1120,660 file:///<outDir>/page-card.html
```

## 2. 文件

| 文件 | 说明 |
| --- | --- |
| `01-r1-halt-main-only.png` | R1 关键格：`mainMarketHalted=true`、`circuitBroken=false` ⇒ 面板显示「熔断中（主模组）」+ 原因「主模组：人工熔断：核查 R1」 |
| `02-r1-normal.png` | 两者都 false ⇒ 「正常」/「熔断未触发，市场正常交易」 |
| `03-r7-citizen-cash-card.png` | R7：真实数据下「市民与机构持仓」卡片的 **现金 / 总资产** 两栏（散户 $824,231,772.62 / 大户 $0.00 / 机构 $995,375,812.07，合计 $1,819,607,584.69；总资产合计 $4,297,634,556.74）+ 每日结算流水行 |
| `04-r7-citizen-cash-card-disengaged.png` | R7 反向断言：`citizenCashEngaged=false` ⇒ **整组现金/总资产不渲染**（只剩持仓市值/冻结额，没有 0/0/0 假数据） |
| `cash-snapshot.json` | 领域层输出的真实数值（上面三张图的数字来源） |
| `render-summary.json` | 渲染断言结果：四条全 true |

## 3. 如实说明

* 这是**离线渲染**：cohtml 特有的 DOM 行为（原生 `<select>` 之类）测不到，游戏内仍需目视一次。
* 大户桶现金为 `$0.00` 是**真实数据**（该桶把现金全买成了持仓，总资产 $882,156,022.81 非零），
  不是"未启用被显示成 0"—— 未启用的对照见 `04-…disengaged.png`。
* 主模组面板（交易所面板 → 账户页签 → 市场状态）本轮另加了两行：熔断行与
  「市民/机构资金池：现金 X · 持仓 Y · 总资产 Z」，同样以 `citizenCashEngaged === true` 为开关；
  该面板的截图需要真实快照驱动整块面板，本轮未做（改动仅一行 `statusText`，已随 `build-all.cmd` 通过）。
