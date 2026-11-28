import React from "react";
import { createRoot } from "react-dom/client";

import type { AssetQuote, ExchangeSnapshot } from "exchange/types";
import { ExchangePanelHost } from "exchange/ExchangeApp";
import { bankPanel } from "exchange/bankPanel";
import { exchangePanel } from "exchange/panelStore";
import styles from "exchange/styles.css";

import { __setValues, triggerLog } from "../panel-measure/cs2-api-stub";
import { buildingCenterSnapshot, makeFullSnapshot } from "../panel-measure/mock";

/**
 * 纯截图页（panel-measure 只 dump-dom，不产图，所以单独做一个"停住不动"的渲染页）：
 *  - 与 measure 用同一套 mock 快照 + 同一套真实组件 + 同一套 css-loader 哈希；
 *  - 渲染完成后不再切场景，便于 Edge --screenshot 取到确定的画面。
 *
 * 场景（query）：
 *   ?scene=main            主面板（默认，满数据，第一个页签）
 *   ?scene=main&tab=1      主面板 + 第 N 个页签
 *   ?scene=bank            市银行独立窗口
 *
 * 0.5.5 颜色线补充（只动工具，不动 UI 组件）：
 *   &dir=up|down|flat      造「当日涨跌」场景：只改快照**已有**字段
 *                          （price / previousClose / change / changePercent / candles），
 *                          不新增任何快照键。up=+10%、down=-3%、flat=0%。
 *   &period=分时|5分|日K    点击对应的周期按钮，用于验证分时线 / 蜡烛配色。
 *   &scroll=chart          把中栏滚到 K 线露出来（否则 1080 高度下 K 线在折叠线以下）。
 *   &scroll=sliders        保持默认位置（下单区滑块本来就在最底部，无需滚动）。
 *
 * 诊断：渲染完成后把「分时线计算色 / 关键矩形」写进 #shot-state（display:none），
 *       用 msedge --dump-dom 就能拿到可机读的证据。
 */

const params = new URLSearchParams(window.location.search);
const scene = params.get("scene") || "main";
const tabIndex = params.get("tab") ? parseInt(params.get("tab") as string, 10) : -1;
const dirParam = params.get("dir") || "";
const periodParam = params.get("period") || "";
const scrollParam = params.get("scroll") || "";
const lotsParam = params.get("lots") || "";
const doubleSubmitParam = params.get("doubleSubmit") || "";
/**
 * 数量单位验收（0.5.5「持仓数量按万显示」）：
 *   &positions=boundary  把前 3 笔持仓的数量改成三种边界（万 / 股 / 亿），
 *                        并给第 1 笔一个冻结量（验证「· 冻N」用同一个单位）。
 *                        只改**已有**字段（quantity / frozenQuantity），不加快照键。
 *   &focus=N             点第 N 笔持仓的合约名，把「持仓聚焦」卡片调出来。
 */
const positionsParam = params.get("positions") || "";
const focusParam = params.get("focus") || "";
/**
 * 平仓两步确认（0.6.4）取证参数：
 *   &closerow=N   点第 N 笔持仓行上的「平仓」⇒ 打开覆盖层（**只打开、不提交**）
 *   &closepct=P   在覆盖层的拖动条上按下 P（0~1）位置 ⇒ 模拟一次真实拖动
 *   &closeall=1   打开「全部平仓」的确认覆盖层（资金页签）
 *
 * 同时在 #shot-state 里输出**打开前的布局矩形**与**打开后的布局矩形**，
 * 用来机读证明覆盖层不占布局空间（表格 / 行高 / 下单区一个像素都不动）。
 */
const closeRowParam = params.get("closerow") || "";
const closePctParam = params.get("closepct") || "";
const closeAllParam = params.get("closeall") || "";

/** 覆盖层打开前后的布局矩形（shotState 里机读对比）。 */
let layoutBefore: unknown = null;
let layoutAfter: unknown = null;

/** 量一组「不允许被覆盖层影响」的矩形：表格 / 表头 / 前 4 行行高 / 下单区。 */
function measureTable(): unknown {
  const rectOf = (element: Element | null) => {
    if (!element) {
      return null;
    }
    const box = element.getBoundingClientRect();
    return {
      w: Math.round(box.width * 10) / 10,
      h: Math.round(box.height * 10) / 10,
      top: Math.round(box.top * 10) / 10,
    };
  };
  const rows = Array.from(document.querySelectorAll("." + styles.tableRow)) as Element[];
  return {
    table: rectOf(document.querySelector("." + styles.table) as Element | null),
    head: rectOf(document.querySelector("." + styles.tableHead) as Element | null),
    rowHeights: rows.slice(0, 4).map((row) => Math.round(row.getBoundingClientRect().height * 10) / 10),
    lastRowTop: rows.length > 0 ? rectOf(rows[rows.length - 1]) : null,
    orderBar: rectOf(document.querySelector("." + styles.orderBar) as Element | null),
    focusCard: rectOf(document.querySelector("." + styles.focusSection) as Element | null),
  };
}

/** 在平仓覆盖层的拖动条上「按下 → 移动 → 松手」（真实的鼠标事件，不是直接改 state）。 */
async function dragCloseTrack(pct: number): Promise<boolean> {
  const overlay = document.querySelector("." + styles.closeOverlay) as Element | null;
  if (!overlay) {
    return false;
  }
  const track = overlay.querySelector("." + styles.dragTrack) as HTMLElement | null;
  if (!track) {
    return false;
  }
  const box = track.getBoundingClientRect();
  const clientX = box.left + box.width * Math.max(0, Math.min(1, pct));
  const clientY = box.top + box.height / 2;
  track.dispatchEvent(new MouseEvent("mousedown", { bubbles: true, clientX, clientY }));
  await settle(150);
  window.dispatchEvent(new MouseEvent("mousemove", { bubbles: true, clientX, clientY }));
  await settle(150);
  window.dispatchEvent(new MouseEvent("mouseup", { bubbles: true, clientX, clientY }));
  await settle(260);
  return true;
}

const delay = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms));

async function settle(ms: number): Promise<void> {
  await delay(ms);
  await new Promise<void>((resolve) => {
    let done = false;
    const finish = () => {
      if (!done) {
        done = true;
        resolve();
      }
    };
    try {
      requestAnimationFrame(finish);
    } catch {
      finish();
    }
    setTimeout(finish, 60);
  });
}

/** 截图场景里固定用左栏第二个标的（默认选中项，标签 SKYH）。 */
const SHOT_ASSET_ID = "asset-1";

/**
 * 造「当日涨跌」场景。判定基准与界面一致：现价 vs 昨收（change / changePercent）。
 * 分时序列重写成一条走向当收盘价的走势，这样截图里线形与颜色语义不打架。
 */
function withDirection(snapshot: ExchangeSnapshot, direction: string): ExchangeSnapshot {
  if (!direction) {
    return snapshot;
  }
  const percent = direction === "up" ? 10 : direction === "down" ? -3 : 0;
  const assets = snapshot.assets.map((asset: AssetQuote) => {
    if (asset.id !== SHOT_ASSET_ID) {
      return asset;
    }
    const previousClose = asset.previousClose > 0 ? asset.previousClose : asset.price;
    const price = Math.round(previousClose * (1 + percent / 100) * 100) / 100;

    const ticks = 60;
    const candles: number[] = [];
    const candleTimes: number[] = [];
    let last = previousClose;
    for (let i = 0; i < ticks; i++) {
      const progress = (i + 1) / ticks;
      const target = previousClose + (price - previousClose) * progress;
      const wobble =
        Math.sin(i * 0.6) * previousClose * 0.0035 +
        Math.sin(i * 0.21) * previousClose * 0.002;
      const close = i === ticks - 1 ? price : target + wobble;
      const open = last;
      const high = Math.max(open, close) * 1.0015;
      const low = Math.min(open, close) * 0.9985;
      const volume = 1200 + ((i * 37 + 11) % 900);
      candles.push(
        Math.round(open * 100) / 100,
        Math.round(high * 100) / 100,
        Math.round(low * 100) / 100,
        Math.round(close * 100) / 100,
        volume,
      );
      candleTimes.push(742600 + i * 5);
      last = close;
    }

    return {
      ...asset,
      price,
      previousClose,
      change: Math.round((price - previousClose) * 100) / 100,
      changePercent: percent,
      bid: Math.round((price - 0.02) * 100) / 100,
      ask: Math.round((price + 0.02) * 100) / 100,
      sessionOpen: Math.round(previousClose * 100) / 100,
      sessionHigh: Math.round(Math.max(previousClose, price) * 1.004 * 100) / 100,
      sessionLow: Math.round(Math.min(previousClose, price) * 0.996 * 100) / 100,
      candles,
      candleTimes,
    } as AssetQuote;
  });
  return { ...snapshot, assets };
}

/**
 * 数量单位边界场景（&positions=boundary）：1 万股以下 / 万 / 亿 各一行。
 * 第 1 行带 12.00 万股冻结量，用来验证「· 冻N」与数量列使用同一个单位。
 * 只改**已有**字段（quantity / frozenQuantity），不新增任何快照键。
 */
function withBoundaryPositions(snapshot: ExchangeSnapshot): ExchangeSnapshot {
  const quantities = [1234567, 8500, 123456789];
  const positions = snapshot.positions
    .slice(0, quantities.length)
    .map((position, index) => ({
      ...position,
      quantity: quantities[index],
      frozenQuantity: index === 0 ? 120000 : undefined,
    }));
  return { ...snapshot, positions };
}

/** 点击全局页签序号；分组后仍沿用原来的 0~13 编号。 */
async function selectTab(index: number): Promise<void> {
  const groups = Array.from(
    document.querySelectorAll("." + styles.tabGroups + " button"),
  ) as HTMLElement[];
  const counts = groups.map((group) => {
    group.click();
    const bar = document.querySelector("." + styles.tabBar);
    return bar ? bar.querySelectorAll("button").length : 0;
  });
  let groupIndex = 0;
  while (groupIndex < counts.length - 1 && index >= counts[groupIndex]) {
    index -= counts[groupIndex];
    groupIndex += 1;
  }
  groups[groupIndex]?.click();
  await settle(100);
  const bar = document.querySelector("." + styles.tabBar) as HTMLElement | null;
  const buttons = bar ? (Array.from(bar.querySelectorAll("button")) as HTMLElement[]) : [];
  if (buttons[index]) {
    buttons[index].click();
    await settle(600);
  }
}

/** 点击周期条上的「分时 / 5分 / … / 日K / 周K」。 */
async function selectPeriod(label: string): Promise<boolean> {
  const buttons = Array.from(
    document.querySelectorAll("." + styles.periodButton),
  ) as HTMLElement[];
  for (const button of buttons) {
    if ((button.textContent || "").trim() === label) {
      button.click();
      await settle(500);
      return true;
    }
  }
  return false;
}

/**
 * 中栏是 OffsetScroll（transform 位移，不靠 scrollTop），所以用它的 ▼ 按钮翻到 K 线：
 * 每点一次读一次 svg 的 rect.top，直到 K 线顶端露到面板顶部附近为止。
 */
async function scrollToChart(): Promise<void> {
  const center = document.querySelector("." + styles.colCenter) as HTMLElement | null;
  if (!center) {
    return;
  }
  const arrows = (Array.from(center.querySelectorAll("button")) as HTMLElement[]).filter(
    (button) => (button.textContent || "").trim() === "▼",
  );
  const down = arrows[0];
  const svgTop = () => {
    const svg = document.querySelector("." + styles.candleSvg) as HTMLElement | null;
    return svg ? svg.getBoundingClientRect().top : -1;
  };
  for (let i = 0; i < 14; i++) {
    const top = svgTop();
    if (top >= 0 && top <= 110) {
      return;
    }
    if (!down) {
      return;
    }
    down.click();
    await settle(220);
  }
}

/** 机读证据：分时线计算色 + 关键矩形（不改任何东西，只读）。 */
function shotState(): string {
  const line = document.querySelector("." + styles.closeLine) as Element | null;
  const area = document.querySelector("." + styles.closeArea) as Element | null;
  const svg = document.querySelector("." + styles.candleSvg) as Element | null;
  const track = document.querySelector("." + styles.dragTrack) as Element | null;
  const fill = document.querySelector("." + styles.dragFill) as Element | null;
  const thumb = document.querySelector("." + styles.dragThumb) as Element | null;
  const read = (element: Element | null, props: string[]) => {
    if (!element) {
      return null;
    }
    const computed = window.getComputedStyle(element);
    const box = element.getBoundingClientRect();
    const out: Record<string, unknown> = {
      className: element.getAttribute("class") || "",
      rect: {
        w: Math.round(box.width * 10) / 10,
        h: Math.round(box.height * 10) / 10,
        top: Math.round(box.top * 10) / 10,
      },
    };
    for (const prop of props) {
      out[prop] = computed.getPropertyValue(prop);
    }
    return out;
  };
  return JSON.stringify({
    scene,
    tab: tabIndex,
    dir: dirParam,
    period: periodParam,
    scroll: scrollParam,
    orderTriggers: triggerLog.filter((entry) => entry.name === "placeOrder"),
    line: read(line, ["stroke", "stroke-width", "fill"]),
    area: read(area, ["fill", "stroke"]),
    svg: read(svg, []),
    track: read(track, ["background-color", "border-top-color", "border-top-width"]),
    fill: read(fill, ["background-color"]),
    thumb: read(thumb, ["background-color", "border-top-color"]),
    // 手续费手动输入（v0.5.5）：输入框里的值 / 行内红字 / 已保存提示 / 边框色。
    fees: {
      inputs: (Array.from(document.querySelectorAll("." + styles.feeInput)) as HTMLInputElement[]).map(
        (element) => element.value,
      ),
      confirmButtons: document.querySelectorAll("." + styles.feeConfirm).length,
      presetButtons: document.querySelectorAll("." + styles.feePreset).length,
      stepButtons: document.querySelectorAll("." + styles.feeButton).length,
      errors: (Array.from(document.querySelectorAll("." + styles.feeError)) as HTMLElement[]).map(
        (element) => (element.textContent || "").trim(),
      ),
      saved: (Array.from(document.querySelectorAll("." + styles.feeSaved)) as HTMLElement[]).map(
        (element) => (element.textContent || "").trim(),
      ),
      firstInput: read(
        (document.querySelectorAll("." + styles.feeInput)[0] as Element) || null,
        ["border-top-color", "font-size", "background-color", "color"],
      ),
    },
    // 滚动诊断：哪些容器真的能滚（截图页要据此把手续费区露出来）。
    scrollables: (Array.from(document.querySelectorAll("div")) as HTMLElement[])
      .filter((element) => element.scrollHeight - element.clientHeight > 20)
      .slice(0, 8)
      .map((element) => ({
        cls: element.getAttribute("class") || "",
        scrollTop: element.scrollTop,
        scrollHeight: element.scrollHeight,
        clientHeight: element.clientHeight,
      })),
    // 平仓两步确认（0.6.4）：覆盖层是否存在、拖动条 / 确认按钮的文案与几何、
    // 以及「打开前 / 打开后」的布局矩形（两者必须逐位相同 ⇒ 覆盖层不占布局空间）。
    close: (() => {
      const overlay = document.querySelector("." + styles.closeOverlay) as Element | null;
      const note = (selector: string) =>
        Array.from(document.querySelectorAll(selector) as unknown as Element[]).map((element) =>
          (element.textContent || "").trim(),
        );
      return {
        open: overlay !== null,
        buttons: note("." + styles.closeOverlay + " button"),
        notes: note("." + styles.closeOverlay + " ." + styles.closeCardNote),
        overlayClass: overlay ? overlay.getAttribute("class") || "" : "",
        track: read((overlay ? overlay.querySelector("." + styles.dragTrack) : null) as Element | null, [
          "background-color",
          "border-top-color",
        ]),
        fill: read((overlay ? overlay.querySelector("." + styles.dragFill) : null) as Element | null, [
          "background-color",
        ]),
        thumb: read((overlay ? overlay.querySelector("." + styles.dragThumb) : null) as Element | null, [
          "background-color",
        ]),
        layoutBefore,
        layoutAfter,
      };
    })(),
  });
}

/**
 * 在手续费输入框里"打字"。
 *
 * React 是**受控 input**：直接改 `input.value` 不会触发 onChange
 * （React 用自己的 value tracker 比对）。必须走原生 value setter + 派发 input 事件，
 * 这是 React 16/17/18 通用的模拟输入方式。
 */
async function typeFeeText(text: string): Promise<boolean> {
  const input = document.querySelector("." + styles.feeInput) as HTMLInputElement | null;
  if (!input) {
    return false;
  }

  const descriptor = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value");
  if (descriptor && descriptor.set) {
    descriptor.set.call(input, text);
  } else {
    input.value = text;
  }
  input.dispatchEvent(new Event("input", { bubbles: true }));
  await settle(150);
  return true;
}

/** 点第一个「确定」按钮（玩家费率那一行），触发校验。 */
async function clickFeeConfirm(): Promise<boolean> {
  const button = document.querySelector("." + styles.feeConfirm) as HTMLElement | null;
  if (!button) {
    return false;
  }
  button.click();
  await settle(200);
  return true;
}

/**
 * 把「手续费设置」露出来：从它往上找**真正能滚**的祖先容器
 * （`.tabBody` 是 `overflow-y: auto`，但实际撑开/裁剪的可能是另一层）。
 * 截图页跑在真 Chromium 里（不是 cohtml），因此可以直接改 scrollTop。
 */
async function scrollToFeeSection(): Promise<boolean> {
  const section = document.querySelector("." + styles.feeSection) as HTMLElement | null;
  if (!section) {
    return false;
  }

  let node: HTMLElement | null = section.parentElement;
  while (node) {
    if (node.scrollHeight - node.clientHeight > 20) {
      const delta = section.getBoundingClientRect().top - node.getBoundingClientRect().top;
      node.scrollTop = node.scrollTop + delta - 8;
      await settle(250);
      return true;
    }
    node = node.parentElement;
  }

  // 没有任何可滚动祖先 ⇒ 内容被上层裁剪，改用更高的窗口截图（见调用处的说明）。
  return false;
}

async function main(): Promise<void> {
  document.body.style.margin = "0";
  document.body.style.background = "#14181c";

  const rootElement = document.createElement("div");
  rootElement.id = "root";
  document.body.appendChild(rootElement);

  let shotSnapshot = withDirection(makeFullSnapshot(), dirParam);
  if (positionsParam) {
    shotSnapshot = withBoundaryPositions(shotSnapshot);
  }
  // 手续费取证图（v0.5.5）：玩家费率**固定 0**（只读展示），只有市民费率可输入，
  // 因此这里给市民费率一个非 0 的值；玩家费率保持 0 以免截图自相矛盾。
  if (scene === "fee" || scene === "feesaved" || scene === "feeerror" || scene === "feealpha") {
    shotSnapshot.tradingFeePercent = 0;
    shotSnapshot.citizenFeePercent = 0.15;
  }

  __setValues([
    { group: "FinanceExchange", name: "snapshot", value: shotSnapshot },
    { group: "FinanceExchange", name: "smallWindowMode", value: false },
    { group: "FinanceExchange", name: "uiScalePercent", value: 100 },
    { group: "FinanceExchange", name: "onboardingCompleted", value: scene !== "guide" },
    { group: "ExchangeBuilding", name: "snapshot", value: buildingCenterSnapshot },
  ]);

  createRoot(rootElement).render(React.createElement(ExchangePanelHost, null));
  await settle(200);

  exchangePanel.open();
  await settle(900);

  if (tabIndex >= 0) {
    await selectTab(tabIndex);
  }

  if (scene === "advanced") {
    await selectTab(5);
    const summary = document.querySelector("." + styles.featureGuide + " summary") as HTMLElement | null;
    summary?.click();
    await settle(650);
  }

  if (lotsParam && tabIndex === 7) {
    const requested = Math.max(1, Math.min(99, parseInt(lotsParam, 10) || 1));
    const label = Array.from(document.querySelectorAll("span")).find(
      (item) => (item.textContent || "").trim() === "张数"
        && item.parentElement?.querySelectorAll("button").length === 2,
    );
    const plus = label?.parentElement?.querySelectorAll("button")[1] as HTMLElement | undefined;
    for (let i = 1; i < requested && plus; i++) {
      plus.click();
      await settle(40);
    }
  }

  // 聚焦第 N 笔持仓（&focus=N）：点合约名即可调出「持仓聚焦」卡片。
  if (focusParam) {
    const rowIndex = parseInt(focusParam, 10);
    const names = Array.from(
      document.querySelectorAll("." + styles.clickableName),
    ) as HTMLElement[];
    if (names[rowIndex]) {
      names[rowIndex].click();
      await settle(500);
    }
  }

  if (periodParam) {
    await selectPeriod(periodParam);
  }

  // 手续费设置区在「资金」页签（TABS 第 4 项，index 3）。
  if (
    scene === "fee" ||
    scene === "feesaved" ||
    scene === "feeerror" ||
    scene === "feealpha"
  ) {
    await selectTab(3);
    await scrollToFeeSection();
    if (scene === "feesaved") {
      // 合法值 ⇒ 提交后行内显示「已保存」。
      await typeFeeText("0.03");
      await clickFeeConfirm();
    } else if (scene === "feeerror") {
      // 超范围 ⇒ 行内红字，不提交（报错态之一）。
      await typeFeeText("10");
      await clickFeeConfirm();
    } else if (scene === "feealpha") {
      // 字母 ⇒ 行内红字「只接受数字与小数点」，不提交（报错态之二）。
      await typeFeeText("abc");
      await clickFeeConfirm();
    }
    await settle(300);
  }

  if (doubleSubmitParam) {
    const sideButtons = document.querySelectorAll("." + styles.sideSwitch + " button");
    const sellButton = sideButtons[1] as HTMLElement | undefined;
    sellButton?.click();
    await settle(150);
    const submit = Array.from(
      document.querySelectorAll("." + styles.orderBar + " ." + styles.submitButton),
    ).find((button) => !(button as HTMLButtonElement).disabled) as HTMLButtonElement | undefined;
    if (submit) {
      submit.click();
      submit.click();
      await settle(150);
    }
  }

  if (scrollParam === "chart") {
    await scrollToChart();
    await settle(400);
  }

  // 平仓两步确认（0.6.4）：点某一行的「平仓」⇒ 覆盖层出现 ⇒ 拖动条拖到指定比例。
  // 打开前 / 打开后各量一次布局，用同一份 #shot-state 证明几何零改动。
  if (closeRowParam) {
    await selectTab(0);
    layoutBefore = measureTable();
    const closeButtons = Array.from(
      document.querySelectorAll("." + styles.closeCell),
    ) as HTMLElement[];
    const target = closeButtons[parseInt(closeRowParam, 10)];
    if (target) {
      target.click();
      await settle(650);
    }
    const pct = closePctParam ? parseFloat(closePctParam) : NaN;
    if (Number.isFinite(pct)) {
      await dragCloseTrack(pct);
    }
    layoutAfter = measureTable();
  }

  // 「全部平仓」的确认覆盖层（资金页签，TABS 第 4 项 = index 3）。
  if (closeAllParam) {
    await selectTab(3);
    const closeAllButton = document.querySelector(
      "." + styles.accountActions + " button",
    ) as HTMLElement | null;
    if (closeAllButton) {
      closeAllButton.click();
      await settle(500);
    }
  }

  if (scene === "bank") {
    bankPanel.open();
    await settle(900);
  }

  // 供调试：确认页面确实渲染到了预期状态。
  document.title = "SHOT_READY";
  const marker = document.createElement("pre");
  marker.id = "shot-state";
  marker.style.display = "none";
  marker.textContent = shotState();
  document.body.appendChild(marker);
}

main().catch((error) => {
  const pre = document.createElement("pre");
  pre.id = "shot-error";
  pre.textContent = "SHOT_ERROR " + String(error && error.stack ? error.stack : error);
  document.body.appendChild(pre);
  document.title = "SHOT_ERROR";
});
