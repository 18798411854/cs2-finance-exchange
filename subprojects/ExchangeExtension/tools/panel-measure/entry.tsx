import React from "react";
import { createRoot } from "react-dom/client";

import { ExtensionPanelHost } from "extension/ExtensionPanel";
import { extensionPanel } from "extension/panelStore";
import styles from "extension/styles.css";

import { __setValues } from "./cs2-api-stub";
import { audit, Violation } from "./audit";
import {
  makeAbnormalDirectionSnapshot,
  makeAbnormalForecastEmptySnapshot,
  makeFullSnapshot,
  makeMainSnapshot,
  makeSparseSnapshot,
} from "./mock";

/**
 * 金融监管面板的**真渲染布局审查**（文字重合 / 挤压 / 排版不合理）。
 *
 * 三档真实视口（1280x800 / 1920x1080 / 2560x1600，由 measure.ps1 各起一次 Edge），
 * 逐页签用 getBoundingClientRect() 量真实像素，按 audit.ts 的四类规则判定。
 * 另外单独审「小窗口」模式（.panelCompact，固定 1600×1000）—— 它在窄屏上最容易溢出。
 */

interface Assertion {
  name: string;
  ok: boolean;
  detail: string;
}

const results: { violations: Violation[]; assertions: Assertion[]; scenarios: string[] } = {
  violations: [],
  assertions: [],
  scenarios: [],
};

const delay = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms));

const nextFrame = (): Promise<void> =>
  new Promise((resolve) => {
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

function assert(name: string, ok: boolean, detail: string): void {
  results.assertions.push({ name, ok, detail });
}

function q(selector: string): HTMLElement | null {
  return document.querySelector(selector) as HTMLElement | null;
}

function panelElement(): HTMLElement | null {
  return q("." + styles.panel);
}

function tabButtons(): HTMLElement[] {
  const bar = q("." + styles.tabBar);
  if (!bar) {
    return [];
  }
  return Array.from(bar.querySelectorAll("button")) as HTMLElement[];
}

function runAudit(scenario: string, panel: HTMLElement): void {
  const found = audit(document.body, {
    tier: window.innerWidth + "x" + window.innerHeight,
    scenario,
    panel,
  });
  for (const item of found) {
    results.violations.push(item);
  }
  results.scenarios.push(scenario);
}

async function applySnapshot(snapshot: unknown): Promise<void> {
  __setValues([
    { group: "ExchangeExtension", name: "snapshot", value: snapshot },
    { group: "FinanceExchange", name: "snapshot", value: makeMainSnapshot() },
  ]);
  await delay(600);
  await nextFrame();
}

/**
 * 「上市审批」页的**提议确认态**审查（玩法第一批 ③）。
 *
 * 为什么单独一段：默认渲染只有「改名」一个按钮，新增的「回购 / 增发」与它们的
 * 二次确认行（`.proposeConfirm` 占满整行、行要 flex-wrap）**根本不会被测到** ——
 * 而这些正是最容易把行撑破、把操作列挤扁的地方。这里真点一次「回购」，
 * 把确认态（按钮变「确认回购 / 取消」+ 下方一行黄字）也量一遍，然后点「取消」复原。
 */
async function runListingPropose(prefix: string): Promise<void> {
  const tab = tabButtons().filter((button) => (button.textContent || "").indexOf("上市") >= 0)[0];
  if (!tab) {
    assert(prefix + " 上市审批页签存在", false, "找不到上市审批页签");
    return;
  }

  tab.click();
  await delay(600);
  await nextFrame();

  const buyback = Array.from(document.querySelectorAll("button")).filter(
    (button) => ((button.textContent || "").trim() === "回购"),
  ) as HTMLElement[];
  assert(prefix + " 每行都有「回购」按钮", buyback.length > 0, "buttons=" + buyback.length);
  if (buyback.length === 0) {
    return;
  }

  buyback[0].click();
  await delay(500);
  await nextFrame();

  const panel = panelElement();
  if (!panel) {
    assert(prefix + " 确认态面板仍在渲染", false, "panel=null");
    return;
  }

  const confirm = Array.from(document.querySelectorAll("button")).filter(
    (button) => ((button.textContent || "").trim() === "确认回购"),
  ) as HTMLElement[];
  assert(prefix + " 点「回购」后出现「确认回购」", confirm.length === 1, "confirm=" + confirm.length);

  const hints = Array.from(document.querySelectorAll("." + styles.proposeConfirm)) as HTMLElement[];
  assert(prefix + " 确认提示占满整行", hints.length === 1, "hints=" + hints.length);

  // 比例档位（5% / 7% / 10%）必须都点了能选中：这是本轮新增的玩家输入，
  // 档位渲染不出来 = 主模组那句"比例由玩家给"落空。
  const percents = Array.from(document.querySelectorAll("." + styles.proposePercent)) as HTMLElement[];
  assert(prefix + " 比例档位有 3 个", percents.length === 3, "percents=" + percents.length);
  if (percents.length === 3) {
    percents[2].click();
    await delay(260);
    await nextFrame();
    const active = document.querySelectorAll("." + styles.proposePercentActive);
    assert(
      prefix + " 点「10%」后高亮跟着走",
      active.length === 1 && (active[0].textContent || "").indexOf("10") >= 0,
      "active=" + active.length + " text=" + ((active[0] && active[0].textContent) || ""),
    );
  }

  runAudit(prefix + "/listing:propose-confirm", panel);

  // 复原：点「取消」回到普通行（不留待确认状态给后面的场景）。
  const cancel = Array.from(document.querySelectorAll("button")).filter(
    (button) => ((button.textContent || "").trim() === "取消"),
  ) as HTMLElement[];
  if (cancel.length > 0) {
    cancel[0].click();
    await delay(300);
    await nextFrame();
  }
}

async function runTabs(prefix: string): Promise<void> {
  const count = tabButtons().length;
  assert(prefix + " 页签数量", count === 8, "tabs=" + count);
  for (let index = 0; index < count; index++) {
    const buttons = tabButtons();
    const button = buttons[index];
    if (!button) {
      assert(prefix + " 页签可点击 #" + index, false, "按钮缺失");
      continue;
    }
    button.click();
    await delay(500);
    await nextFrame();
    const label = (tabButtons()[index].textContent || "").replace(/\s+/g, "");
    const panel = panelElement();
    if (!panel) {
      assert(prefix + " 面板仍在渲染", false, "panel=null");
      return;
    }
    runAudit(prefix + "/tab:" + label, panel);
  }
}

/**
 * 截图模式：`index.html?shot=<mode>` 只渲染某个页签就停（不出审计结果）。
 *
 * 为什么单独一个模式：布局审查（measure.ps1）用 `--dump-dom` 读结果块，
 * 截图用 `msedge --screenshot` 抓视口 —— 两者的结束条件不同，混在一起会互相等。
 *
 * 用法：先用 webpack 出包，再
 *   `msedge --headless=new --window-size=1920,1080 --screenshot=xxx.png "index.html?shot=abnormal"`
 *
 * mode：
 *   risk             「风险警示」页
 *   abnormal         「股价异动」页，全部方向
 *   abnormal-up      只有上涨异动的数据 + 「上涨异动」筛选按下
 *   abnormal-down    只有下跌异动的数据 + 「下跌异动」筛选按下
 *   abnormal-modal   打开第一行的「异动公告」弹层（验证 ✕ / 关闭 按钮可见）
 *   abnormal-modal-auto  打开一行**没有下发公告正文**的弹层（验证界面自拼正文）
 *   abnormal-close-check 四个关闭入口（✕ / 底部关闭 / 遮罩 / Esc）的功能验证，结果写 #result
 *   abnormal-forecast     「股价异动」页顶部「异动预告」有临近标的（含「临近」标签）
 *   abnormal-forecast-empty  「异动预告」无临近标的（空态文案）
 */
const shotMode = (() => {
  try {
    return (new URLSearchParams(window.location.search).get("shot") || "").trim();
  } catch {
    return "";
  }
})();

/** 在容器里按文案点按钮（方向筛选按钮 = MiniButton）。 */
async function clickButtonWithText(root: ParentNode, text: string): Promise<boolean> {
  const buttons = Array.from(root.querySelectorAll("button")) as HTMLElement[];
  for (const button of buttons) {
    const label = (button.textContent || "").replace(/\s+/g, "");
    if (label.indexOf(text) >= 0) {
      button.click();
      await delay(700);
      await nextFrame();
      return true;
    }
  }
  return false;
}

/** 点第 index 行异动数据行 ⇒ 打开该股的异动公告弹层。 */
async function openAbnormalRow(index: number): Promise<boolean> {
  const rows = Array.from(document.querySelectorAll("." + styles.abnTableRow)) as HTMLElement[];
  const row = rows[index];
  if (!row) {
    return false;
  }

  row.click();
  await delay(900);
  await nextFrame();
  return true;
}

async function runShot(tabKeyword: string, variant: string): Promise<void> {
  const base =
    variant === "up"
      ? makeAbnormalDirectionSnapshot("up")
      : variant === "down"
        ? makeAbnormalDirectionSnapshot("down")
        : variant === "forecast-empty"
          ? makeAbnormalForecastEmptySnapshot()
          : makeFullSnapshot(false);

  await applySnapshot(base);
  extensionPanel.open();
  await delay(900);
  await nextFrame();

  const target = tabButtons().filter(
    (button) => (button.textContent || "").indexOf(tabKeyword) >= 0,
  )[0];
  if (!target) {
    throw new Error("截图模式找不到页签：" + tabKeyword);
  }

  target.click();
  await delay(900);
  await nextFrame();

  if (variant === "up" || variant === "down") {
    const clicked = await clickButtonWithText(document.body, variant === "up" ? "上涨异动" : "下跌异动");
    if (!clicked) {
      throw new Error("截图模式找不到方向筛选按钮：" + variant);
    }
  }

  if (variant === "modal") {
    const opened = await openAbnormalRow(0);
    if (!opened) {
      throw new Error("截图模式找不到异动数据行（无法打开公告弹层）");
    }
  }

  // 该行**没有**下发公告正文 ⇒ 验证界面自拼的公告同样排版正常。
  if (variant === "modal-auto") {
    const opened = await openAbnormalRow(5);
    if (!opened) {
      throw new Error("截图模式找不到第 6 行异动数据（无法打开自拼公告）");
    }
  }

  // 关闭入口功能验证：✕ / 底部「关闭」/ Esc / 点遮罩 —— 逐个打开再关掉，
  // 结果写进 #result（用 --dump-dom 读取），因为"关掉之后"的截图看不出差别。
  if (variant === "modal-close") {
    const modalOpen = () => !!document.querySelector("." + styles.abnModalOverlay);
    const clickInsideModal = (text: string) => {
      const layer = document.querySelector("." + styles.abnModalOverlay);
      if (!layer) {
        return false;
      }

      const buttons = Array.from(layer.querySelectorAll("button")) as HTMLElement[];
      for (const button of buttons) {
        const label = (button.textContent || "").replace(/\s+/g, "");
        const title = button.getAttribute("title") || "";
        if (label.indexOf(text) >= 0 || title.indexOf(text) >= 0) {
          button.click();
          return true;
        }
      }
      return false;
    };

    const steps: string[] = [];

    // ① 底部「关闭」
    await openAbnormalRow(0);
    const openedByRow = modalOpen();
    const clickedClose = clickInsideModal("关闭");
    await delay(500);
    steps.push("row-open=" + (openedByRow ? "yes" : "no"));
    steps.push("footer-close=" + (clickedClose && !modalOpen() ? "closed" : "STILL_OPEN"));

    // ② 右上角 ✕（title = 关闭公告）
    await openAbnormalRow(0);
    const clickedX = clickInsideModal("关闭公告");
    await delay(500);
    steps.push("x-close=" + (clickedX && !modalOpen() ? "closed" : "STILL_OPEN"));

    // ③ 点遮罩空白处
    await openAbnormalRow(0);
    const layer = document.querySelector("." + styles.abnModalOverlay) as HTMLElement | null;
    if (layer) {
      layer.click();
    }
    await delay(500);
    steps.push("backdrop-close=" + (!modalOpen() ? "closed" : "STILL_OPEN"));

    // ④ Esc
    await openAbnormalRow(0);
    try {
      document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
    } catch (error) {
      console.log("KeyboardEvent dispatch failed: " + error);
    }
    await delay(500);
    steps.push("esc-close=" + (!modalOpen() ? "closed" : "STILL_OPEN"));

    const result = q("#result") as HTMLElement;
    result.textContent = "CLOSE_CHECK " + steps.join(" ");
    return;
  }

  const result = q("#result") as HTMLElement;
  result.textContent = "SHOT_READY";
}

async function main(): Promise<void> {
  document.body.style.margin = "0";

  const rootElement = document.createElement("div");
  rootElement.id = "root";
  document.body.appendChild(rootElement);

  const root = createRoot(rootElement);
  root.render(React.createElement(ExtensionPanelHost, null));
  await delay(150);

  // ---------- 截图模式 ----------
  if (shotMode === "risk") {
    await runShot("风险警示", "");
    return;
  }

  if (shotMode === "abnormal") {
    await runShot("股价异动", "");
    return;
  }

  if (shotMode === "abnormal-up") {
    await runShot("股价异动", "up");
    return;
  }

  if (shotMode === "abnormal-down") {
    await runShot("股价异动", "down");
    return;
  }

  if (shotMode === "abnormal-modal") {
    await runShot("股价异动", "modal");
    return;
  }

  if (shotMode === "abnormal-modal-auto") {
    await runShot("股价异动", "modal-auto");
    return;
  }

  if (shotMode === "abnormal-forecast") {
    await runShot("股价异动", "");
    return;
  }

  if (shotMode === "abnormal-forecast-empty") {
    await runShot("股价异动", "forecast-empty");
    return;
  }

  // 功能验证（不出图）：把四个关闭入口逐个试一遍，结果写进 #result。
  if (shotMode === "abnormal-close-check") {
    await runShot("股价异动", "modal-close");
    return;
  }

  // ---------- 全屏 + 满数据 ----------
  await applySnapshot(makeFullSnapshot(false));
  extensionPanel.open();
  await delay(800);
  await nextFrame();
  assert("监管面板已渲染", !!panelElement(), "panel=" + (panelElement() ? "yes" : "no"));
  if (!panelElement()) {
    throw new Error("监管面板没有渲染：无法测量");
  }

  // ---- 预告表的**展示规则**也在这里断言一次（布局审查顺带把规则钉住）：
  //      只显示离触发 ≤5pp 的标的 + 已异动排最后 + 数据不足不进表。----
  const forecastTab = tabButtons().filter(
    (button) => (button.textContent || "").indexOf("股价异动") >= 0,
  )[0];
  if (forecastTab) {
    forecastTab.click();
    await delay(500);
    await nextFrame();
    const forecastRows = Array.from(
      document.querySelectorAll("." + styles.abnFcRow),
    ) as HTMLElement[];
    const codes = forecastRows.map((row) =>
      ((row.children[0] as HTMLElement).textContent || "").trim(),
    );
    assert(
      "预告行数（≤5pp 正常 + 已异动，太远/数据不足被过滤）",
      codes.length === 8,
      "rows=" + codes.length + " codes=" + codes.join(","),
    );
    assert("预告首行 = 最临近的 SKYB", codes[0] === "SKYB", "first=" + codes[0]);
    assert(
      "预告末行 = 已异动的 SKYM",
      codes[codes.length - 1] === "SKYM",
      "last=" + codes[codes.length - 1],
    );
    const nearTags = Array.from(
      document.querySelectorAll("." + styles.abnFcNear),
    ) as HTMLElement[];
    assert("「临近」标签出现 3 个", nearTags.length === 3, "near=" + nearTags.length);

    // 口径：windowDays = 5 的行必须被标成「5 日严重」+「⇒ 严重异动」，
    // 否则玩家会把 ±60% 口径误读成 ±20%（后果差一个停牌核查）。
    const fcTriggerCells = Array.from(
      document.querySelectorAll("." + styles.abnFcRow + " ." + styles.abnTriggerCell),
    ) as HTMLElement[];
    const severeTriggers = fcTriggerCells.filter(
      (cell) => (cell.textContent || "").indexOf("5 日严重") >= 0,
    );
    assert(
      "严重口径行标成「5 日严重」（含已异动那条）",
      severeTriggers.length === 3,
      "severe=" + severeTriggers.length,
    );
    const fcDistanceCells = Array.from(
      document.querySelectorAll("." + styles.abnFcRow + " ." + styles.abnFcUpCell),
    ) as HTMLElement[];
    const severeDistances = fcDistanceCells.filter(
      (cell) => (cell.textContent || "").indexOf("严重异动") >= 0,
    );
    assert(
      "严重口径行的距离写「⇒ 严重异动」",
      severeDistances.length === 2,
      "severeDistance=" + severeDistances.length,
    );
  }

  await runTabs("full");
  await runListingPropose("full");

  // ---------- 全屏 + 空数据 ----------
  await applySnapshot(makeSparseSnapshot());
  await delay(400);
  await runTabs("sparse");

  // ---------- 小窗口模式（.panelCompact 固定 1600×1000）+ 满数据 ----------
  await applySnapshot(makeFullSnapshot(true));
  await delay(600);
  await runTabs("compact");
  await runListingPropose("compact");

  const hardKinds = ["clipText", "spillText", "overlap", "verticalText", "overflowViewport", "zeroWidth"];
  const hard = results.violations.filter((item) => hardKinds.indexOf(item.kind) >= 0);
  assert("违规项总数为 0", hard.length === 0, "violations=" + hard.length);

  const payload = {
    tier: window.innerWidth + "x" + window.innerHeight,
    viewport: { width: window.innerWidth, height: window.innerHeight },
    assertions: results.assertions.length,
    failed: results.assertions.filter((item) => !item.ok).length,
    failures: results.assertions.filter((item) => !item.ok),
    scenarios: results.scenarios,
    violations: hard,
    diag: [] as any[],
    info: {
      ellipsis: results.violations.filter((item) => item.kind === "ellipsis").length,
      // 断言**名字**也发出来：只报"X 个失败"时，看到"全部通过"也没法确认某条断言真的跑过。
      assertNames: results.assertions.map((item) => item.name),
    },
    total: results.violations.length,
  };

  const result = q("#result") as HTMLElement;
  result.textContent = "MEASURE_RESULT " + JSON.stringify(payload);
}

main().catch((error) => {
  const result = q("#result") as HTMLElement;
  if (result) {
    result.textContent = "MEASURE_ERROR " + String(error && error.stack ? error.stack : error);
  }
});
