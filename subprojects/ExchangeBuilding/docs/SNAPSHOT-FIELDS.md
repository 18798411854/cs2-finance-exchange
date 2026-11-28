# 交易中心面板 · 快照字段契约（给界面会话）

> 读这一份就够。**28 个字段，全部只读**；数值已在 C# 侧算好，面板只负责显示。

## 绑定

| 项 | 值 |
|---|---|
| group | `ExchangeBuilding` |
| 值绑定 | `bindValue<BuildingSnapshot>("ExchangeBuilding", "snapshot", …)` |
| 触发器 | `trigger("ExchangeBuilding", "rescan")` —— **RawTriggerBinding，无参数** |

> Cohtml 约束同主模组：不要用 `<select>` / `<option>` / `<input type=range>` / CSS Grid；
> 数字不要用带 options 的 `toLocaleString`（会退化成 toString），要固定小数位请用 `toFixed`。

## 核心字段（面板主要就靠这几个）

| 字段 | 类型 | 用途 |
|---|---|---|
| **`levelSourceText`** | string | **直接显示这一句**：`由交易中心 Lv.N 提供：手续费折扣 X%，市银行授信 +Y%`；等级为 0 时是**空串**（此时面板应改显示 `effectNoteZh`） |
| `buildingLevel` | int | 等级 0–5（0 = 没建筑或交易所等级为 0） |
| `levelNameZh` / `levelNameEn` | string | 等级名，如 `四级交易中心` / `Trading Centre Lv.4` |
| `feeDiscountPercent` | double | 手续费折扣（%），= 等级 × 3 |
| `creditBonusPercent` | double | 授信加成（%），= 等级 × 10 |
| `hasBuilding` / `buildingCount` | bool / int | 是否已有 / 有几座 |
| `effectNoteZh` / `effectNoteEn` | string | 效果为何是 0 的解释（无建筑 / 等级 0 / 主模组未连接 / 基础费率为 0）；非空时优先显示 |

## 全部 28 个字段

| # | 字段 | 类型 | 含义 |
|---|---|---|---|
| 1 | `revision` | int | 版本号（变化即需重渲染） |
| 2 | `statusMessage` | string | 状态栏一句话（如"已拆除多余的 1 座"） |
| 3 | `cityName` | string | 城市名 |
| 4 | `prefabReady` | bool | prefab 是否登记成功 |
| 5 | `prefabName` | string | **固定** `ExchangeTradingCenter` |
| 6 | `templateName` | string | 实际选中的模板 prefab 名（实测 `EU_CommercialHigh01_L5_6x6`） |
| 7 | `templateLotText` | string | 模板占地，已格式化：`6x6 (36 格²)` |
| 8 | `templateHeight` | double | 模板高度（米） |
| 9 | `buildingCount` | int | 城里现有交易中心数量 |
| 10 | `hasBuilding` | bool | 是否 ≥1 座 |
| 11 | `menuLocked` | bool | 菜单当前是否被遮蔽（方案 A 是否生效） |
| 12 | `extrasRemovedTotal` | int | 累计拆掉的多余座数 |
| 13 | `exchangeLevel` | int | 主模组的交易所等级 |
| 14 | `buildingLevel` | int | 交易中心等级 0–5 |
| 15 | `levelNameZh` | string | 等级中文名 |
| 16 | `levelNameEn` | string | 等级英文名 |
| 17 | `feeDiscountPercent` | double | 手续费折扣（%） |
| 18 | `creditBonusPercent` | double | 授信加成（%） |
| 19 | `levelSourceText` | string | 「由交易中心 Lv.N 提供：…」整句（等级 0 时为空串） |
| 20 | `bridgeReady` | bool | 主模组（天际线金融交易所）是否已连接 |
| 21 | `tradingFeePercent` | double | 主模组当前**生效**的手续费率（打折后） |
| 22 | `feeBasePercent` | double | 我们记下的**基础**费率（打折前，用于展示"原 x% → 现 y%"） |
| 23 | `bankCreditLimitFactor` | double | 主模组当前生效的授信系数 |
| 24 | `creditBaseFactor` | double | 我们记下的基础授信系数 |
| 25 | `effectNoteZh` | string | 效果为 0 的中文解释（可为空串） |
| 26 | `effectNoteEn` | string | 效果为 0 的英文解释（可为空串） |
| 27 | `prefabPlaceable` | bool | prefab 是否**可手动放置**；为 false 时面板应显示"不可放置"警告（玩家实测故障就是它为 false） |
| 28 | `menuGroupName` | string | 建造菜单里的**分类名**（如 `Parks`）—— 用来告诉玩家"去哪儿找"；空串表示没有分类 |

## 建议的展示逻辑（一句话版）

```
等级 > 0   → 显示 levelSourceText
等级 == 0  → 显示 effectNoteZh（说明为什么还没有效果）
桥未连接   → 也显示 effectNoteZh，并可把 bridgeReady 当警告图标
```

`rescan` 只在两种情况需要调用：① prefab 登记失败后手动重试；② 换版本/装 DLC 后想重新挑模板。**平时不要自动调用**。
