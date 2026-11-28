/**
 * 「市民与机构持仓」卡片 —— **纯 UI 位置调整**：从主模组的市银行窗口
 * （ui\src\exchange\ExchangeApp.tsx 的 BankPanel）**移动**到本面板「监管」页下方。
 *
 * 数据通路（关键，已核实）：
 *   主模组 C# 发布 bindValue("FinanceExchange", "snapshot")，其中含 8 个字段
 *   `citizenHoldingsValueRetail / Affluent / Institution / Total`、
 *   `citizenFrozenValueRetail / Affluent / Institution / Total`；
 *   本面板通过 `mainSnapshotBinding`（与「并购」页同一个 binding）读同一份快照。
 *   ⇒ **不新增任何快照字段**，也不改 src\Domain（272 键保持不变）。
 *
 * 布局只用 flex（cohtml 不支持 grid）；数字走 formatMoney（手写千分位，不依赖
 * toLocaleString）；合计行高亮；冻结额用琥珀色与持仓市值区分。
 * 旧版主模组快照缺这 8 个 key 时**不显示 0**，而是明确提示"需要主模组"，
 * 避免把"没数据"伪装成"持仓为 0"。
 */
import * as React from "react";
import { useValue } from "cs2/api";

import { mainSnapshotBinding } from "./bindings";
import { formatMoney } from "./format";

import styles from "./styles.css";

interface CitizenTierHoldings {
  /** 散户桶持仓市值。 */
  retailHoldings: number;
  /** 大户桶持仓市值。 */
  affluentHoldings: number;
  /** 机构桶持仓市值。 */
  institutionHoldings: number;
  /** 市民 + 机构合计持仓市值。 */
  totalHoldings: number;
  /** 散户冻结（T+1）市值。 */
  retailFrozen: number;
  /** 大户冻结（T+3）市值。 */
  affluentFrozen: number;
  /** 机构冻结（T+3）市值。 */
  institutionFrozen: number;
  /** 冻结合计市值。 */
  totalFrozen: number;
}

/** 非有限值回退（快照可能来自旧版主模组，字段缺失）。 */
const numberOf = (value: unknown, fallback: number): number =>
  typeof value === "number" && Number.isFinite(value) ? value : fallback;

/**
 * 主模组快照 → 「市民与机构持仓」视图（契约 §三十四 v1.0）。
 * 旧版快照没有这 8 个 key ⇒ 返回 null ⇒ 卡片显示"需要主模组"提示（不显示 0）。
 * 合计缺 key 时用三桶之和兜底，保证"合计 == 三桶相加"永远成立。
 */
const citizenTierHoldings = (snapshot: any): CitizenTierHoldings | null => {
  if (!snapshot || typeof snapshot !== "object") {
    return null;
  }

  if (
    typeof snapshot.citizenHoldingsValueRetail !== "number" &&
    typeof snapshot.citizenHoldingsValueAffluent !== "number" &&
    typeof snapshot.citizenHoldingsValueInstitution !== "number" &&
    typeof snapshot.citizenFrozenValueRetail !== "number" &&
    typeof snapshot.citizenFrozenValueTotal !== "number"
  ) {
    return null;
  }

  const retailHoldings = numberOf(snapshot.citizenHoldingsValueRetail, 0);
  const affluentHoldings = numberOf(snapshot.citizenHoldingsValueAffluent, 0);
  const institutionHoldings = numberOf(snapshot.citizenHoldingsValueInstitution, 0);
  const retailFrozen = numberOf(snapshot.citizenFrozenValueRetail, 0);
  const affluentFrozen = numberOf(snapshot.citizenFrozenValueAffluent, 0);
  const institutionFrozen = numberOf(snapshot.citizenFrozenValueInstitution, 0);

  return {
    retailHoldings,
    affluentHoldings,
    institutionHoldings,
    totalHoldings: numberOf(
      snapshot.citizenHoldingsValueTotal,
      retailHoldings + affluentHoldings + institutionHoldings,
    ),
    retailFrozen,
    affluentFrozen,
    institutionFrozen,
    totalFrozen: numberOf(
      snapshot.citizenFrozenValueTotal,
      retailFrozen + affluentFrozen + institutionFrozen,
    ),
  };
};

/**
 * **5% 持股锁定的聚合视图**（主模组快照的 9 个 `blockHolder*` 键）。
 *
 * 口径（重要，是**简化**）：主模组的市民持仓是全城一个聚合股数，没有逐人账本，
 * 因此把三桶（散户 / 大户 / 机构）当成三个"持有人"：某桶持股 ÷ **总股本** > 5%
 * ⇒ 该桶 10 个游戏日内不得减持（买入不受限）；**玩家完全不受影响**。
 *
 * 旧版主模组快照没有这些 key ⇒ 返回 null ⇒ 卡片不显示锁定行（不显示"0 只被锁"的假象）。
 */
interface BlockHolderLockView {
  /** 阈值（%，由领域层下发，界面不硬编码）。 */
  thresholdPercent: number;
  /** 锁定期（游戏日）。 */
  lockDays: number;
  /** 有任意一桶锁定的标的数。 */
  lockedAssetCount: number;
  /** 三桶各自：被锁标的数 + 其中最少剩余天数。 */
  buckets: { name: string; count: number; minDays: number }[];
}

const blockHolderLockView = (snapshot: any): BlockHolderLockView | null => {
  if (!snapshot || typeof snapshot !== "object") {
    return null;
  }

  if (typeof snapshot.blockHolderLockedAssetCount !== "number") {
    return null;
  }

  const buckets = [
    {
      name: "散户",
      count: numberOf(snapshot.blockHolderRetailLockedCount, 0),
      minDays: numberOf(snapshot.blockHolderRetailMinRemainingDays, 0),
    },
    {
      name: "大户",
      count: numberOf(snapshot.blockHolderAffluentLockedCount, 0),
      minDays: numberOf(snapshot.blockHolderAffluentMinRemainingDays, 0),
    },
    {
      name: "机构",
      count: numberOf(snapshot.blockHolderInstitutionLockedCount, 0),
      minDays: numberOf(snapshot.blockHolderInstitutionMinRemainingDays, 0),
    },
  ];

  return {
    thresholdPercent: numberOf(snapshot.blockHolderThresholdPercent, 5),
    lockDays: numberOf(snapshot.blockHolderLockDays, 10),
    lockedAssetCount: numberOf(snapshot.blockHolderLockedAssetCount, 0),
    buckets,
  };
};

/**
 * **市民 / 机构真实资金池**（改造 A）的聚合视图 —— 主模组快照的 13 个 `citizenCash*` /
 * `citizenAssets*` / `citizenDaily*` / `citizenFeePaidTotal` / `citizenCashEngaged` 键。
 *
 * 口径（与领域层 `CitizenCashRules` 一致，界面**不重算**）：
 *   现金 = 桶里真金白银；总资产 = 现金 + 持仓市值（持仓市值取 citizenHoldingsValue*，不重复下发）；
 *   当日收入 / 支出 / 净流入 = 最近一次游戏日结算的流水。
 *
 * `citizenCashEngaged !== true`（旧存档 / 旧版主模组 / 资金池未注资）⇒ 返回 null ⇒
 * 整组资金行**不渲染**，绝不把"没启用"显示成"现金 0"。
 */
interface CitizenCashPool {
  retailCash: number;
  affluentCash: number;
  institutionCash: number;
  totalCash: number;
  retailAssets: number;
  affluentAssets: number;
  institutionAssets: number;
  totalAssets: number;
  dailyIncome: number;
  dailyExpense: number;
  dailyNet: number;
  feeTotal: number;
}

const citizenCashPool = (snapshot: any): CitizenCashPool | null => {
  if (!snapshot || typeof snapshot !== "object") {
    return null;
  }

  if (snapshot.citizenCashEngaged !== true) {
    return null;
  }

  const retailCash = numberOf(snapshot.citizenCashRetail, 0);
  const affluentCash = numberOf(snapshot.citizenCashAffluent, 0);
  const institutionCash = numberOf(snapshot.citizenCashInstitution, 0);
  const retailAssets = numberOf(snapshot.citizenAssetsRetail, retailCash);
  const affluentAssets = numberOf(snapshot.citizenAssetsAffluent, affluentCash);
  const institutionAssets = numberOf(snapshot.citizenAssetsInstitution, institutionCash);

  return {
    retailCash,
    affluentCash,
    institutionCash,
    totalCash: numberOf(snapshot.citizenCashTotal, retailCash + affluentCash + institutionCash),
    retailAssets,
    affluentAssets,
    institutionAssets,
    totalAssets: numberOf(snapshot.citizenAssetsTotal, retailAssets + affluentAssets + institutionAssets),
    dailyIncome: numberOf(snapshot.citizenDailyIncome, 0),
    dailyExpense: numberOf(snapshot.citizenDailyExpense, 0),
    dailyNet: numberOf(snapshot.citizenDailyNetInflow, 0),
    feeTotal: numberOf(snapshot.citizenFeePaidTotal, 0),
  };
};

/** 一家机构在**一只标的**上的真实持仓明细（改造 B，股数来自内部账本，不是折算值）。 */
interface InstitutionHoldingLine {
  assetId: string;
  symbol: string;
  name: string;
  shares: number;
  value: number;
  pctOfCompany: number;
}

/** 一家机构（改造 B）。 */
interface InstitutionLine {
  id: string;
  name: string;
  cash: number;
  holdingsValue: number;
  totalAssets: number;
  riskAppetite: number;
  board: string;
  locked: boolean;
  lockedUntilDay: number;
  sinceDay: number;
  holdings: InstitutionHoldingLine[];
}

/**
 * 主模组快照的 `institutions[]`（改造 B）。
 *
 * 旧版主模组没有这个 key ⇒ 返回空数组 ⇒ 整块不渲染（不把"没有机构"装成"0 家"）。
 * 每家的 `holdings` 是**真实逐标的股数**，主模组只下发按市值降序的前 20 大持仓。
 */
const institutionList = (snapshot: any): InstitutionLine[] => {
  if (!snapshot || !Array.isArray(snapshot.institutions)) {
    return [];
  }

  return snapshot.institutions.map((row: any) => ({
    id: typeof row.id === "string" ? row.id : String(row.id ?? ""),
    name: typeof row.name === "string" ? row.name : "",
    cash: numberOf(row.cash, 0),
    holdingsValue: numberOf(row.holdingsValue, 0),
    totalAssets: numberOf(row.totalAssets, 0),
    riskAppetite: numberOf(row.riskAppetite, 0),
    board: typeof row.preferredBoard === "string" ? row.preferredBoard : "any",
    locked: row.locked === true,
    lockedUntilDay: numberOf(row.lockedUntilDay, -1),
    sinceDay: numberOf(row.sinceDay, -1),
    holdings: Array.isArray(row.holdings)
      ? row.holdings.map((h: any) => ({
          assetId: typeof h.assetId === "string" ? h.assetId : "",
          symbol: typeof h.symbol === "string" ? h.symbol : "",
          name: typeof h.name === "string" ? h.name : "",
          shares: numberOf(h.shares, 0),
          value: numberOf(h.value, 0),
          pctOfCompany: numberOf(h.sharePercentOfCompany, 0),
        }))
      : [],
  }));
};

/** 板块偏好的中文（领域层下发代码，界面只做翻译，不反推）。 */
const boardLabelOf = (code: string): string => {
  if (code === "mainOnly") {
    return "仅主板";
  }

  if (code === "growthOnly") {
    return "仅成长板";
  }

  return "不限";
};

export const CitizenTierCard = () => {
  const snapshot: any = useValue(mainSnapshotBinding);
  const tiers = citizenTierHoldings(snapshot);
  const lock = blockHolderLockView(snapshot);
  const cash = citizenCashPool(snapshot);
  const institutions = institutionList(snapshot);
  // 默认选中"第一家（有持仓的优先）"；点击行只切换明细，不发任何指令（只读）。
  const [selectedInstitutionId, setSelectedInstitutionId] = React.useState<string>("");
  const selectedInstitution =
    institutions.find((row) => row.id === selectedInstitutionId)
    || institutions.find((row) => row.holdings.length > 0)
    || institutions[0];

  if (!tiers) {
    return (
      <section className={styles.bankTierSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>市民与机构持仓</span>
          <span className={styles.blockSub}>持仓市值 · 交易冻结额</span>
        </div>
        <div className={styles.emptyHint}>
          需要主模组「天际线金融交易所」：当前快照未提供 citizenHoldings / citizenFrozen
          字段（主模组缺失或版本过旧）。
        </div>
      </section>
    );
  }

  const rows = [
    {
      key: "retail",
      name: "散户",
      note: "T+1",
      holdings: tiers.retailHoldings,
      frozen: tiers.retailFrozen,
    },
    {
      key: "affluent",
      name: "大户",
      note: "T+3",
      holdings: tiers.affluentHoldings,
      frozen: tiers.affluentFrozen,
    },
    {
      key: "institution",
      name: "机构",
      note: "T+3",
      holdings: tiers.institutionHoldings,
      frozen: tiers.institutionFrozen,
    },
  ];

  return (
    <section className={styles.bankTierSection}>
      <div className={styles.blockHead}>
        <span className={styles.blockTitle}>市民与机构持仓</span>
        <span className={styles.blockSub}>持仓市值 · 交易冻结额（随行情实时刷新）</span>
      </div>
      <div className={styles.bankTierTable}>
        <div className={`${styles.bankTierRow} ${styles.bankTierHead}`}>
          <span className={styles.bankTierName}>类别</span>
          <span className={styles.bankTierCell}>持仓市值</span>
          <span className={`${styles.bankTierCell} ${styles.bankTierFrozen}`}>交易冻结额</span>
        </div>
        {rows.map((row) => (
          <div className={styles.bankTierRow} key={row.key}>
            <span className={styles.bankTierName}>
              {row.name}
              <span className={styles.bankTierNote}>{row.note}</span>
            </span>
            <span className={styles.bankTierCell}>{formatMoney(row.holdings)}</span>
            <span className={`${styles.bankTierCell} ${styles.bankTierFrozen}`}>
              {formatMoney(row.frozen)}
            </span>
          </div>
        ))}
        <div className={`${styles.bankTierRow} ${styles.bankTierTotal}`}>
          <span className={styles.bankTierName}>合计</span>
          <span className={styles.bankTierCell}>{formatMoney(tiers.totalHoldings)}</span>
          <span className={`${styles.bankTierCell} ${styles.bankTierFrozen}`}>
            {formatMoney(tiers.totalFrozen)}
          </span>
        </div>
      </div>

      {/* 资金池（改造 A）：现金 / 总资产。总资产 = 现金 + 上面的持仓市值 ⇒
          「现金 / 持仓 / 总资产」三件套在同一张卡里都看得到。
          未启用资金池时 cash === null ⇒ 整块不渲染（不把"没启用"显示成 0）。 */}
      {cash ? (
        <div className={styles.bankTierTable}>
          <div className={`${styles.bankTierRow} ${styles.bankTierHead}`}>
            <span className={styles.bankTierName}>类别</span>
            <span className={styles.bankTierCell}>现金</span>
            <span className={styles.bankTierCell}>总资产</span>
          </div>
          <div className={styles.bankTierRow}>
            <span className={styles.bankTierName}>
              散户
              <span className={styles.bankTierNote}>T+1</span>
            </span>
            <span className={styles.bankTierCell}>{formatMoney(cash.retailCash)}</span>
            <span className={styles.bankTierCell}>{formatMoney(cash.retailAssets)}</span>
          </div>
          <div className={styles.bankTierRow}>
            <span className={styles.bankTierName}>
              大户
              <span className={styles.bankTierNote}>T+3</span>
            </span>
            <span className={styles.bankTierCell}>{formatMoney(cash.affluentCash)}</span>
            <span className={styles.bankTierCell}>{formatMoney(cash.affluentAssets)}</span>
          </div>
          <div className={styles.bankTierRow}>
            <span className={styles.bankTierName}>
              机构
              <span className={styles.bankTierNote}>T+3</span>
            </span>
            <span className={styles.bankTierCell}>{formatMoney(cash.institutionCash)}</span>
            <span className={styles.bankTierCell}>{formatMoney(cash.institutionAssets)}</span>
          </div>
          <div className={`${styles.bankTierRow} ${styles.bankTierTotal}`}>
            <span className={styles.bankTierName}>合计</span>
            <span className={styles.bankTierCell}>{formatMoney(cash.totalCash)}</span>
            <span className={styles.bankTierCell}>{formatMoney(cash.totalAssets)}</span>
          </div>
        </div>
      ) : null}

      {/* 资金流水（每个游戏日结算一次）：收入 − 支出 = 净流入；累计手续费单列。 */}
      {cash ? (
        <div className={styles.bankTierLock}>
          {`资金池（每日结算）：收入 ${formatMoney(cash.dailyIncome)} − 支出 `
            + `${formatMoney(cash.dailyExpense)} = 净流入 ${formatMoney(cash.dailyNet)}`
            + `　|　累计交易手续费 ${formatMoney(cash.feeTotal)}`}
        </div>
      ) : null}

      {/* ===== 机构实体化（改造 B）：机构列表 + 选中某家的**逐标的真实持仓** =====
          上层：每家一行（名称 / 现金 / 持仓 / 总资产 / 风险偏好 / 准入板块 / 锁定 / 成立日）
          下层：点某家 ⇒ 显示该家的逐标的持仓明细（股数用 万/亿 口径与持仓页一致）
          只读视图切换，没有任何操作按钮。 */}
      {institutions.length > 0 ? (
        <div className={styles.bankTierTable}>
          <div className={`${styles.bankTierRow} ${styles.bankTierHead}`}>
            <span className={styles.bankTierName}>机构（点选查看持仓）</span>
            <span className={styles.bankTierCell}>现金 / 总资产</span>
            <span className={styles.bankTierCell}>风险 / 板块</span>
          </div>
          {institutions.map((institution) => (
            <div
              className={`${styles.bankTierRow} ${
                selectedInstitution && selectedInstitution.id === institution.id
                  ? styles.bankTierTotal
                  : ""
              }`}
              key={institution.id}
              onClick={() => setSelectedInstitutionId(institution.id)}
            >
              <span className={styles.bankTierName}>
                {institution.name}
                <span className={styles.bankTierNote}>
                  {institution.locked
                    ? `锁定至第 ${institution.lockedUntilDay} 日`
                    : `第 ${institution.sinceDay} 日成立`}
                </span>
              </span>
              <span className={styles.bankTierCell}>
                {`${formatMoney(institution.cash)} / ${formatMoney(institution.totalAssets)}`}
              </span>
              <span className={styles.bankTierCell}>
                {`${institution.riskAppetite.toFixed(2)} / ${boardLabelOf(institution.board)}`}
              </span>
            </div>
          ))}
        </div>
      ) : null}

      {selectedInstitution ? (
        <div className={styles.bankTierTable}>
          <div className={`${styles.bankTierRow} ${styles.bankTierHead}`}>
            <span className={styles.bankTierName}>{`${selectedInstitution.name} · 持仓明细`}</span>
            <span className={styles.bankTierCell}>持股 / 市值</span>
            <span className={styles.bankTierCell}>占总股本</span>
          </div>
          {selectedInstitution.holdings.length === 0 ? (
            <div className={styles.emptyHint}>该机构当前无持仓</div>
          ) : (
            selectedInstitution.holdings.map((holding) => (
              <div className={styles.bankTierRow} key={`${selectedInstitution.id}-${holding.assetId}`}>
                <span className={styles.bankTierName}>
                  {holding.symbol}
                  <span className={styles.bankTierNote}>{holding.name}</span>
                </span>
                <span className={styles.bankTierCell}>
                  {`${formatMoney(holding.shares)} 股 / ${formatMoney(holding.value)}`}
                </span>
                <span className={styles.bankTierCell}>{`${holding.pctOfCompany.toFixed(2)}%`}</span>
              </div>
            ))
          )}
          {selectedInstitution.holdings.length >= 20 ? (
            <div className={styles.bankTierNote}>按市值降序，仅显示前 20 大持仓</div>
          ) : null}
        </div>
      ) : null}

      {/* 5% 持股锁定（"以桶代主体"）：显示**哪个桶**被锁 / 有几只 / 最少还剩几天。
          旧版主模组快照没有这些 key ⇒ lock === null ⇒ 整行不渲染（不假装"0 只被锁"）。 */}
      {lock ? (
        <div className={styles.bankTierLock}>
          {lock.lockedAssetCount > 0
            ? `5% 持股锁定（${lock.thresholdPercent}% · ${lock.lockDays} 天）：`
              + lock.buckets
                .filter((bucket) => bucket.count > 0)
                .map((bucket) => `${bucket.name} ${bucket.count} 只 · 最少剩 ${bucket.minDays} 天`)
                .join("　|　")
              + `（共 ${lock.lockedAssetCount} 只标的有桶被锁；玩家持仓不受限制）`
            : `5% 持股锁定（${lock.thresholdPercent}% · ${lock.lockDays} 天）：当前没有桶超过阈值`}
        </div>
      ) : null}
    </section>
  );
};
