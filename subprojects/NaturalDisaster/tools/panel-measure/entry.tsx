import React from "react";
import { createRoot } from "react-dom/client";

import { DisasterPanelHost } from "naturaldisaster/DisasterPanel";
import { disasterPanel, disasterTabs } from "naturaldisaster/panelStore";
import { __setSnapshot } from "./cs2-api-stub";
import { audit, Violation } from "./audit";
import { makeFullSnapshot, makeTinySnapshot } from "./mock";

/**
 * 面板溢出 / 滚动条的**真渲染**测量与断言。
 *
 * 为什么要有这个工具：玩家反馈"面板内容显示不全"。靠"按行高估算"判断溢出是猜测，
 * 这里把**真实组件**（含测量、OffsetScroll、标签页 key 重挂）挂进真正的 Chromium，
 * 用 `getBoundingClientRect()` 量出像素级数字，并对每个页签断言：
 *
 *   1. 面板不高于/不宽于宿主（2560x1600 / 1920x1080 两档）；
 *   2. 内容装得下 ⇒ **不出滚动条**；装不下 ⇒ **出滚动条**；
 *   3. **任何页签都不出现"内容被裁且无滚动条"**；
 *   4. 两端止位：拖到底 offset == 内容高 − 可视高，拖到顶 offset == 0；
 *   5. 内容变短后滚动条消失且偏移夹回 0；
 *   6. 拖动滚动条期间**行点击计数 = 0**（且轨道不与任何灾害行横向重叠）。
 *
 * 结果以 `MEASURE_RESULT {json}` 写到 #result，由 tools\panel-measure\measure.ps1 读取。
 */

const TABS = ["kinds", "random", "settings", "records"];

interface Assertion {
  name: string;
  ok: boolean;
  detail: string;
}

interface TabMeasurement {
  scenario: string;
  tab: string;
  stageW: number;
  stageH: number;
  panelH: number;
  panelBottom: number;
  panelRight: number;
  contentH: number;
  viewH: number;
  maxOffset: number;
  scrollbar: boolean;
  offset: number;
  trackLeft: number;
  viewportRight: number;
}

const results: { measurements: TabMeasurement[]; assertions: Assertion[]; violations: Violation[] } = {
  measurements: [],
  assertions: [],
  violations: [],
};

function assert(name: string, ok: boolean, detail: string): void {
  results.assertions.push({ name, ok, detail });
}

function delay(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

function nextFrame(): Promise<void> {
  // 兜底：headless 里 rAF 可能不派发（虚拟时间/合成器），绝不允许因此挂死。
  return new Promise((resolve) => {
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

function q(selector: string): HTMLElement | null {
  return document.querySelector(selector) as HTMLElement | null;
}

function rectOf(element: HTMLElement | null): { left: number; top: number; right: number; bottom: number; width: number; height: number } {
  if (!element) {
    return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 };
  }
  const r = element.getBoundingClientRect();
  return { left: r.left, top: r.top, right: r.right, bottom: r.bottom, width: r.width, height: r.height };
}

/** 读当前偏移（inline transform 是 React 写的 `translateY(-Npx)`）。 */
function readOffset(): number {
  const content = q('[data-nd="content"]');
  if (!content) {
    return 0;
  }
  const transform = content.style.transform || "";
  const match = /translateY\((-?[\d.]+)px\)/.exec(transform);
  if (!match) {
    return 0;
  }
  const value = parseFloat(match[1]);
  return Number.isFinite(value) ? -value : 0;
}

function readMaxOffset(): number {
  const content = q('[data-nd="content"]');
  const viewport = q('[data-nd="viewport"]');
  const contentH = content ? content.offsetHeight || content.scrollHeight || 0 : 0;
  const viewH = viewport ? viewport.clientHeight || viewport.offsetHeight || 0 : 0;
  return Math.max(0, contentH - viewH);
}

/** 在轨道上按下并拖到指定比例处，然后松开。 */
async function dragTrack(ratio: number): Promise<void> {
  const track = q('[data-nd="track"]');
  if (!track) {
    return;
  }
  const box = rectOf(track);
  const startY = box.top + box.height * 0.5;
  const endY = box.top + box.height * ratio;

  track.dispatchEvent(
    new MouseEvent("mousedown", { bubbles: true, cancelable: true, clientX: box.left + box.width * 0.5, clientY: startY, button: 0 }),
  );
  await nextFrame();

  window.dispatchEvent(new MouseEvent("mousemove", { bubbles: true, clientY: endY }));
  await nextFrame();

  window.dispatchEvent(new MouseEvent("mouseup", { bubbles: true, clientY: endY }));
  await nextFrame();
  await delay(60);
}

/** 行点击计数器：拖动滚动条期间必须是 0。 */
let s_RowClicks = 0;
function installRowClickCounter(): void {
  document.addEventListener(
    "click",
    (event) => {
      const target = event.target as HTMLElement | null;
      if (target && target.closest && target.closest('[data-nd^="kind-"]')) {
        s_RowClicks += 1;
      }
    },
    true,
  );
}

async function selectTab(tab: string): Promise<void> {
  const button = q('[data-nd="tab-' + tab + '"]');
  if (button) {
    button.click();
  }
  // 等 key={tab} 重挂 + OffsetScroll 读高度（它自己的轮询是 300ms）。
  await delay(420);
  await nextFrame();
}

async function measureTab(scenario: string, tab: string, expectOverflow: boolean | null): Promise<void> {
  await selectTab(tab);

  const stage = q("#stage") as HTMLElement;
  const panel = q('[data-nd="panel"]');
  const area = q('[data-nd="contentArea"]');
  const content = q('[data-nd="content"]');
  const viewport = q('[data-nd="viewport"]');
  const scrollbar = q('[data-nd="scrollbar"]');
  const track = q('[data-nd="track"]');

  const stageRect = rectOf(stage);
  const panelRect = rectOf(panel);
  const contentH = content ? content.offsetHeight || content.scrollHeight || 0 : 0;
  const viewH = viewport ? viewport.clientHeight || viewport.offsetHeight || 0 : 0;
  const maxOffset = readMaxOffset();
  const hasScrollbar = !!scrollbar;
  const offset = readOffset();

  const measurement: TabMeasurement = {
    scenario,
    tab,
    stageW: Math.round(stageRect.width),
    stageH: Math.round(stageRect.height),
    panelH: Math.round(panelRect.height),
    panelBottom: Math.round(panelRect.bottom - stageRect.top),
    panelRight: Math.round(panelRect.right - stageRect.left),
    contentH: Math.round(contentH),
    viewH: Math.round(viewH),
    maxOffset: Math.round(maxOffset),
    scrollbar: hasScrollbar,
    offset: Math.round(offset),
    trackLeft: Math.round(rectOf(track).left - stageRect.left),
    viewportRight: Math.round(rectOf(viewport).right - stageRect.left),
  };
  results.measurements.push(measurement);

  const tag = scenario + "/" + tab;

  // 1) 面板不得超出宿主（这正是"内容显示不全"的根因）
  assert(
    tag + " 面板不超出视口高度",
    measurement.panelBottom <= measurement.stageH + 1,
    "panelBottom=" + measurement.panelBottom + " stageH=" + measurement.stageH,
  );
  assert(
    tag + " 面板不超出视口宽度",
    measurement.panelRight <= measurement.stageW + 1,
    "panelRight=" + measurement.panelRight + " stageW=" + measurement.stageW,
  );

  // 2) "被裁且无滚动条" 绝对不允许
  const fits = contentH <= viewH + 4;
  assert(
    tag + " 不存在『内容被裁且无滚动条』",
    fits || hasScrollbar,
    "contentH=" + Math.round(contentH) + " viewH=" + Math.round(viewH) + " scrollbar=" + hasScrollbar,
  );

  // 3) 装得下 ⇒ 不出滚动条；装不下 ⇒ 出滚动条
  if (fits) {
    assert(tag + " 内容装得下 ⇒ 无滚动条", !hasScrollbar, "scrollbar=" + hasScrollbar);
    assert(tag + " 内容装得下 ⇒ 偏移为 0", Math.abs(offset) < 1, "offset=" + Math.round(offset));
    assert(tag + " 内容装得下 ⇒ 可视高=内容高", Math.abs(viewH - contentH) <= 4, "viewH=" + Math.round(viewH) + " contentH=" + Math.round(contentH));
  } else {
    assert(tag + " 内容装不下 ⇒ 出现滚动条", hasScrollbar, "contentH=" + Math.round(contentH) + " viewH=" + Math.round(viewH));
    assert(tag + " 可视高被限制在上限内", viewH <= contentH && viewH > 0, "viewH=" + Math.round(viewH));

    if (expectOverflow === true && maxOffset > 4) {
      // 4) 拖动是主路径：拖到底 ⇒ offset == maxOffset
      s_RowClicks = 0;
      await dragTrack(0.99);
      const bottom = readOffset();
      assert(
        tag + " 拖到底止位正确",
        Math.abs(bottom - maxOffset) <= 2,
        "offset=" + Math.round(bottom) + " maxOffset=" + Math.round(maxOffset),
      );

      // 5) 拖到顶 ⇒ 0
      await dragTrack(0.01);
      const top = readOffset();
      assert(tag + " 拖到顶止位正确", Math.abs(top) <= 2, "offset=" + Math.round(top));

      // 6) 拖动期间不得触发行点击 + 轨道不与内容横向重叠
      assert(tag + " 拖动期间行点击次数为 0", s_RowClicks === 0, "clicks=" + s_RowClicks);
      assert(
        tag + " 轨道在内容区右侧（不重叠）",
        measurement.trackLeft >= measurement.viewportRight - 1,
        "trackLeft=" + measurement.trackLeft + " viewportRight=" + measurement.viewportRight,
      );

      // 回到顶部，避免影响下一个页签
      await dragTrack(0.01);
    }
  }

  // area 只用于诊断（确认内容区确实夹在面板内）
  if (area) {
    const areaRect = rectOf(area);
    const areaBottom = areaRect.bottom - stageRect.top;
    assert(
      tag + " 内容区在面板内",
      areaBottom <= measurement.panelBottom + 1,
      "areaBottom=" + Math.round(areaBottom) + " panelBottom=" + measurement.panelBottom,
    );
  }

  // ---------- 文字重合 / 挤压 / 排版不合理的通用审查（audit.ts） ----------
  if (panel) {
    const stageElement = stage;
    const found = audit(stageElement, {
      tier: scenario.split("-")[0],
      scenario: scenario + "/" + tab,
      panel,
      // 嵌套 stage 模拟视口：真实窗口比 stage 大，页面级宽度检查在这里不适用。
      viewportWidth: Math.round(stageRect.width),
      viewportHeight: Math.round(stageRect.height),
      skipPageWidth: true,
    });
    for (const item of found) {
      results.violations.push(item);
    }
  }
}

async function runScenario(width: number, height: number, mockName: "full" | "tiny"): Promise<void> {
  const stage = q("#stage") as HTMLElement;
  stage.style.width = width + "px";
  stage.style.height = height + "px";

  __setSnapshot(mockName === "full" ? makeFullSnapshot() : makeTinySnapshot());

  // 面板要等它自己的测量轮询（300ms）跑一轮才会写入高度。
  await delay(900);
  await nextFrame();

  const scenario = width + "x" + height + "-" + mockName;
  for (let i = 0; i < TABS.length; i++) {
    await measureTab(scenario, TABS[i], true);
  }
}

async function main(): Promise<void> {
  const stage = q("#stage") as HTMLElement;
  stage.style.position = "relative";
  stage.style.overflow = "hidden";
  stage.style.width = "2560px";
  stage.style.height = "1600px";
  stage.style.background = "#2a3038";

  const rootElement = document.createElement("div");
  rootElement.id = "root";
  rootElement.style.position = "absolute";
  rootElement.style.top = "0";
  rootElement.style.left = "0";
  rootElement.style.width = "100%";
  rootElement.style.height = "100%";
  rootElement.style.pointerEvents = "auto";
  stage.appendChild(rootElement);

  installRowClickCounter();

  const root = createRoot(rootElement);
  root.render(React.createElement(DisasterPanelHost, null));

  await delay(200);
  disasterPanel.open();
  disasterTabs.set("kinds");
  await delay(900);

  await runScenario(2560, 1600, "full");
  await runScenario(1920, 1080, "full");
  await runScenario(1280, 800, "full");
  await runScenario(2560, 1600, "tiny");
  await runScenario(1920, 1080, "tiny");
  await runScenario(1280, 800, "tiny");

  const hardKinds = ["clipText", "spillText", "overlap", "verticalText", "overflowViewport", "zeroWidth"];
  const hard = results.violations.filter((item) => hardKinds.indexOf(item.kind) >= 0);
  assert("文字重合 / 挤压违规项总数为 0", hard.length === 0, "violations=" + hard.length);

  const failed = results.assertions.filter((item) => !item.ok);
  const payload = {
    assertions: results.assertions.length,
    failed: failed.length,
    failures: failed,
    measurements: results.measurements,
    violations: hard,
    info: { ellipsis: results.violations.filter((item) => item.kind === "ellipsis").length },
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
