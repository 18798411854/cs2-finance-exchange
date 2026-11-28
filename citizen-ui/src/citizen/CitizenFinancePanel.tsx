import React, { useEffect, useMemo, useState } from "react";
import { createPortal } from "react-dom";
import { useValue } from "cs2/api";
import { camera, selectedInfo } from "cs2/bindings";
import { Panel, Scrollable } from "cs2/ui";
import { selectCitizen, selectedCitizenBinding } from "citizen/bindings";
import {
  CitizenAssetItem,
  CitizenCashflowItem,
  CitizenFinanceSnapshot,
  CitizenLiabilityItem,
  CitizenPositionView,
  CitizenTradeView,
} from "citizen/types";
import styles from "citizen/styles.css";
import { ErrorBoundary } from "shared/ErrorBoundary";
// 数值格式化统一走公共层（四个模组 UI 共用一份；此处按本文件的既有名字取别名）。
import {
  formatMoney,
  formatMoneySigned as formatSignedMoney,
  formatPercentFixed as formatPercent2,
  formatPrice,
} from "shared/format";

type CitizenTab = "positions" | "assets" | "cashflow" | "liabilities" | "trades";

const CitizenFinancePanelInner = () => {
  const selectedEntity = useValue(selectedInfo.selectedEntity$);
  const details = useValue(selectedCitizenBinding);
  const [isOpen, setIsOpen] = useState(true);
  const [tab, setTab] = useState<CitizenTab>("positions");

  useEffect(() => {
    if (!selectedEntity || selectedEntity.index < 0) {
      selectCitizen(-1, -1);
      return;
    }

    selectCitizen(selectedEntity.index, selectedEntity.version);
  }, [selectedEntity?.index, selectedEntity?.version]);

  useEffect(() => {
    if (details.isCitizen) {
      setIsOpen(true);
    }
  }, [details.identity?.entityIndex, details.identity?.entityVersion, details.isCitizen]);

  // 重要：这个 useMemo 必须位于任何提前 return 之前。
  // 它原先写在 `if (!details.isCitizen) return null;` 之后，导致选中市民前后
  // 两次渲染调用的 Hook 数量不同，React 会抛错并掀掉整棵 UI 树
  //（游戏内表现为“点击市民后界面全部消失、无法继续游戏”）。
  const selectedAddress = useMemo(
    () => ({
      index: details.identity?.entityIndex ?? -1,
      version: details.identity?.entityVersion ?? -1,
    }),
    [details.identity?.entityIndex, details.identity?.entityVersion],
  );

  if (!details.isCitizen) {
    return null;
  }

  if (!isOpen) {
    return (
      <button className={styles.launcher} onClick={() => setIsOpen(true)}>
        <span className={styles.launcherMark}>CF</span>
        <span>{details.identity.name || "全民金融"}</span>
      </button>
    );
  }

  return (
    <Panel
      className={styles.panel}
      onClose={() => setIsOpen(false)}
      header={
        <div className={styles.header}>
          <button
            className={styles.identityButton}
            onClick={() => camera.focusEntity(selectedAddress)}
          >
            <span className={styles.avatar}>
              {(details.identity.name || "?").slice(0, 1)}
            </span>
            <span className={styles.identityText}>
              <strong>{details.identity.name || "市民"}</strong>
              <small>
                {details.identity.occupation} · {details.identity.education} ·{" "}
                {details.identity.ageGroup}
              </small>
            </span>
          </button>
          <div className={styles.headerNetWorth}>
            <span>净资产</span>
            <strong className={toneClass(details.balance.netWorth, styles)}>
              {formatMoney(details.balance.netWorth)}
            </strong>
          </div>
        </div>
      }
    >
      <div className={styles.layout}>
        <section className={styles.awarenessSection}>
          <div className={styles.awarenessHeader}>
            <div>
              <span>金融意识</span>
              <strong>{formatPercent2(details.account.financialAwareness * 100)}</strong>
            </div>
            <div>
              <span>风险偏好</span>
              <strong>{formatPercent2(details.account.riskTolerance * 100)}</strong>
            </div>
            <div>
              <span>30日交易</span>
              <strong>{details.account.tradeCount30Days}</strong>
            </div>
          </div>
          <div className={styles.awarenessTrack}>
            <span
              className={styles.awarenessFill}
              style={{
                width: `${Math.min(100, details.account.financialAwareness * 100)}%`,
              }}
            />
          </div>
        </section>

        <section className={styles.balanceGrid}>
          <BalanceStat label="现金" value={details.balance.liquidCash} />
          <BalanceStat label="证券市值" value={details.balance.securitiesValue} />
          <BalanceStat label="房产净值" value={details.balance.homeEquity} />
          <BalanceStat label="车辆资产" value={details.balance.vehicleValue} />
          <BalanceStat label="负债" value={-details.balance.totalLiabilities} />
          <BalanceStat
            label="月结余"
            value={details.account.monthlyNet}
          />
        </section>

        <section className={styles.cashflowStrip}>
          <span>
            月收入 <strong>{formatMoney(details.account.monthlyIncome)}</strong>
          </span>
          <span>
            月支出 <strong>{formatMoney(details.account.monthlyExpense)}</strong>
          </span>
          <span>
            负债率{" "}
            <strong>{formatPercent2(details.balance.debtToAssetRatio * 100)}</strong>
          </span>
        </section>

        <nav className={styles.tabs}>
          <TabButton
            active={tab === "positions"}
            label={`持仓 ${details.positions.length}`}
            onClick={() => setTab("positions")}
          />
          <TabButton
            active={tab === "assets"}
            label="资产"
            onClick={() => setTab("assets")}
          />
          <TabButton
            active={tab === "cashflow"}
            label="收支"
            onClick={() => setTab("cashflow")}
          />
          <TabButton
            active={tab === "liabilities"}
            label="负债"
            onClick={() => setTab("liabilities")}
          />
          <TabButton
            active={tab === "trades"}
            label="交易"
            onClick={() => setTab("trades")}
          />
        </nav>

        <section className={styles.body}>
          <Scrollable vertical className={styles.scroll}>
            {tab === "positions" && (
              <PositionsTable positions={details.positions} />
            )}
            {tab === "assets" && <AssetsTable assets={details.assets} />}
            {tab === "cashflow" && <CashflowTable items={details.cashflow} />}
            {tab === "liabilities" && (
              <LiabilitiesTable items={details.liabilities} />
            )}
            {tab === "trades" && <TradesTable trades={details.trades} />}
          </Scrollable>
        </section>

        <footer className={styles.footer}>
          <span>{details.identity.householdName}</span>
          <span>{details.identity.homeName}</span>
          <span>{details.identity.hasFinancialAccount ? "账户活跃" : "未开户"}</span>
        </footer>
      </div>
    </Panel>
  );
};

const TabButton = ({
  active,
  label,
  onClick,
}: {
  active: boolean;
  label: string;
  onClick: () => void;
}) => (
  <button className={active ? styles.tabActive : ""} onClick={onClick}>
    {label}
  </button>
);

const BalanceStat = ({ label, value }: { label: string; value: number }) => (
  <div className={styles.balanceStat}>
    <span>{label}</span>
    <strong className={toneClass(value, styles)}>{formatMoney(value)}</strong>
  </div>
);

const PositionsTable = ({ positions }: { positions: CitizenPositionView[] }) => {
  if (positions.length === 0) {
    return <Empty label="暂无证券持仓" />;
  }

  return (
    <div className={styles.table}>
      <div className={`${styles.row} ${styles.positionRow} ${styles.head}`}>
        <span>合约</span>
        <span>方向</span>
        <span>数量</span>
        <span>开仓价</span>
        <span>现价</span>
        <span>市值</span>
        <span>盈亏</span>
      </div>
      {positions.map((position) => (
        <div
          className={`${styles.row} ${styles.positionRow}`}
          key={position.assetId}
        >
          <span className={styles.symbolCell}>
            <strong>{position.symbol}</strong>
            <small>{position.displayName}</small>
          </span>
          <span className={position.side === "long" ? styles.positive : styles.negative}>
            {position.side === "long" ? "多" : "空"}
          </span>
          <span>{position.quantity}</span>
          <span>{formatPrice(position.entryPrice)}</span>
          <span>{formatPrice(position.markPrice)}</span>
          <span>{formatMoney(position.marketValue)}</span>
          <span className={position.unrealizedPnl >= 0 ? styles.positive : styles.negative}>
            {formatSignedMoney(position.unrealizedPnl)}
          </span>
        </div>
      ))}
    </div>
  );
};

const AssetsTable = ({ assets }: { assets: CitizenAssetItem[] }) => (
  <div className={styles.table}>
    {assets.map((asset) => (
      <div className={`${styles.row} ${styles.simpleRow}`} key={asset.category + asset.label}>
        <span className={styles.cellLabel}>
          <strong>{asset.label}</strong>
          <small>{asset.category}</small>
        </span>
        <span>{formatMoney(asset.value)}</span>
      </div>
    ))}
  </div>
);

const CashflowTable = ({ items }: { items: CitizenCashflowItem[] }) => (
  <div className={styles.table}>
    {items.map((item) => (
      <div className={`${styles.row} ${styles.simpleRow}`} key={item.category + item.label}>
        <span className={styles.cellLabel}>
          <strong>{item.label}</strong>
          <small>{item.category}</small>
        </span>
        <span className={item.amount >= 0 ? styles.positive : styles.negative}>
          {formatSignedMoney(item.amount)}
        </span>
      </div>
    ))}
  </div>
);

const LiabilitiesTable = ({ items }: { items: CitizenLiabilityItem[] }) => (
  <div className={styles.table}>
    {items.map((item) => (
      <div className={`${styles.row} ${styles.liabilityRow}`} key={item.category + item.label}>
        <span className={styles.cellLabel}>
          <strong>{item.label}</strong>
          <small>{item.category}</small>
        </span>
        <span>{formatMoney(item.amount)}</span>
        <span>{formatPercent2(item.interestRate * 100)}</span>
      </div>
    ))}
  </div>
);

const TradesTable = ({ trades }: { trades: CitizenTradeView[] }) => (
  <div className={styles.table}>
    <div className={`${styles.row} ${styles.tradeRow} ${styles.head}`}>
      <span>日</span>
      <span>合约</span>
      <span>动作</span>
      <span>方向</span>
      <span>数量</span>
      <span>价格</span>
      <span>金额</span>
    </div>
    {trades.map((trade, index) => (
      <div className={`${styles.row} ${styles.tradeRow}`} key={`${trade.dayIndex}-${trade.symbol}-${index}`}>
        <span>{trade.dayIndex}</span>
        <strong>{trade.symbol}</strong>
        <span>{trade.action}</span>
        <span className={trade.side === "long" ? styles.positive : styles.negative}>
          {trade.side === "long" ? "多" : "空"}
        </span>
        <span>{trade.quantity}</span>
        <span>{formatPrice(trade.price)}</span>
        <span>{formatMoney(trade.amount)}</span>
      </div>
    ))}
  </div>
);

const Empty = ({ label }: { label: string }) => (
  <div className={styles.empty}>{label}</div>
);

/**
 * 千分位分组 / 金额 / 价格 / 百分比已收敛到 `shared/format`（四个模组 UI 共用一份）。
 * **不要用 `toLocaleString`**：cohtml 的 JS 引擎不支持带 options 的调用，
 * 会退化成 `toString()` 直接输出原始浮点（游戏内价格显示成
 * `45.97733997885384` 即由此而来）。本文件在顶部 import 时按既有名字取了别名。
 */

const toneClass = (value: number, classes: Record<string, string>) =>
  value >= 0 ? classes.positive : classes.negative;

/**
 * 错误边界：把市民面板的渲染错误限制在本组件内。
 *
 * 没有它时，面板内任何一次抛错都会让 React 卸载整棵 UI 树，
 * 游戏内表现为“点击市民后界面全部消失、无法继续游戏”。有了边界，
 * 最坏情况只是本面板不显示，游戏本体不受影响。
 *
 * 实现已收敛到 `shared/ErrorBoundary`（四个模组 UI 共用一份）；失败时仍渲染 null。
 */
const PanelErrorBoundary = ({ children }: { children?: React.ReactNode }) => (
  <ErrorBoundary tag="CitizenFinance">{children}</ErrorBoundary>
);

/**
 * 对外导出的市民金融面板。
 *
 * 通过 Portal 挂到 document.body：
 * 本机 cohtml 下 position:fixed 不会相对视口定位，组件是渲染在宿主容器里的；
 * 而所有人可用的 append 目标（GameBottomRight 等）都只是游戏主界面布局里的槽位，
 * 面板作为其子节点会被外层布局约束并裁切 —— 游戏内表现为“点击市民看不到持仓数据”。
 * 挂到文档根节点可以彻底跳出所有容器层级。
 */
export const CitizenFinancePanel = () => {
  const panel = (
    <PanelErrorBoundary>
      <CitizenFinancePanelInner />
    </PanelErrorBoundary>
  );

  const body = typeof document !== "undefined" ? document.body : null;
  if (!body) {
    return panel;
  }

  try {
    return createPortal(panel, body);
  } catch (error) {
    console.log("[CitizenFinance] portal to document.body failed, fallback inline: " + error);
    return panel;
  }
};
