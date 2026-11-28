import React from "react";
import { createRoot } from "react-dom/client";

import { CitizenFinancePanel } from "citizen/CitizenFinancePanel";
import styles from "citizen/styles.css";

import { __setValues } from "./cs2-api-stub";
import { audit, Violation } from "./audit";
import { makeFullCitizen, makeSparseCitizen } from "./mock";

/**
 * 市民金融面板的**真渲染布局审查**（文字重合 / 挤压 / 排版不合理）。
 *
 * 在三档真实视口（1280x800 / 1920x1080 / 2560x1600，由 measure.ps1 各起一次 Edge）
 * 里用 getBoundingClientRect() 量真实像素，按 audit.ts 的四类规则判定。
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
  const nav = q("." + styles.tabs);
  if (!nav) {
    return [];
  }
  return Array.from(nav.querySelectorAll("button")) as HTMLElement[];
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

async function applyCitizen(snapshot: unknown): Promise<void> {
  __setValues([
    { group: "CitizenFinance", name: "selectedCitizen", value: snapshot },
    { group: "selectedInfo", name: "selectedEntity", value: { index: 7231, version: 2 } },
  ]);
  await delay(600);
  await nextFrame();
}

async function runTabs(prefix: string): Promise<void> {
  const count = tabButtons().length;
  assert(prefix + " 页签数量", count === 5, "tabs=" + count);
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

async function main(): Promise<void> {
  document.body.style.margin = "0";

  const rootElement = document.createElement("div");
  rootElement.id = "root";
  document.body.appendChild(rootElement);

  const root = createRoot(rootElement);
  root.render(React.createElement(CitizenFinancePanel, null));
  await delay(150);

  await applyCitizen(makeFullCitizen());
  const panel = panelElement();
  assert("市民面板已渲染", !!panel, "panel=" + (panel ? "yes" : "no"));
  if (!panel) {
    throw new Error("市民面板没有渲染：无法测量");
  }
  await runTabs("full");

  await applyCitizen(makeSparseCitizen());
  await delay(300);
  await runTabs("sparse");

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
    info: { ellipsis: results.violations.filter((item) => item.kind === "ellipsis").length },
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
