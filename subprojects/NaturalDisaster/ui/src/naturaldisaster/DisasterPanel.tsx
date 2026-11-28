import { ReactNode, useEffect, useRef, useState } from "react";
import { useValue } from "cs2/api";

import { ErrorBoundary } from "shared/ErrorBoundary";
import { snapshotBinding } from "naturaldisaster/bindings";
import { Badge, Banner } from "naturaldisaster/Controls";
import { OffsetScroll } from "naturaldisaster/OffsetScroll";
import { DisasterSnapshot } from "naturaldisaster/types";
import { disasterPanel, disasterTabs, TabId } from "naturaldisaster/panelStore";
import { formatInteger } from "naturaldisaster/format";
import { KindsTab } from "naturaldisaster/KindsTab";
import { RandomTab } from "naturaldisaster/RandomTab";
import { RecordsTab } from "naturaldisaster/RecordsTab";
import { SettingsTab } from "naturaldisaster/SettingsTab";
import styles from "naturaldisaster/styles.css";

/** 面板到宿主顶部的距离（px），与 styles.css 的 .panel { top } 保持一致。 */
const PANEL_TOP = 56;

/** 面板到宿主底部的留白（px）。 */
const PANEL_BOTTOM = 24;

/** 面板高度上限：很高的窗口（4K）上也不要把面板拉成一根柱子。 */
const PANEL_MAX_HEIGHT = 1400;

/** 面板高度下限：再小就没有意义了。 */
const PANEL_MIN_HEIGHT = 340;

/** 内容区最小可视高度（px）。 */
const CONTENT_MIN_HEIGHT = 120;

/**
 * 测量兜底余量（px）：offsetTop / offsetHeight 与面板内 padding、边框之间的
 * 细微差值在这里吸收 —— 宁可少几像素，也不让面板伸出视口下沿。
 */
const MEASURE_SLACK = 26;

/** 未测量前的兜底内容高度（首帧用，避免闪一下 0 高度）。 */
const CONTENT_FALLBACK_HEIGHT = 320;

/** 重测间隔（ms）：cohtml 不保证派发 resize，主模组实测需要轮询兜底。 */
const MEASURE_INTERVAL = 300;

/**
 * 错误边界：**每个标签页各包一层**，并把 `error.stack` 与 `info.componentStack`
 * 写进日志 —— 否则面板坏了完全不知道坏在哪（主模组的惨痛教训）。
 *
 * 状态机与日志已收敛到 `shared/ErrorBoundary`；失败时的**视觉**仍用本面板的
 * `.banner + .bannerBad`（通过 fallback 传入，样式与文案零改动）。
 */
const TabBoundary = ({ name, children }: { name: string; children: ReactNode }) => (
  <ErrorBoundary
    tag="NaturalDisaster"
    label={"tab '" + name + "'"}
    fallback={(message) => (
      <div className={`${styles.banner} ${styles.bannerBad}`}>
        该标签页渲染失败：{message}
        <br />
        详细信息见 UI.log（已记录 error.stack 与 componentStack）。
      </div>
    )}
  >
    {children}
  </ErrorBoundary>
);

const TAB_LABELS: { id: TabId; label: string }[] = [
  { id: "kinds", label: "灾害" },
  { id: "random", label: "随机" },
  { id: "settings", label: "设置" },
  { id: "records", label: "记录" },
];

/** 面板主体（关闭时返回 null，避免常驻渲染开销）。 */
export const DisasterPanelHost = () => {
  const [open, setOpen] = useState<boolean>(disasterPanel.isOpen());
  const [tab, setTab] = useState<TabId>(disasterTabs.current());
  const snapshot = useValue(snapshotBinding) as DisasterSnapshot;

  const hostRef = useRef<any>(null);
  const panelRef = useRef<any>(null);
  const areaRef = useRef<any>(null);
  const footerRef = useRef<any>(null);

  const [panelHeight, setPanelHeight] = useState(0);
  const [contentMax, setContentMax] = useState(CONTENT_FALLBACK_HEIGHT);

  useEffect(() => {
    const unsubscribe = disasterPanel.subscribe((next) => setOpen(next));
    return () => {
      unsubscribe();
    };
  }, []);

  useEffect(() => {
    const unsubscribe = disasterTabs.subscribe((next) => setTab(next));
    return () => {
      unsubscribe();
    };
  }, []);

  /**
   * 测量面板与内容区的真实高度。
   *
   * 为什么必须测：面板高度 = 宿主高度 − 上下留白；内容区高度 =
   * 面板高度 − 内容区上方已占用的高度（标题 / 状态 / 提示条 / 页签）− 页脚。
   * 写死任何一个常量，都会在别的分辨率 / 别的语言 / 多出一条提示条时重新溢出 ——
   * 玩家报的"内容显示不全"根因就是**面板没有高度上限**，内容一长就伸出视口下沿。
   */
  useEffect(() => {
    if (!open) {
      return;
    }

    let cancelled = false;
    let timer: any = null;

    const measure = () => {
      if (cancelled) {
        return;
      }

      const host: any = hostRef.current;
      const panel: any = panelRef.current;
      const area: any = areaRef.current;
      const footer: any = footerRef.current;

      if (!host || !panel || !area) {
        return;
      }

      const hostHeight = host.clientHeight || host.offsetHeight || 0;
      if (!(hostHeight > 0)) {
        return;
      }

      const targetPanelHeight = Math.max(
        PANEL_MIN_HEIGHT,
        Math.min(PANEL_MAX_HEIGHT, hostHeight - PANEL_TOP - PANEL_BOTTOM),
      );

      setPanelHeight((current) => (current === targetPanelHeight ? current : targetPanelHeight));

      // 内容区顶部在**面板坐标系**里的位置（标题 + 状态 + 提示条 + 页签）。
      const areaTop = area.offsetTop || 0;
      const footerHeight = footer ? footer.offsetHeight || footer.clientHeight || 0 : 0;

      const budget = targetPanelHeight - areaTop - footerHeight - MEASURE_SLACK;
      const next = Math.max(CONTENT_MIN_HEIGHT, Math.round(budget));

      setContentMax((current) => (current === next ? current : next));
    };

    measure();
    timer = setInterval(measure, MEASURE_INTERVAL);

    return () => {
      cancelled = true;
      if (timer) {
        clearInterval(timer);
      }
    };
  }, [open, tab, snapshot.bridgeReady, snapshot.blockedReasonZh, snapshot.overridingMapSetting]);

  if (!open) {
    return null;
  }

  return (
    <div className={styles.host} ref={hostRef} data-nd="host">
      <div
        className={styles.panel}
        ref={panelRef}
        data-nd="panel"
        style={panelHeight > 0 ? { height: `${panelHeight}px` } : undefined}
      >
        <div className={styles.header}>
          <span className={styles.headerTitle}>自然灾害</span>
          <span className={styles.headerMeta}>
            {snapshot.cityName ? snapshot.cityName : "未载入城市"}
          </span>
          <Badge
            text={snapshot.enabled ? "总开关：开" : "总开关：关"}
            tone={snapshot.enabled ? "good" : "neutral"}
          />
          <Badge
            text={snapshot.mode === "random" ? "随机：开" : "随机：关"}
            tone={snapshot.mode === "random" ? "good" : "neutral"}
          />
          <span className={styles.headerSpacer} />
          <button
            className={styles.closeButton}
            data-nd="close"
            onClick={() => disasterPanel.close()}
          >
            ×
          </button>
        </div>

        <div className={styles.statusBar}>
          {snapshot.statusMessage ? snapshot.statusMessage : ""}
        </div>

        {snapshot.blockedReasonZh ? <Banner text={snapshot.blockedReasonZh} tone="bad" /> : null}

        {snapshot.overridingMapSetting ? (
          <Banner
            text="当前处于「覆盖地图设置」状态：本地图创建时关闭了自然灾害，但设置里允许手动触发。随机模式仍然尊重地图设置。"
            tone="warn"
          />
        ) : null}

        {!snapshot.bridgeReady ? (
          <Banner
            text="主模组（天际线金融交易所）未连接：灾害仍会真实发生，但不会推送市场冲击。"
            tone="info"
          />
        ) : !snapshot.bridgeCustomApiReady ? (
          <Banner
            text="主模组已连接，但没有参数化自定义事件入口：市场冲击会退化为它现有的目录事件（幅度由目录固定）。"
            tone="info"
          />
        ) : null}

        <div className={styles.tabBar}>
          {TAB_LABELS.map((entry) => (
            <button
              key={entry.id}
              className={`${styles.tabButton} ${
                entry.id === tab ? styles.tabButtonActive : ""
              }`}
              data-nd={"tab-" + entry.id}
              onClick={() => disasterTabs.set(entry.id)}
            >
              {entry.label}
            </button>
          ))}
        </div>

        {/*
          key={tab}：切页签时让 OffsetScroll **重新挂载** ⇒ 立刻重新量新内容高度。
          主模组踩过"500ms 内沿用上个页签高度导致被裁且不出滚动条"的坑，
          所以这里靠 key 强制重挂，而不是等轮询。
        */}
        <div className={styles.contentArea} ref={areaRef} data-nd="contentArea">
          <OffsetScroll key={tab} maxHeight={contentMax}>
            <TabBoundary name="kinds">
              {tab === "kinds" ? <KindsTab snapshot={snapshot} /> : null}
            </TabBoundary>
            <TabBoundary name="random">
              {tab === "random" ? <RandomTab snapshot={snapshot} /> : null}
            </TabBoundary>
            <TabBoundary name="settings">
              {tab === "settings" ? <SettingsTab snapshot={snapshot} /> : null}
            </TabBoundary>
            <TabBoundary name="records">
              {tab === "records" ? <RecordsTab snapshot={snapshot} /> : null}
            </TabBoundary>
          </OffsetScroll>
        </div>

        <div className={styles.footer} ref={footerRef}>
          <span>
            今日 {formatInteger(snapshot.triggersToday)} 次（手动{" "}
            {formatInteger(snapshot.manualToday)} / 随机 {formatInteger(snapshot.randomToday)}）
          </span>
          <span>累计 {formatInteger(snapshot.triggersTotal)} 次</span>
          <span>摧毁 {formatInteger(snapshot.destroyedTotal)} 处</span>
          <span>市场冲击 {formatInteger(snapshot.marketShocksTotal)} 次</span>
          <span>
            游戏自身灾害活动：{snapshot.gameActivityText ? snapshot.gameActivityText : "—"}
          </span>
        </div>
      </div>
    </div>
  );
};

/** 入口按钮（挂在 GameTopRight / UniversalModMenu 这类窄容器里）。 */
export const DisasterMenuEntry = () => {
  const [open, setOpen] = useState<boolean>(disasterPanel.isOpen());

  useEffect(() => {
    const unsubscribe = disasterPanel.subscribe((next) => setOpen(next));
    return () => {
      unsubscribe();
    };
  }, []);

  return (
    <button
      className={styles.entryButton}
      data-nd="entry"
      onClick={() => disasterPanel.toggle()}
    >
      {open ? "关闭自然灾害" : "自然灾害"}
    </button>
  );
};
