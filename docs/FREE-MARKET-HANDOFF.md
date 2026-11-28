# 自由市场模式 · 交接说明（未完成，可直接接手）

状态：**未实现**。仓库稳定在 `tests = 3154 / exit 0`、`build 0 错误`、`snapshot 264 键 PASS`。
已装 DLL 434,176 B（含 ①②③ 的规则层与冻结逻辑）。

## 触发条件
关闭交易时段限制 ⇒ `TradingSessionSettings.Enabled == false`。
先 grep 确认字段与访问器：
```
grep -n "Enabled" src\Domain\TradingSessionRules.cs
grep -n "s_TradingSessions" src\Domain\ExchangeStore.cs | head
```
建议加一个统一判定（放 `ExchangeStore`，供各处调用）：
```csharp
public static bool IsFreeMarketMode()
{
    return s_TradingSessions != null && !s_TradingSessions.Enabled;
}
```
`MarketEngine` 若访问不到 `s_TradingSessions`，可通过 `ExchangeStore.IsFreeMarketMode()` 调用（同程序集 ✓）。

## 四条规则与落点定位方法

### 规则 1：所有交易者 T+0
落点：`src\Domain\MarketEngine.cs` 里市民冻结的解冻处。
```
grep -n "CitizenFrozenSettleDay" src\Domain\MarketEngine.cs
```
改法：在正常解冻判定**之前**插入
```csharp
if (ExchangeStore.IsFreeMarketMode())
{
    asset.CitizenFrozenShares = 0d;
    asset.CitizenFrozenSettleDay = -1;
}
else if (asset.CitizenFrozenShares > 0d && asset.CitizenFrozenSettleDay >= 0
    && metrics.DayIndex >= asset.CitizenFrozenSettleDay)
{
    ... 原有解冻 ...
}
```

### 规则 2：涨跌幅无限制
```
grep -n "PriceLimitPercent" src\Domain\*.cs
grep -n "价格.*限制\|涨跌停" src\Domain\ExchangeStore.cs
```
项目既有口径：**0 = 不限制**。freeMarket 时把参与归一化的涨跌停百分比按 0 传入。
⚠️ 注意别影响 `RegulationRules` 的下限校验（那里可能把 0 夹到 10%）。

### 规则 3：不触发熔断（仅自动路径）
```
grep -n "SetMarketHalted\|熔断\|CircuitBreaker" src\Domain\*.cs src\ExchangeExtension\Domain\*.cs
```
改法：自动熔断的判定入口前加 `if (IsFreeMarketMode()) return;`
**玩家手动 `SetMarketHalted` 必须仍然可用**（不要在那个公开方法里拦）。

### 规则 4：利空冲击 ×2
```
grep -n "TriggerMarketEvent\|TriggerCustomMarketEvent" src\Domain\ExchangeStore.cs
grep -n "MagnitudePercent" src\Domain\MarketEventRules.cs
```
改法：把事件幅度转成冲击、且**在归一化之前**：
```csharp
double magnitude = definition.MagnitudePercent;
if (ExchangeStore.IsFreeMarketMode() && directionIsNegative)
{
    magnitude *= 2d;   // 归一化/±30% 上限仍在后面生效
}
```
利好（direction >= 0）**不改**。

## 必须新增的断言（≥6 条，加到 `tests\DomainSmokeTests.cs`）
```
① freeMarket 时市民冻结被清零（GetCitizenFreezeStats ⇒ frozen==0, settleDay==-1）
② freeMarket 时价格可突破 ±10%（不被夹取）
③ freeMarket 时暴跌不触发自动熔断
④ freeMarket 时利空冲击 == 普通模式 2 倍
⑤ freeMarket 时利好冲击 == 普通模式（不变）
⑥ 恢复交易时段后四条规则全部回到原行为
```

## 验收
```
build-csharp.cmd       0 警告 0 错误
tests\run-domain-tests.cmd   exit 0，断言 ≥ 3160
tools\verify-snapshot.cmd    PASS (264 keys)
然后 tools\install-to-cs2.cmd 装机
```

## 另一处未完成项：③ 按桶各自冻结
现状：三桶权重已每 tick 计算并写入 `MarketAsset.CitizenRetailWeight / CitizenAffluentWeight / CitizenInstitutionWeight`，
但冻结仍按单一 `CitizenFrozenShares` 处理（相当于全部按 T+1）。
要做 T+3 真正生效，需要：
```
新增 MarketAsset / AssetStateData：
  CitizenFrozenSharesRetail / Affluent / Institution（三份冻结）
  各自 SettleDay
冻结写入时按 delta 乘各桶权重分别累加，可卖日 = DayIndex + CitizenTiers.SettleLagFor(tier)
诊断接口 GetCitizenFreezeStats 扩成返回三份（或新增 GetCitizenFreezeStatsByTier）
断言：大户/机构在第 1、2 日不可卖，第 3 日可卖；散户第 1 日可卖；三桶守恒
```
