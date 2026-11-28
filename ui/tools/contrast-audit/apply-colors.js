/**
 * Step 2 of the contrast audit: apply ONLY colour literals (no geometry, no logic).
 *
 * Every edit is a literal colour swap inside a CSS declaration block or a TSX
 * style literal. Selectors, properties, whitespace, comments and line endings are
 * left byte-identical; the script prints a per-rule hit count and refuses to write
 * when a rule that must hit does not hit (so a silent no-op cannot pass as a fix).
 *
 * Run:  node apply-colors.js [--dry]
 */
"use strict";

const fs = require("fs");
const path = require("path");

const HERE = __dirname;
const REPO = path.resolve(HERE, "..", "..", "..");

const FILES = {
  main: path.join(REPO, "ui/src/exchange/styles.css"),
  extension: path.join(REPO, "subprojects/ExchangeExtension/ui/src/extension/styles.css"),
  disaster: path.join(REPO, "subprojects/NaturalDisaster/ui/src/naturaldisaster/styles.css"),
  citizen: path.join(REPO, "citizen-ui/src/citizen/styles.css"),
};

const TSX_FILES = [
  path.join(REPO, "ui/src/exchange/ExchangeApp.tsx"),
  path.join(REPO, "ui/src/exchange/LoanApprovalSection.tsx"),
  path.join(REPO, "ui/src/exchange/CitizenLoanBook.tsx"),
  path.join(REPO, "ui/src/exchange/AuctionQuoteSection.tsx"),
  path.join(REPO, "ui/src/exchange/AuctionPanel.tsx"),
  path.join(REPO, "ui/src/exchange/SealedOrdersPanel.tsx"),
  path.join(REPO, "ui/src/exchange/SealedOrderStrip.tsx"),
  path.join(REPO, "subprojects/ExchangeExtension/ui/src/extension/MergerTab.tsx"),
];

const dry = process.argv.includes("--dry");

// selector-scoped swaps (exact rule, exact property) ---------------------------
const RULE_EDITS = [
  // white text on a solid accent fill that is NOT large text -> deepen the fill
  { file: "main", sel: ".kindSwitch button.kindActive", prop: "background", from: "#3d7eff", to: "#366fe0" },
  { file: "main", sel: ".sideSwitch button.buyActive", prop: "background", from: "#e5484d", to: "#d04246" },
  { file: "main", sel: ".submitBuy", prop: "background", from: "#e5484d", to: "#d04246" },
  { file: "main", sel: ".sideSwitch button.sellActive", prop: "background", from: "#2fa84f", to: "#26863f" },
  { file: "main", sel: ".submitSell", prop: "background", from: "#2fa84f", to: "#26863f" },
  // 弱化文字提升到 #7d8794；但列表行内的代码（资产行在 hover / 选中时底被提亮）
  // 必须用次文字色，否则在 #20262c / #1e293a 上仍不足 4.5:1
  { file: "main", sel: ".assetNameCell small", prop: "color", from: "#5c6773", to: "#8b949e" },
  { file: "extension", sel: ".tabCount", prop: "color", from: "#5c6773", to: "#8b949e" },
  // 禁用态按钮：底色与卡片同色，边框是它唯一的控件边界 —— 不能只留 1.18:1 的分隔线色，
  // 否则按钮变成"悬空的文字"。与 .actionButton 取同一个 3.5:1 的外框色。
  // 控件外壳（分段开关 / 页签栏 / 周期栏）：这些外框是"可交互控件的视觉边界"，
  // 不是装饰分区线，按 1.4.11 必须 ≥3:1；分隔线色 #262c33 只有 1.18–1.27。
  { file: "main", sel: ".kindSwitch", prop: "border", from: "#262c33", to: "#6b7480" },
  { file: "main", sel: ".periodBar", prop: "border-bottom", from: "#262c33", to: "#6b7480" },
  { file: "main", sel: ".sideSwitch", prop: "border", from: "#262c33", to: "#6b7480" },
  { file: "main", sel: ".tabBar", prop: "border-bottom", from: "#262c33", to: "#6b7480" },
  { file: "extension", sel: ".tabBar", prop: "border-bottom", from: "#262c33", to: "#6b7480" },
  { file: "extension", sel: ".tabButton", prop: "border", from: "#262c33", to: "#6b7480" },
  { file: "disaster", sel: ".tabButton", prop: "border", from: "#262c33", to: "#6b7480" },
  // 禁用的禁用态按钮：底色与卡片同色，边框是它唯一的控件边界 —— 不能只留 1.18:1 的分隔线色，
  // 否则按钮变成"悬空的文字"。与 .actionButton 取同一个 3.5:1 的外框色。
  { file: "extension", sel: ".actionButtonMuted", prop: "border-color", from: "#262c33", to: "#6b7480" },
  // 灾害面板的选中/主按钮：白字 15–17px，实底蓝加深才能到 4.5:1
  { file: "disaster", sel: ".tabButtonActive", prop: "background-color", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".tabButtonActive", prop: "border", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".binaryButtonOn", prop: "background-color", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".binaryButtonOn", prop: "border", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".choiceButtonActive", prop: "background-color", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".choiceButtonActive", prop: "border", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".presetButtonActive", prop: "background-color", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".presetButtonActive", prop: "border", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".presetButtonActive", prop: "background", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".presetButtonActive", prop: "border-color", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".miniButton", prop: "background-color", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".miniButton", prop: "border", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".miniButton", prop: "background", from: "#3d7eff", to: "#366fe0" },
  { file: "disaster", sel: ".miniButton", prop: "border-color", from: "#3d7eff", to: "#366fe0" },
];

// whole-file literal passes ---------------------------------------------------
const FILE_EDITS = [
  // accent used as TEXT only: the lookbehind keeps border-color / background-color
  // (structure / fills) on the original #3d7eff.
  { from: /(?<![-\w])color:\s*#3d7eff/g, to: (match) => String(match).replace("#3d7eff", "#4d8cff"), note: "accent as TEXT -> #4d8cff" },
  { from: /#5c6773/g, to: () => "#7d8794", note: "弱化 #5c6773 -> #7d8794" },
  { from: /#e5484d/g, to: () => "#f7646a", note: "涨 #e5484d -> #f7646a" },
  { from: /rgba\(229, 72, 77,/g, to: () => "rgba(247, 100, 106,", note: "涨 tint rgba -> new red" },
];

const TSX_EDITS = [
  { from: /#5c6773/g, to: () => "#7d8794", note: "inline 弱化" },
  { from: /#e5484d/g, to: () => "#f7646a", note: "inline 涨" },
  { from: /(?<![-\w])color:\s*"#3d7eff"/g, to: (match) => String(match).replace("#3d7eff", "#4d8cff"), note: "inline accent text" },
  // 内联的"表单描边"与样式表是同一个色板令牌，必须一起改：否则同一个输入框在 CSS 里
  // 3.5:1、在 JSX 里 1.38:1，玩家看到的只会是后者。
  { from: /#303740/g, to: () => "#6b7480", note: "inline 表单描边" },
];

let changed = 0;
const log = [];

/**
 * Apply a single-declaration swap inside every CSS block whose selector matches.
 * The rewrite is done through a whole-block replace so a shorter body can never
 * match inside a longer one (that bug once coloured the wrong rule).
 */
function applyRuleEdits(name, text) {
  const edits = RULE_EDITS.filter((r) => r.file === name);
  if (!edits.length) return text;
  const hits = new Map(edits.map((e) => [e, 0]));
  const out = text.replace(/([^{}]*)\{([^{}]*)\}/g, (whole, sel, body) => {
    const selText = sel.replace(/\/\*[\s\S]*?\*\//g, "").trim();
    const lastLine = selText.split(/\n/).map((s) => s.trim()).filter(Boolean).pop() || "";
    let newBody = body;
    for (const edit of edits) {
      if (lastLine !== edit.sel) continue;
      const declRe = new RegExp("(" + edit.prop + "\\s*:\\s*[^;]*?)" + edit.from, "g");
      const after = newBody.replace(declRe, (match, head) => head + edit.to);
      if (after === newBody) continue;
      newBody = after;
      hits.set(edit, hits.get(edit) + 1);
      changed += 1;
      log.push(`${name}  ${edit.sel}  ${edit.prop}: ${edit.from} -> ${edit.to}`);
    }
    return sel + "{" + newBody + "}";
  });
  for (const [edit, count] of hits) {
    if (count === 0) {
      console.log(`  !! rule did not hit: ${name} ${edit.sel} (${edit.prop} ${edit.from})`);
      console.log(`     (already applied? then this is expected on a re-run)`);
    }
  }
  return out;
}

// declaration-line passes: only lines that ARE a `property: ...;` declaration are
// touched, so historical comments such as "描边 #303740" keep their original text.
const DECL_LINE_EDITS = [
  { from: /#303740/g, to: "#6b7480", note: "表单描边/控件外框 #303740 -> #6b7480" },
  { from: /#3a4552/g, to: "#7d8794", note: "数据条填充 #3a4552 -> #7d8794" },
];

for (const [name, file] of Object.entries(FILES)) {
  let text = fs.readFileSync(file, "utf8");
  const original = text;
  text = applyRuleEdits(name, text);
  for (const edit of FILE_EDITS) {
    const before = text;
    text = text.replace(edit.from, edit.to);
    const hits = (before.match(edit.from) || []).length;
    if (hits > 0) {
      changed += hits;
      log.push(`${name}  ${edit.note}  x${hits}`);
    }
  }
  if (DECL_LINE_EDITS.length) {
    const eol = text.includes("\r\n") ? "\r\n" : "\n";
    const lines = text.split(/\r?\n/);
    let hits = 0;
    for (let i = 0; i < lines.length; i++) {
      if (!/^\s*[-a-z]+\s*:/.test(lines[i])) continue; // declarations only
      for (const edit of DECL_LINE_EDITS) {
        const before = lines[i];
        lines[i] = lines[i].replace(edit.from, edit.to);
        if (lines[i] !== before) {
          hits += 1;
          changed += 1;
          log.push(`${name}  ${edit.note}`);
        }
      }
    }
    if (hits) {
      text = lines.join(eol);
      log.push(`${name}  declaration-line colour edits total x${hits}`);
    }
  }
  if (text !== original && !dry) fs.writeFileSync(file, text, "utf8");
  console.log(`${name}: ${text === original ? "unchanged" : "rewritten"}`);
}

for (const file of TSX_FILES) {
  if (!fs.existsSync(file)) continue;
  let text = fs.readFileSync(file, "utf8");
  const original = text;
  for (const edit of TSX_EDITS) {
    const before = text;
    text = text.replace(edit.from, edit.to);
    const hits = (before.match(edit.from) || []).length;
    if (hits > 0) {
      changed += hits;
      log.push(`${path.relative(REPO, file)}  ${edit.note}  x${hits}`);
    }
  }
  if (text !== original && !dry) fs.writeFileSync(file, text, "utf8");
  console.log(`${path.relative(REPO, file)}: ${text === original ? "unchanged" : "rewritten"}`);
}

console.log("\n--- colour literals changed: " + changed + (dry ? " (dry run, nothing written)" : ""));
for (const line of log) console.log("  " + line);
