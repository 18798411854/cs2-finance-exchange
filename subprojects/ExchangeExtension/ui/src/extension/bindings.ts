import { bindValue, trigger } from "cs2/api";
import { EMPTY_SNAPSHOT, RegulationSnapshot } from "extension/types";

/**
 * 绑定约定（重要，来自主模组的实战教训）：
 *
 * C# 侧的触发器注册为 Colossal.UI.Binding.RawTriggerBinding，
 * 其回调签名是 Action<IJsonReader>，对应的 JS API 是 trigger(group, name, ...args)。
 *
 * **不能用 bindTriggerWithArgs**：那是配对类型化 TriggerBinding<T1..T3> 的，
 * 与 RawTriggerBinding 错配时调用会被**静默丢弃**，游戏内表现为"按钮点了没反应"。
 * 类型化 TriggerBinding 最多只支持 3 个参数 —— 统一用 trigger。
 *
 * 触发器清单见 docs\REGULATION-CONTRACT.md 第三节。
 */

/** 面板 group 名固定为 ExchangeExtension。 */
const GROUP = "ExchangeExtension";

export const snapshotBinding = bindValue<RegulationSnapshot>(
  GROUP,
  "snapshot",
  EMPTY_SNAPSHOT,
);

// ── 上市审批 ────────────────────────────────────────────────

/** 批准上市 → C# 调主模组注册标的。 */
/*
 * 并购审批：读主模组（FinanceExchange）的快照，本面板只读不写它的状态。
 */
export const mergerBinding = bindValue<any>("FinanceExchange", "snapshot", null);

/**
 * 主模组快照的**只读别名**（group=FinanceExchange，name=snapshot）。
 *
 * 「市民与机构持仓」卡片（CitizenTierCard）读的就是主模组快照里的
 * `citizenHoldingsValueRetail/Affluent/Institution/Total` 与
 * `citizenFrozenValueRetail/Affluent/Institution/Total` 这 8 个字段。
 *
 * ⚠️ 刻意**不新建** bindValue：同一 group + name 注册两次没有意义，
 * 这里只是给同一个 binding 起一个语义化的名字（数据通路与并购页完全相同：
 * 子项目 → cs2/api → 主模组发布的 snapshot）。
 */
export const mainSnapshotBinding = mergerBinding;

/**
 * 告知主模组：监管面板正在消费主快照（与主面板自己的可见性**并列**，C# 侧取 OR）。
 *
 * 为什么必须有：主模组为了省 GC，只在「面板可见」时才重建并推送快照；
 * 并购页与市民持仓卡读的都是主快照。只开监管面板时若不上报，快照永远不刷新 ——
 * 点「批准」后后端其实已经成交（日志有 "Merger approved"），界面却一直显示旧提案。
 * 面板挂载/卸载时各调用一次即可（见 ExtensionPanel.tsx）。
 */
export const setMainSnapshotVisible = (visible: boolean) =>
  trigger("FinanceExchange", "setExternalPanelVisible", visible ? 1 : 0);

export const mergerApprove = (proposalId: string) =>
  trigger("FinanceExchange", "mergerApprove", proposalId);

export const mergerReject = (proposalId: string) =>
  trigger("FinanceExchange", "mergerReject", proposalId);

export const mergerApproveAll = () => trigger("FinanceExchange", "mergerApproveAll");

export const approveListing = (companyId: string) =>
  trigger(GROUP, "approveListing", companyId);

/** 驳回上市申请。 */
export const rejectListing = (companyId: string) => trigger(GROUP, "rejectListing", companyId);

/**
 * 玩家自设上市公司名称（契约 §二十四 追加）。
 *
 * 参数两个字符串：companyId + 新名字（界面已 trim，且只在**本地校验通过**后才下发）。
 * 名字的唯一事实来源是主模组：它在 `ExchangeStore.RenameListedCompany` 里做
 * 非空 / 1-24 字符 / 禁控制字符 / 查重，成功后 `s_Revision += 1` ⇒ 快照下一帧就是新名字。
 *
 * ⚠️ 仍然走 RawTriggerBinding 配对的 `trigger(group, name, ...)`，**不要**用
 * bindTriggerWithArgs（错配会被静默丢弃，表现为"点了没反应"）。
 */
export const renameListedCompany = (companyId: string, newName: string) =>
  trigger(GROUP, "renameListedCompany", companyId, newName);

/** 点击公司名 → 相机定位到该公司地块（T-20261104-364；C# 侧只入队，反馈走 statusMessage）。 */
export const locateCompany = (companyId: string) =>
  trigger(GROUP, "locateCompany", companyId);

/**
 * 【一键审批】批准所有已达门槛且尚未上市的公司（**无参数**）。
 * 真正的批准由 C# 侧模拟线程**分批**执行（每 tick 最多 25 家），
 * 进度通过快照的 `listings.bulkActive / bulkApproved / bulkSkipped / bulkPending` 回读。
 */
export const approveAllEligible = () => trigger(GROUP, "approveAllEligible");

/**
 * 玩法第一批 ③：玩家**提议回购 / 提议增发**（已上市清单行内按钮）。
 *
 * `kind` 是主模组 `CapitalActionKind` 的整数：1 = 增发（定向 / 公开），2 = 回购注销。
 * `fractionPercent` 是**占总股本的百分比**（主模组只接受 5 ~ 10 之间的值）——
 * 比例必须由玩家自己给：AI 触发时比例是内部掷骰子决定，玩家提议若不能定规模，
 * 那"主动权"就只是换了个按钮外观。
 *
 * 三道频率闸门（同股 20 游戏日 / 全市场每日 1 次 / 每 12 游戏日 3 次）、
 * 持仓门槛、比例区间**全部在主模组**，界面不做本地放行；
 * 结果（成功文案 / 被拒原因）由主模组回填到 `statusMessage`，下一帧推送回来。
 */
export const requestCapitalAction = (companyId: string, kind: number, fractionPercent: number) =>
  trigger(GROUP, "requestCapitalAction", companyId, kind, fractionPercent);

/** 股本事件方向（与主模组 CapitalActionKind 一一对应）。 */
export const CAPITAL_ACTION_OFFERING = 1;
export const CAPITAL_ACTION_BUYBACK = 2;

/**
 * 玩家可提议的比例档位（%，含端点）。
 * 必须与主模组 `CapitalActionRules.kPlayerFractionMinPercent / MaxPercent` 一致，
 * 否则会出现"界面上有的档位点了必被拒"。取 5 / 7 / 10 三档：
 * 增发下限是 5%（低于它就变成必拒），10% 是回购的上限口径。
 */
export const CAPITAL_ACTION_PERCENTS = [5, 7, 10];

// ── 政策 ────────────────────────────────────────────────────

/** 主动发布一项政策（重复发布只刷新持续时间）。 */
export const issuePolicy = (policyId: string) => trigger(GROUP, "issuePolicy", policyId);

// ── 停牌 / 复牌 ─────────────────────────────────────────────

export const suspendAsset = (assetId: string) => trigger(GROUP, "suspendAsset", assetId);

export const resumeAsset = (assetId: string) => trigger(GROUP, "resumeAsset", assetId);

// ── 风险警示与退市（参照上交所/深交所《股票上市规则》第九章）──
//
// 五个写操作**全部转发给主模组**的公开方法（子项目不保存任何风险状态）：
//   ImplementSt / ImplementStarSt / ForceDelist / RemoveRiskWarning / ApproveRestructuringListing
// 主模组返回 false 时会把原因（`out string error`）回填到面板的 `risk.message`，
// 所以玩家点按钮后一定能看到"为什么没生效"（例如摘帽条件不满足）。
// 仍然走 RawTriggerBinding 配对的 `trigger(group, name, ...)`。

/** 实施其他风险警示（ST）。 */
export const riskImplementSt = (assetId: string, reason: string) =>
  trigger(GROUP, "riskImplementSt", assetId, reason);

/** 实施退市风险警示（*ST）。 */
export const riskImplementStarSt = (assetId: string, reason: string) =>
  trigger(GROUP, "riskImplementStarSt", assetId, reason);

/** 强制退市（进入退市整理期，可卖出不可开仓）。 */
export const riskForceDelist = (assetId: string, reason: string) =>
  trigger(GROUP, "riskForceDelist", assetId, reason);

/**
 * 摘帽（撤销 ST / *ST）。
 * `force` = true 时跳过资金流/涨幅条件（等价于真实规则里的「完成重大资产重组」）。
 */
export const riskRemoveWarning = (assetId: string, reason: string, force: boolean) =>
  trigger(GROUP, "riskRemoveWarning", assetId, reason, force ? 1 : 0);

/** 批准重组上市（借壳）：状态回正常、股本按倍数变更、可选更名。 */
export const riskApproveRestructuring = (
  assetId: string,
  newName: string,
  shareMultiplier: number,
  reason: string,
) => trigger(GROUP, "riskApproveRestructuring", assetId, newName, shareMultiplier, reason);

// ── 监管参数（界面是唯一决策方，每次全量下发）───────────────

export const setPriceLimit = (percent: number) => trigger(GROUP, "setPriceLimit", percent);

export const setStampDuty = (percent: number) => trigger(GROUP, "setStampDuty", percent);

export const setLeverageCap = (maxLeverage: number) => trigger(GROUP, "setLeverageCap", maxLeverage);

/** 恢复默认监管参数并清空政策。 */
export const resetRegulation = () => trigger(GROUP, "resetRegulation");

// ── 金融法规与投机倒把执法（docs\FINANCIAL_LAW-CONTRACT.md §4）──
//
// 8 个触发器**全部**走 RawTriggerBinding 配对的 `trigger(group, name, ...)`。
// `launchCrackdown` / `clearConvictions` 无参数也要显式传空参调用。

/** 法规总开关。 */
export const setLawEnabled = (enabled: boolean) => trigger(GROUP, "setLawEnabled", enabled ? 1 : 0);

/** 嫌疑阈值（0..100）。 */
export const setSuspicionThreshold = (value: number) =>
  trigger(GROUP, "setSuspicionThreshold", value);

/** 基准刑期（游戏日，1..360）。 */
export const setJailDays = (value: number) => trigger(GROUP, "setJailDays", value);

/** 没收比例（0..100）。 */
export const setConfiscationPercent = (value: number) =>
  trigger(GROUP, "setConfiscationPercent", value);

/** 发起专项打击：立即执行一次全量执法。 */
export const launchCrackdown = () => trigger(GROUP, "launchCrackdown");

/** 释放 / 赦免一名在押市民（citizenId 为契约里的稳定 id）。 */
export const releaseConvict = (citizenId: string) => trigger(GROUP, "releaseConvict", citizenId);

/** 启用 / 停用某条法规（articleId）。 */
export const toggleArticle = (articleId: string) => trigger(GROUP, "toggleArticle", articleId);

/** 仅清空公示名单记录，不影响在押状态与已没收金额。 */
export const clearConvictions = () => trigger(GROUP, "clearConvictions");

/**
 * 应用一套法规参数预设（`loose` / `neutral` / `strict`，契约 §4.1）。
 *
 * 行为：**立即写入并生效**（阈值 / 基准刑期 / 没收比例），同时把这三项回填到界面的暂存值，
 * 因此点完预设后**不需要**再点【保存设置】。界面上有明确文案说明这一点。
 */
export const applyLawPreset = (presetId: string) => trigger(GROUP, "applyLawPreset", presetId);

/**
 * 监管页一键切换「规定时段 ↔ 不限时段」（契约 §八 v1.1）。
 * 转发给**主模组的同一个写入口**：唯一事实来源仍是主模组设置，
 * 主模组内部写设置 + ApplyAndSave 持久化 + 立即生效，因此与设置页不可能不一致。
 */
export const setTradingHours = (enabled: boolean) =>
  trigger(GROUP, "setTradingHours", enabled ? 1 : 0);

/** 切换监管面板小窗口模式（契约 §十六 v2.1）。 */
export const setPanelCompact = (compact: boolean) =>
  trigger(GROUP, "setPanelCompact", compact ? 1 : 0);

// ── 既有 ────────────────────────────────────────────────────

/** 清空子项目状态（新城市或想重新开始时使用）。 */
export const resetExtension = () => trigger(GROUP, "reset");

/** 启用 / 停用扩展。 */
export const setExtensionEnabled = (enabled: boolean) =>
  trigger(GROUP, "setEnabled", enabled ? 1 : 0);
