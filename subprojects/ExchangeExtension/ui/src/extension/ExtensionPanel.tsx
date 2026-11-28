import { useValue } from "cs2/api";
import { ReactNode, useEffect, useState } from "react";
import { createPortal } from "react-dom";

import { ErrorBoundary } from "shared/ErrorBoundary";
import { extensionPanel } from "./panelStore";
import { resetExtension, setMainSnapshotVisible, setPanelCompact, snapshotBinding } from "./bindings";
import { readSnapshot, RegulationSnapshot } from "./types";
import { RegulationTab } from "./RegulationTab";
import { RiskTab } from "./RiskTab";
import { AbnormalTab } from "./AbnormalTab";
import { PolicyTab } from "./PolicyTab";
import { InflationTab } from "./InflationTab";
import { ListingTab } from "./ListingTab";
import { LawTab } from "./LawTab";
import { MergerTab } from "./MergerTab";
import { formatInteger, safeNumber } from "./format";

import styles from "./styles.css";

/**
 * 「金融监管」面板。
 *
 * 挂载策略（本机 cohtml 唯一可靠的组合，见 docs\PLAYBOOK.md 第四节）：
 *   - 入口按钮：GameTopRight + UniversalModMenu（这两个容器很窄且会裁切，**只放按钮**）
 *   - 面板宿主：Game + createPortal(document.body)，portal 失败时 try/catch 回退直接渲染
 *   - 两者通过 panelStore 联动，面板**绝不要**挂在同一个窄容器里
 *
 * 面板尺寸 1180×760（max-width 96% / max-height 92%），左上角锚定：
 * cohtml 里 position:fixed 会退化成相对最近定位祖先，右锚定会被 body 宽度带偏，
 * left 锚点不会。所有可能超宽的容器都加了 max-width:100% 护栏。
 */

type TabKey =
  | "regulation"
  | "risk"
  | "abnormal"
  | "policy"
  | "inflation"
  | "listing"
  | "law"
  | "merger";

const TABS: { key: TabKey; label: string }[] = [
  { key: "regulation", label: "监管" },
  // ② 风险警示 / 退市 / 重组上市：从「监管」页拆出的**独立页签**（第 2 个）。
  { key: "risk", label: "风险警示" },
  // ③ 股价异动监管（上涨异动 + 下跌异动）：紧跟「风险警示」之后（第 3 个）。
  { key: "abnormal", label: "股价异动" },
  { key: "policy", label: "政策" },
  { key: "inflation", label: "通胀" },
  { key: "listing", label: "上市审批" },
  { key: "merger", label: "并购" },
  { key: "law", label: "法规" },
];

/**
 * 错误边界：面板渲染异常时给出可见提示，而不是让整个 UI 静默消失。
 * （主模组曾因为面板里的渲染异常导致整个 UI 消失，排查了很久。）
 *
 * 每个标签页各包一层，这样一个标签页坏掉不会让整个面板空白，
 * 而且能一眼看出是哪个页面出问题。
 *
 * 状态机与日志已收敛到 `shared/ErrorBoundary`；失败时的**视觉**仍用本面板的
 * `.errorBox / .errorTitle / .errorText`（通过 fallback 传入，样式零改动）。
 */
interface BoundaryProps {
  children: ReactNode;
  /** 出问题时显示的区域名，便于定位。 */
  label?: string;
}

const ExtensionErrorBoundary = ({ children, label }: BoundaryProps) => (
  <ErrorBoundary
    tag="ExchangeExtension"
    label={label}
    fallback={(message) => (
      <div className={styles.errorBox}>
        <div className={styles.errorTitle}>
          {label ? `${label}渲染失败` : "金融监管界面渲染失败"}
        </div>
        <div className={styles.errorText}>{message}</div>
      </div>
    )}
  >
    {children}
  </ErrorBoundary>
);

/** 顶部信息条 / 官方模组菜单里的入口按钮。文案与主模组「天际线金融交易所」明确区分。 */
export const ExtensionMenuEntry = () => {
  const [open, setOpen] = useState(extensionPanel.isOpen());

  useEffect(() => extensionPanel.subscribe(setOpen), []);

  return (
    <button
      className={`${styles.entryButton} ${open ? styles.entryButtonActive : ""}`}
      onClick={() => extensionPanel.toggle()}
      title="金融监管"
    >
      金融监管
    </button>
  );
};

/** 面板宿主：单独挂到全屏根节点，通过 portal 渲染到 body。 */
export const ExtensionPanelHost = () => {
  const [open, setOpen] = useState(extensionPanel.isOpen());
  // 契约 §十六 v2.1：小窗口模式（只影响外框尺寸，不改字号与数据）。
  const hostSnapshot: RegulationSnapshot = readSnapshot(useValue(snapshotBinding));

  useEffect(() => extensionPanel.subscribe(setOpen), []);

  if (!open) {
    return null;
  }

  const panel = (
    <div className={styles.overlay}>
      <div className={hostSnapshot.panelCompact ? `${styles.panel} ${styles.panelCompact}` : styles.panel}>
        <ExtensionErrorBoundary>
          <ExtensionPanelBody onClose={() => extensionPanel.close()} />
        </ExtensionErrorBoundary>
      </div>
    </div>
  );

  try {
    return createPortal(panel, document.body);
  } catch (error) {
    console.log("[ExchangeExtension] portal to document.body failed: " + error);
    return panel;
  }
};

/**
 * 诊断：把 C# 送上来的**原始**快照写进日志（每个 revision 只写一次）。
 *
 * 必须放在渲染期而不是 useEffect 里 —— 一旦渲染抛异常，effect 永远不会执行，
 * 而"渲染失败"恰恰就是最需要看到数据形状的时候（本模组就踩过这个坑：
 * 面板报渲染失败，但日志里没有任何数据可查）。
 */
let s_LastLoggedRevision = -2;

const logRawSnapshot = (raw: RegulationSnapshot | undefined) => {
  try {
    const revision = raw && typeof raw.revision === "number" ? raw.revision : -1;
    if (revision === s_LastLoggedRevision) {
      return;
    }

    s_LastLoggedRevision = revision;
    console.log(
      "[ExchangeExtension] snapshot revision=" +
        revision +
        " keys=" +
        (raw ? Object.keys(raw).join(",") : "(undefined)"),
    );
    console.log("[ExchangeExtension] snapshot json=" + JSON.stringify(raw).slice(0, 1800));
  } catch (error) {
    console.log("[ExchangeExtension] snapshot log failed: " + error);
  }
};

const ExtensionPanelBody = ({ onClose }: { onClose: () => void }) => {
  const [activeTab, setActiveTab] = useState<TabKey>("regulation");
  const rawSnapshot = useValue(snapshotBinding);
  const snapshot: RegulationSnapshot = readSnapshot(rawSnapshot);

  logRawSnapshot(rawSnapshot);

  // 面板打开期间让主模组持续推送主快照：并购页与「市民与机构持仓」卡都读它。
  // 不上报的话，主面板关着时主快照停止重建 ⇒ 点「批准」后界面一直停在旧提案（点了没反应）。
  useEffect(() => {
    setMainSnapshotVisible(true);
    return () => setMainSnapshotVisible(false);
  }, []);

  // 几何诊断：判断「是否真的溢出/偏移」的唯一可靠方式（面板挂载后延时打印一次）。
  useEffect(() => {
    console.log("[ExchangeExtension] panel opened");
    console.log(
      "[ExchangeExtension] viewport " +
        window.innerWidth +
        "x" +
        window.innerHeight +
        " dpr=" +
        window.devicePixelRatio,
    );

    const timer = setTimeout(() => {
      try {
        const element = document.querySelector("." + styles.panel);
        if (element) {
          const rect = element.getBoundingClientRect();
          console.log(
            "[ExchangeExtension] panelRect left=" +
              Math.round(rect.left) +
              " top=" +
              Math.round(rect.top) +
              " w=" +
              Math.round(rect.width) +
              " h=" +
              Math.round(rect.height) +
              " | bodyScrollW=" +
              document.body.scrollWidth +
              " innerW=" +
              window.innerWidth,
          );
        } else {
          console.log("[ExchangeExtension] panelRect unavailable");
        }
      } catch (error) {
        console.log("[ExchangeExtension] panelRect failed: " + error);
      }
    }, 600);

    return () => clearTimeout(timer);
  }, []);

  const handleTab = (key: TabKey) => {
    setActiveTab(key);
  };

  return (
    <>
      <div className={styles.topBar}>
        <div className={styles.topBarLeft}>
          <span className={styles.badge}>金</span>
          <div>
            <div className={styles.title}>金融监管</div>
            <div className={styles.subtitle}>
              {snapshot.statusMessage || "等待数据"}
              {` · revision ${formatInteger(snapshot.revision)}`}
            </div>
          </div>
        </div>
        <div className={styles.topBarRight}>
          <button
            className={styles.actionButton}
            onClick={() => setPanelCompact(!snapshot.panelCompact)}
          >
            {snapshot.panelCompact ? "全屏" : "小窗口"}
          </button>
          <button className={styles.actionButton} onClick={() => resetExtension()}>
            重置扩展
          </button>
          <button className={styles.closeButton} onClick={onClose}>
            ✕
          </button>
        </div>
      </div>

      {/* .tabBarScroll 只在窄视口（<1338px）里接管横向滚动，宽屏零变化；
          没有它，第 8 个页签会顶出 .panel 的 overflow:hidden 而点不到。 */}
      <div className={`${styles.tabBar} ${styles.tabBarScroll}`}>
        {TABS.map((tab) => (
          <button
            key={tab.key}
            className={
              activeTab === tab.key
                ? `${styles.tabButton} ${styles.tabButtonActive}`
                : styles.tabButton
            }
            onClick={() => handleTab(tab.key)}
          >
            <span className={styles.tabLabel}>{tab.label}</span>
            <span className={styles.tabCount}>{tabCount(tab.key, snapshot)}</span>
          </button>
        ))}
      </div>

      <div className={styles.content}>
        {activeTab === "regulation" ? (
          <ExtensionErrorBoundary label="监管页">
            <RegulationTab snapshot={snapshot} />
          </ExtensionErrorBoundary>
        ) : null}
        {activeTab === "risk" ? (
          <ExtensionErrorBoundary label="风险警示页">
            <RiskTab snapshot={snapshot} />
          </ExtensionErrorBoundary>
        ) : null}
        {activeTab === "abnormal" ? (
          <ExtensionErrorBoundary label="股价异动页">
            <AbnormalTab snapshot={snapshot} />
          </ExtensionErrorBoundary>
        ) : null}
        {activeTab === "policy" ? (
          <ExtensionErrorBoundary label="政策页">
            <PolicyTab snapshot={snapshot} />
          </ExtensionErrorBoundary>
        ) : null}
        {activeTab === "inflation" ? (
          <ExtensionErrorBoundary label="通胀页">
            <InflationTab snapshot={snapshot} />
          </ExtensionErrorBoundary>
        ) : null}
        {activeTab === "listing" ? (
          <ExtensionErrorBoundary label="上市审批页">
            <ListingTab snapshot={snapshot} />
          </ExtensionErrorBoundary>
        ) : null}
        {activeTab === "merger" ? (
          <ExtensionErrorBoundary label="并购页">
            <MergerTab />
          </ExtensionErrorBoundary>
        ) : null}
        {activeTab === "law" ? (
          <ExtensionErrorBoundary label="法规页">
            <LawTab snapshot={snapshot} />
          </ExtensionErrorBoundary>
        ) : null}
      </div>

      <div className={styles.footer}>
        <span className={styles.footerText}>
          金融监管子项目 · 执行能力由主模组「天际线金融交易所」提供
        </span>
      </div>
    </>
  );
};

/** 标签上的角标：让玩家不开页也能看到待办数量。 */
const tabCount = (key: TabKey, snapshot: RegulationSnapshot) => {
  if (key === "regulation") {
    const parts: string[] = [];
    if (snapshot.regulator.circuitBroken) {
      parts.push("熔断");
    }

    const suspended = Math.max(
      snapshot.regulator.suspendedCount,
      snapshot.regulator.suspended.length,
    );
    if (suspended > 0) {
      parts.push(`${formatInteger(suspended)} 停牌`);
    }

    return parts.join(" · ");
  }

  if (key === "policy") {
    return `${formatInteger(snapshot.policies.length)} 生效`;
  }

  if (key === "inflation") {
    return snapshot.inflation.level ? snapshot.inflation.level : "";
  }

  // 风险警示页角标：ST/*ST + 退市整理期的在办件数（0 时不显示角标）。
  if (key === "risk") {
    const warning = Math.max(0, Math.round(safeNumber(snapshot.risk.warningCount)));
    const delisting = Math.max(0, Math.round(safeNumber(snapshot.risk.delistingCount)));
    const total = warning + delisting;
    return total > 0 ? `${formatInteger(total)} 风险` : "";
  }

  // 股价异动页角标：**未解除**的异动只数（上涨 + 下跌都算；0 时不显示角标）。
  if (key === "abnormal") {
    const rows = snapshot.abnormal.rows || [];
    let unreleased = 0;
    for (let index = 0; index < rows.length; index++) {
      if (rows[index].released !== true) {
        unreleased += 1;
      }
    }

    return unreleased > 0 ? `${formatInteger(unreleased)} 异动` : "";
  }

  // 法规页角标：在押人数（0 时不显示角标）。safeNumber 兜底，避免 NaN 上屏。
  if (key === "law") {
    const jailedNow = Math.max(0, Math.round(safeNumber(snapshot.law.jailedNow)));
    return jailedNow > 0 ? `${formatInteger(jailedNow)} 在押` : "";
  }

  const pendingCount = snapshot.listings.pending.filter((item) => item.eligible === true).length;
  const total = snapshot.listings.pending.length;
  if (total <= 0) {
    return "";
  }

  return `${formatInteger(pendingCount)}/${formatInteger(total)} 待批`;
};
