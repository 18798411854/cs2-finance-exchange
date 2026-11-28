/*
 * Offline reproduction harness for the ExchangeExtension panel.
 *
 * The built bundle takes React / ReactDOM / cs2/api from `window` and contains
 * no import statements, so it can be loaded in Node with stubs.
 *
 * Two axes are exercised:
 *   - every tab (by patching the default tab key in a copy of the bundle, so the
 *     server render actually reaches that tab's component)
 *   - a range of snapshot shapes, including the "C# has not implemented the new
 *     fields yet" state that really happens mid-development
 *
 * This catches render-time defects without launching the game. It does NOT catch
 * cohtml-specific DOM behaviour (that is how the native <select> crash slipped
 * through), so it complements - never replaces - the in-game check.
 *
 * Usage: node panel-repro.cjs <bundle.mjs> [reactDir]
 */
const fs = require("fs");
const path = require("path");
const os = require("os");

const bundlePath = process.argv[2];
const reactDir = process.argv[3] || path.resolve(__dirname, "..", "..", "..", "ui", "node_modules");

if (!bundlePath) {
  console.error("usage: node panel-repro.cjs <bundle.mjs> [reactDir]");
  process.exit(2);
}

const React = require(path.join(reactDir, "react"));
const Server = require(path.join(reactDir, "react-dom/server"));

const source = fs.readFileSync(bundlePath, "utf8");

const apiStub = {
  bindValue: () => ({ __binding: true }),
  trigger: () => undefined,
  useValue: () => currentSnapshot,
  useSharedValue: () => currentSnapshot,
  useValueOrDefault: () => currentSnapshot,
};

let currentSnapshot = undefined;

globalThis.window = globalThis;
globalThis.React = React;
globalThis.ReactDOM = { createPortal: (node) => node, render: () => undefined };
window["cs2/api"] = apiStub;
window["cs2/modding"] = {};
window["cs2/l10n"] = { useLocalization: () => ({ translate: () => undefined }) };
window["cs2/ui"] = {};
window["cohtml/cohtml"] = {};
globalThis.document = {
  body: {},
  querySelector: () => null,
  createElement: () => ({ style: {} }),
};

const base = {
  revision: 0,
  statusMessage: "",
  inflation: { index: 0, pressure: 0, injected: 0, drained: 0, net: 0, level: "" },
  regulator: {
    priceLimitPercent: 10,
    leverageCap: 20,
    stampDutyPercent: 0.05,
    circuitBreakerThreshold: 5,
    circuitBroken: false,
    circuitBrokenUntilDay: -1,
    suspendedCount: 0,
    suspended: [],
    collectedTotal: 0,
    alertCount: 0,
  },
  policies: [],
  listings: { ipoOpen: true, threshold: 200, pending: [], listed: [] },
};

const lawFull = {
  enabled: true,
  crackdownActive: false,
  suspicionThreshold: 70,
  jailDays: 30,
  confiscationPercent: 100,
  scannedToday: 240,
  convictedTotal: 12,
  jailedNow: 5,
  confiscatedTotal: 1284000,
  lastSweepDay: 741888,
  articles: [
    { id: "excessive_trading", name: "禁止过度投机", summary: "成交量与家庭财产异常", enabled: true },
    { id: "hoarding", name: "禁止囤积居奇", summary: "持仓集中度过高", enabled: false },
  ],
  convicted: [
    {
      citizenId: "c-1042",
      name: "张三",
      articleId: "excessive_trading",
      articleName: "禁止过度投机",
      suspicion: 92.5,
      jailDays: 42,
      confiscated: 386000,
      householdResources: 386000,
      dayIndex: 741888,
      released: false,
    },
    {
      citizenId: "c-2087",
      name: "李四",
      articleId: "hoarding",
      articleName: "禁止囤积居奇",
      suspicion: 74,
      jailDays: 26,
      confiscated: 152400,
      householdResources: 152400,
      dayIndex: 741880,
      released: true,
    },
  ],
};

const populated = Object.assign({}, base, {
  revision: 42,
  statusMessage: "运行中",
  inflation: { index: 268, pressure: 84, injected: 3250000, drained: 940000, net: 2310000, level: "严重" },
  regulator: Object.assign({}, base.regulator, {
    circuitBroken: true,
    circuitBrokenUntilDay: 741890,
    suspendedCount: 1,
    suspended: [{ assetId: "LEGIT", symbol: "LEGIT", reason: "异常波动", dayIndex: 741888 }],
    collectedTotal: 940000,
    alertCount: 9,
  }),
  policies: [
    { id: "stamp_hike", name: "上调印花税", summary: "提高交易成本", remainingDays: 3, totalDays: 6, direction: "tight" },
  ],
  listings: {
    ipoOpen: false,
    threshold: 200,
    pending: [
      { companyId: "c1", name: "本市第 12 家办公企业", sector: "办公", scale: 340, employees: 210, suggestedSymbol: "LCL1", suggestedPrice: 41.5, eligible: true, reason: "" },
    ],
    listed: [{ companyId: "c0", symbol: "LCL0", name: "本市第 3 家工业企业", dayIndex: 741800, price: 55.25, changePercent: 1.35 }],
  },
});

const shapes = {
  "undefined (binding default)": undefined,
  "empty snapshot": base,
  "missing inflation": Object.assign({}, base, { inflation: undefined }),
  "missing regulator": Object.assign({}, base, { regulator: undefined }),
  "missing policies": Object.assign({}, base, { policies: undefined }),
  "missing listings": Object.assign({}, base, { listings: undefined }),
  "everything populated, law MISSING": populated,
  "law present, arrays undefined": Object.assign({}, populated, {
    law: Object.assign({}, lawFull, { articles: undefined, convicted: undefined }),
  }),
  "law present, arrays null": Object.assign({}, populated, {
    law: Object.assign({}, lawFull, { articles: null, convicted: null }),
  }),
  "law numbers as strings": Object.assign({}, populated, {
    law: Object.assign({}, lawFull, {
      suspicionThreshold: "70",
      jailDays: null,
      confiscationPercent: undefined,
      jailedNow: NaN,
    }),
  }),
  "law FULLY populated": Object.assign({}, populated, { law: lawFull }),
  "compact panel (panelCompact=true)": Object.assign({}, populated, { law: lawFull, panelCompact: true }),
  "law with empty lists": Object.assign({}, populated, {
    law: Object.assign({}, lawFull, { articles: [], convicted: [], jailedNow: 0, convictedTotal: 0 }),
  }),
};

const tabs = ["regulation", "policy", "inflation", "listing", "law", "risk"];

// =====================================================================
// 「风险警示」页签的结构断言（退市口径 / 按钮门禁）
//
// 为什么在这一层断言：退市涉及的**判定**在 C#（RiskMirrorRules，见
// subprojects\ExchangeExtension\tests\run-domain-tests.cmd），但"标签怎么写、
// 按钮还剩几个"只有真正渲染一遍才能验证。这里用纯文本计数，稳定且不依赖样式哈希。
// =====================================================================

/** 某段文本出现的次数（用于数按钮 / 标签）。 */
const countOf = (haystack, needle) => haystack.split(needle).length - 1;

/**
 * 只取「公司名单」这张卡片里的 HTML（到「操作日志」之前）。
 *
 * 为什么必须先切片：摘要区的输入框占位符（重组后名称 / 重组扩股倍数）与操作日志的
 * 空态提示（"实施 ST / 摘帽 / 强制退市 …"）里也含同样的中文，直接全页计数会虚高，
 * 断言就会变成"永远凑不上"的魔法数字。切片后每个计数都只对应名单里真实的行。
 */
const listSection = (html) => {
  const start = html.indexOf("公司名单");
  const end = html.indexOf("操作日志");
  if (start < 0) {
    return "";
  }

  return end > start ? html.slice(start, end) : html.slice(start);
};

/** 一条风险名单行（默认是正常上市，按需覆盖字段）。 */
const riskRow = (overrides) =>
  Object.assign(
    {
      assetId: "A0",
      symbol: "AAA",
      name: "AAA Co",
      price: 10.5,
      changePercent: 1.2,
      state: 0,
      delisted: false,
      displayState: 0,
      mergerDelisted: false,
      visibleActions: ["st", "starSt", "delist", "removeWarning", "restructure"],
      stateName: "正常上市",
      prefix: "",
      reason: "",
      sinceDay: 12,
      delistingDaysRemaining: 0,
      delistingDayIndex: 0,
      blocksOpening: false,
    },
    overrides,
  );

/** 只给"重组上市"一个按钮的行（已退市 / 整理期）。 */
const restructureOnly = ["restructure"];

const riskDelisted = {
  bridgeReady: true,
  readFailed: false,
  failureReason: "",
  warningCount: 1,
  delistingCount: 1,
  delistedCount: 2,
  message: "",
  assets: [
    riskRow({ assetId: "A1", symbol: "NORM1", name: "正常一号" }),
    riskRow({ assetId: "A2", symbol: "NORM2", name: "正常二号" }),
    riskRow({
      assetId: "A3",
      symbol: "STCO",
      name: "ST 三号",
      state: 1,
      displayState: 1,
      stateName: "其他风险警示（ST）",
      prefix: "ST",
      visibleActions: ["starSt", "delist", "removeWarning", "restructure"],
    }),
    riskRow({
      assetId: "A4",
      symbol: "DLST",
      name: "整理期四号",
      state: 3,
      displayState: 3,
      stateName: "退市整理期",
      reason: "regulator moved to delisting",
      delistingDaysRemaining: 7,
      delistingDayIndex: 3,
      blocksOpening: true,
      visibleActions: restructureOnly,
    }),
    riskRow({
      assetId: "A5",
      symbol: "TERM",
      name: "终止五号",
      state: 4,
      delisted: true,
      displayState: 4,
      stateName: "终止上市",
      reason: "delisting period expired（10 sessions）",
      blocksOpening: true,
      visibleActions: restructureOnly,
    }),
    // ★ 被并购退市：主模组只置 Delisted，RiskState 仍是 0（本条 bug 的场景）。
    riskRow({
      assetId: "A6",
      symbol: "MERG",
      name: "被并购六号",
      state: 0,
      delisted: true,
      displayState: 4,
      mergerDelisted: true,
      stateName: "正常上市",
      reason: "absorbed by merger",
      blocksOpening: true,
      visibleActions: restructureOnly,
    }),
  ],
  actions: [],
};

// 旧版 C# 侧（没有 delisted / displayState / visibleActions 三栏）也能正确显示。
const riskLegacy = {
  bridgeReady: true,
  readFailed: false,
  failureReason: "",
  warningCount: 0,
  delistingCount: 0,
  delistedCount: 0,
  message: "",
  assets: [
    riskRow({ assetId: "L1", symbol: "OLD1", name: "旧版正常" }),
    riskRow({
      assetId: "L2",
      symbol: "OLDM",
      name: "旧版被并购",
      state: 0,
      delisted: true,
      displayState: undefined,
      mergerDelisted: undefined,
      visibleActions: undefined,
    }),
  ],
  actions: [],
};

const riskNotReady = {
  bridgeReady: false,
  readFailed: true,
  failureReason: "FinanceExchange.Domain.ExchangeStore.BuildSnapshot() 抛异常：boom",
  warningCount: 0,
  delistingCount: 0,
  delistedCount: 0,
  message: "",
  assets: [],
  actions: [],
};

const riskShapes = {
  "risk: delisted rows (terminal + merger)": Object.assign({}, populated, { risk: riskDelisted }),
  "risk: legacy rows without delisted keys": Object.assign({}, populated, { risk: riskLegacy }),
  "risk: bridge not ready": Object.assign({}, populated, { risk: riskNotReady }),
};

/** 每个风险形状的期望值（在「公司名单」切片内做纯文本计数）。 */
const riskChecks = {
  "risk: delisted rows (terminal + merger)": (html) => {
    const problems = [];
    const list = listSection(html);
    if (list.length === 0) {
      problems.push("公司名单 section not found in the rendered markup");
      return problems;
    }

    // 期望值从夹具**算出来**，而不是写死魔法数字：按钮个数 = 该栏出现在几行的
    // visibleActions 里（夹具的 visibleActions 与 C# RiskMirrorRules 逐条一致）。
    const rows = riskDelisted.assets;
    const withCode = (code) =>
      rows.filter((row) => (row.visibleActions || []).indexOf(code) >= 0).length;
    const lockedRows = rows.filter((row) => row.displayState === 4).length;

    const exact = (needle, expected, why) => {
      const actual = countOf(list, needle);
      if (actual !== expected) {
        problems.push('"' + needle + '" x' + actual + " (expected " + expected + "): " + why);
      }
    };

    // 标签：第 4 档叫「终止上市」，被并购退市单独标「已退市（被并购）」——都不是「正常」。
    exact("终止上市", 1, "terminal delisting row must be labelled 终止上市");
    exact("已退市（被并购）", 1, "merger delisting must be labelled 已退市（被并购）");
    exact("退市整理", 1 + lockedRows,
      "the delisting-period row keeps its 退市整理 tag (+ the hint text on locked rows says 退市整理期)");

    // 按钮门禁（逐档）：
    exact("实施 ST", withCode("st"), "ST may only be offered where visibleActions says so");
    exact("实施 *ST", withCode("starSt"), "*ST likewise");
    exact("强制退市", withCode("delist"), "a delisting/已退市 row must NOT offer another delisting");
    exact("强制摘帽", withCode("removeWarning"), "摘帽 likewise");
    exact("摘帽", withCode("removeWarning") * 2, "摘帽 + 强制摘帽 both disappear together");
    exact("重组上市", rows.length, "every row keeps exactly one 重组上市 button");

    // 已退市（终止 / 被并购）的「重组上市」是置灰 + 提示，不给死按钮。
    exact('disabled=""', lockedRows, "only 已退市 rows grey the button out");
    exact("借壳复活", lockedRows, "已退市 rows explain why the button is locked");

    // 反向断言：退市流程中的行绝不能出现 ST / *ST / 再退市按钮。
    const delistingRows = rows.filter((row) => row.displayState >= 3);
    if (delistingRows.length !== 3) {
      problems.push("fixture must contain 3 delisting/已退市 rows (got " + delistingRows.length + ")");
    }
    for (const row of delistingRows) {
      for (const code of ["st", "starSt", "delist", "removeWarning"]) {
        if ((row.visibleActions || []).indexOf(code) >= 0) {
          problems.push(row.symbol + " must not expose " + code);
        }
      }
    }

    return problems;
  },
  "risk: legacy rows without delisted keys": (html) => {
    const problems = [];
    const list = listSection(html);
    if (list.length === 0) {
      problems.push("公司名单 section not found in the rendered markup");
      return problems;
    }

    // 旧版只给 state=0 + delisted=true ⇒ 兜底规则必须折算成「已退市（被并购）」+ 单按钮。
    const label = countOf(list, "已退市（被并购）");
    if (label !== 1) {
      problems.push("legacy merger row label x" + label + " (expected 1)");
    }

    const restructure = countOf(list, "重组上市");
    if (restructure !== 2) {
      problems.push("legacy shape: 重组上市 x" + restructure + " (expected 2: one per row)");
    }

    const st = countOf(list, "实施 ST");
    if (st !== 1) {
      problems.push("legacy shape: 实施 ST x" + st + " (expected 1: only the listed row)");
    }

    const locked = countOf(list, 'disabled=""');
    if (locked !== 1) {
      problems.push("legacy shape: disabled buttons x" + locked + " (expected 1: the merger row)");
    }

    return problems;
  },
  "risk: bridge not ready": (html) => {
    const problems = [];
    // 读取失败时界面必须**原样显示主模组给的原因**（绝不压成一句"需要主模组"）。
    if (html.indexOf("读取风险状态失败") < 0) {
      problems.push("readFailed must be surfaced as 读取风险状态失败");
    }

    if (html.indexOf("抛异常") < 0) {
      problems.push("readFailed must surface the real failure reason verbatim");
    }

    const list = listSection(html);
    const buttons =
      countOf(list, "实施 ST") + countOf(list, "强制退市") + countOf(list, "重组上市");
    if (buttons !== 0) {
      problems.push("bridge-not-ready must hide every row action button (found " + buttons + ")");
    }

    return problems;
  },
};

// 把风险形状并进统一的形状表（tabs 里有 "risk" ⇒ 只有那个页签会真正渲染它们）。
Object.assign(shapes, riskShapes);


(async () => {
  let failures = 0;
  let renders = 0;

  for (const tab of tabs) {
    // Patch 1: open the panel by default so a plain server render reaches the body.
    // The minifier renames the flag variable between builds (c -> r -> ...), so
    // match it structurally instead of by literal name.
    let patched = source.replace(/(let \w+=)!1(;const \w+=new Set)/, "$1!0$2");
    if (patched === source) {
      console.log("FATAL: could not flip the panel-open flag; the harness would silently render nothing.");
      process.exit(2);
    }

    // Patch 2: make the requested tab the default one.
    const before = patched;
    patched = patched.replace('useState)("regulation")', 'useState)("' + tab + '")');
    if (patched === before && tab !== "regulation") {
      console.log("FATAL: could not patch the default tab to " + tab);
      process.exit(2);
    }

    const tmpFile = path.join(os.tmpdir(), "dsh-panel-" + tab + "-" + Date.now() + ".mjs");
    fs.writeFileSync(tmpFile, patched, "utf8");

    let mod;
    try {
      mod = await import("file:///" + tmpFile.replace(/\\/g, "/"));
    } catch (error) {
      console.log("TAB " + tab + " -> BUNDLE IMPORT FAILED: " + error.message);
      failures += 1;
      continue;
    }

    const components = {};
    try {
      mod.default({
        append: (mountPoint, component) => {
          components[mountPoint] = component;
        },
      });
    } catch (error) {
      console.log("TAB " + tab + " -> REGISTRAR FAILED: " + error.message);
      failures += 1;
      continue;
    }

    const host = components["Game"];
    if (typeof host !== "function") {
      console.log("TAB " + tab + " -> panel host not captured");
      failures += 1;
      continue;
    }

    console.log("");
    console.log("=== tab: " + tab + " ===");
    for (const name of Object.keys(shapes)) {
      currentSnapshot = shapes[name];
      renders += 1;
      try {
        const html = Server.renderToStaticMarkup(React.createElement(host));
        if (html.length === 0) {
          // An empty render means the panel host returned null: the harness is
          // not actually exercising the panel. Never report that as success.
          failures += 1;
          console.log("  EMPTY   " + name + "  <- panel rendered nothing (harness misconfigured)");
        }
        else {
          // 契约 §十六 v2.1：小窗口模式必须真的把 panelCompact 类名加到面板根上
          // （CSS 模块会把它哈希成 panelCompact_xxx；用子串判定即可）。
          if (name.indexOf("compact") >= 0 && html.indexOf("panelCompact") < 0) {
            failures += 1;
            console.log("  NOCOMPACT  " + name + "  <- panelCompact class missing on the panel root");
          }
          else {
            console.log("  OK      " + name + "  (" + html.length + " chars)");

            // 「风险警示」页签的结构断言（退市标签 / 按钮门禁）。见文件上方 riskChecks。
            // 只在该页签真正渲染时判定：其它页签收到同一份形状但根本不显示风险名单。
            const check = tab === "risk" ? riskChecks[name] : undefined;
            if (typeof check === "function") {
              const problems = check(html);
              if (problems.length > 0) {
                failures += 1;
                console.log("  ASSERT  " + name + "  <- " + problems.length + " expectation(s) failed");
                problems.forEach((problem) => console.log("          " + problem));
              }
              else {
                console.log("  ASSERT  " + name + "  (risk-tab expectations met)");
              }
            }
          }
        }
      } catch (error) {
        failures += 1;
        console.log("  THROWS  " + name);
        console.log("          " + error.message);
        String(error.stack || "")
          .split("\n")
          .slice(1, 4)
          .forEach((line) => console.log("          " + line.trim()));
      }
    }

    try { fs.unlinkSync(tmpFile); } catch (e) { /* ignore */ }
  }

  console.log("");
  console.log(
    "renders=" + renders + " (tabs=" + tabs.length + " x shapes=" + Object.keys(shapes).length + "), failures=" + failures,
  );
  process.exit(failures === 0 ? 0 : 1);
})();
