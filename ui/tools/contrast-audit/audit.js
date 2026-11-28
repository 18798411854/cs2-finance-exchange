/**
 * Step 1/3 of the contrast audit: WCAG 2.1 AA review of the four UI projects.
 *
 * Input (produced by run-dumps.ps1): dumps\<project>.json — computed styles read
 * from the REAL rendered panel in headless Chromium:
 *   color      computed text colour
 *   bg         composited backdrop (page base + every ancestor background layer)
 *   fs/fw      computed font-size / font-weight (chooses the AA threshold)
 *   own        the element's own background (non-text surfaces: tracks, dots, fills)
 *   border     computed border colour (1.4.11 non-text)
 *   stroke/fill SVG paint (chart lines / bars that carry 涨跌 meaning)
 *
 * Rules (WCAG 2.1):
 *   1.4.3  body text  < 4.5:1        large text (>=24px, or >=18.67px && bold)  3:1
 *   1.4.11 non-text (controls, icons, chart paint, slider parts)                3:1
 *
 * Usage:  node audit.js [--label before|after] [--out file.md]
 */
"use strict";

const fs = require("fs");
const path = require("path");

const HERE = __dirname;
const REPO = path.resolve(HERE, "..", "..", "..");

const PROJECTS = [
  {
    key: "main",
    label: "主模组 FinanceExchange",
    css: path.join(REPO, "ui/src/exchange/styles.css"),
    tsx: [path.join(REPO, "ui/src/exchange")],
  },
  {
    key: "extension",
    label: "监管 ExchangeExtension",
    css: path.join(REPO, "subprojects/ExchangeExtension/ui/src/extension/styles.css"),
    tsx: [path.join(REPO, "subprojects/ExchangeExtension/ui/src/extension")],
  },
  {
    key: "disaster",
    label: "灾害 NaturalDisaster",
    css: path.join(REPO, "subprojects/NaturalDisaster/ui/src/naturaldisaster/styles.css"),
    tsx: [path.join(REPO, "subprojects/NaturalDisaster/ui/src/naturaldisaster")],
  },
  {
    key: "citizen",
    label: "市民 CitizenFinance",
    css: path.join(REPO, "citizen-ui/src/citizen/styles.css"),
    tsx: [path.join(REPO, "citizen-ui/src/citizen")],
  },
];

// ---------------------------------------------------------------- colour maths

function srgb(v) {
  const c = v / 255;
  return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
}
function luminance(hex) {
  const h = toHex(hex).replace("#", "");
  return 0.2126 * srgb(parseInt(h.slice(0, 2), 16)) + 0.7152 * srgb(parseInt(h.slice(2, 4), 16)) + 0.0722 * srgb(parseInt(h.slice(4, 6), 16));
}

/** Accept "#rrggbb", "rgb(...)"/"rgba(...)" or {r,g,b} (older dumps). */
function toHex(value) {
  if (value && typeof value === "object") {
    const two = (v) => Math.round(v).toString(16).padStart(2, "0");
    return "#" + two(value.r) + two(value.g) + two(value.b);
  }
  const text = String(value || "").trim();
  const rgb = /^rgba?\(([^)]+)\)$/i.exec(text);
  if (rgb) {
    const nums = rgb[1].split(/[,/\s]+/).filter(Boolean).map(Number);
    return "#" + nums.slice(0, 3).map((v) => Math.round(v).toString(16).padStart(2, "0")).join("");
  }
  if (/^#[0-9a-fA-F]{3}$/.test(text)) {
    return "#" + text.slice(1).split("").map((c) => c + c).join("");
  }
  return text.slice(0, 7).toLowerCase();
}

/** Normalise a CSS colour token ("#fff", "rgba(1,2,3,.1)") to a #rrggbb key. */
function normalizeHex(value) {
  if (!value) return null;
  const text = String(value).trim();
  if (/^#[0-9a-fA-F]{3,8}$/.test(text)) return toHex(text.length === 4 ? "#" + text.slice(1).split("").map((c) => c + c).join("") : text.slice(0, 7));
  if (/^rgba?\(/i.test(text)) return toHex(text);
  return null;
}
function contrast(a, b) {
  const la = luminance(a);
  const lb = luminance(b);
  const hi = Math.max(la, lb);
  const lo = Math.min(la, lb);
  return (hi + 0.05) / (lo + 0.05);
}
const round2 = (v) => Math.round(v * 100) / 100;

// --------------------------------------------------------------- CSS reading

function stripComments(text) {
  return text.replace(/\/\*[\s\S]*?\*\//g, (m) => m.replace(/[^\n]/g, " "));
}

/** Parse a stylesheet into [{selector, decls:{prop:value}, line}]. */
function parseCss(file) {
  const raw = fs.readFileSync(file, "utf8");
  const text = stripComments(raw);
  const rules = [];
  let index = 0;
  while (index < text.length) {
    const open = text.indexOf("{", index);
    if (open < 0) break;
    const selector = text.slice(index, open).trim();
    const close = text.indexOf("}", open);
    if (close < 0) break;
    const body = text.slice(open + 1, close);
    const line = text.slice(0, open).split("\n").length;
    const decls = {};
    for (const part of body.split(";")) {
      const colon = part.indexOf(":");
      if (colon < 0) continue;
      const prop = part.slice(0, colon).trim().toLowerCase();
      const value = part.slice(colon + 1).trim();
      if (prop && value) decls[prop] = value;
    }
    // @media blocks: recurse into the body and flatten (only citizen-ui has one).
    if (/^@media/.test(selector)) {
      const nested = parseCssText(body, line);
      rules.push(...nested);
      rules.push({ selector: selector + " (container)", decls: {}, line, nested: true });
    } else if (selector && !selector.startsWith("@")) {
      rules.push({ selector, decls, line });
    }
    index = close + 1;
  }
  return rules;
}

function parseCssText(body, baseLine) {
  const rules = [];
  let index = 0;
  while (index < body.length) {
    const open = body.indexOf("{", index);
    if (open < 0) break;
    const selector = body.slice(index, open).trim();
    const close = body.indexOf("}", open);
    if (close < 0) break;
    const declBody = body.slice(open + 1, close);
    const decls = {};
    for (const part of declBody.split(";")) {
      const colon = part.indexOf(":");
      if (colon < 0) continue;
      const prop = part.slice(0, colon).trim().toLowerCase();
      const value = part.slice(colon + 1).trim();
      if (prop && value) decls[prop] = value;
    }
    rules.push({ selector, decls, line: baseLine });
    index = close + 1;
  }
  return rules;
}

/** local class names declared in a stylesheet (".foo", ".foo:hover .bar" ...) */
function classNamesOf(rules) {
  const set = new Set();
  for (const rule of rules) {
    for (const m of rule.selector.matchAll(/\.([A-Za-z_][A-Za-z0-9_-]*)/g)) set.add(m[1]);
  }
  return set;
}

/** Map a css-loader hashed class ("topBar_HBc") back to the source local name. */
function localName(hashed, known) {
  if (!hashed) return "";
  if (known.has(hashed)) return hashed;
  // localIdentName is "[local]_[hash:base64:3]" and base64url may itself contain "_"
  for (let cut = 3; cut <= 5; cut++) {
    if (hashed.length <= cut + 1) break;
    const head = hashed.slice(0, -cut - 1);
    const tail = hashed.slice(-cut);
    if (hashed[hashed.length - cut - 1] !== "_") continue;
    if (/^[A-Za-z0-9_-]+$/.test(tail) && known.has(head)) return head;
  }
  return hashed;
}

function cssRuleFor(local, rules, prop) {
  for (const rule of rules) {
    if (!new RegExp("(^|[^A-Za-z0-9_-])\\." + local + "([^A-Za-z0-9_-]|$)").test(rule.selector)) continue;
    if (prop && !(prop in rule.decls)) continue;
    return rule;
  }
  return null;
}

// --------------------------------------------------- inline colour literals

function collectInlineLiterals(dirs) {
  const found = [];
  const walk = (dir) => {
    if (!fs.existsSync(dir)) return;
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        if (entry.name === "node_modules" || entry.name === "build") continue;
        walk(full);
      } else if (/\.(tsx|ts)$/.test(entry.name)) {
        const text = fs.readFileSync(full, "utf8");
        const lines = text.split(/\r?\n/);
        lines.forEach((line, i) => {
          for (const m of line.matchAll(/(#[0-9a-fA-F]{6}\b|#[0-9a-fA-F]{3}\b|rgba?\([^)]*\))/g)) {
            let hex = m[1].toLowerCase();
            if (/^#[0-9a-f]{3}$/.test(hex)) hex = "#" + hex.slice(1).split("").map((c) => c + c).join("");
            if (/^rgba?\(/.test(hex)) {
              const nums = hex.replace(/^rgba?\(|\)$/g, "").split(/[,/\s]+/).filter(Boolean).map(Number);
              hex = "#" + nums.slice(0, 3).map((v) => Math.round(v).toString(16).padStart(2, "0")).join("");
            } else {
              hex = hex.slice(0, 7);
            }
            const prop = /(background|backgroundColor|color|border|stroke|fill)\s*:/.exec(line);
            found.push({
              file: path.relative(REPO, full),
              line: i + 1,
              hex,
              prop: prop ? prop[1] : "?",
              text: line.trim(),
            });
          }
        });
      }
    }
  };
  dirs.forEach(walk);
  return found;
}

// ---------------------------------------------------------------- thresholds

function thresholdFor(fs, fw) {
  const weight = String(fw) === "bold" ? 700 : parseInt(fw, 10) || 400;
  const large = fs >= 24 || (fs >= 18.67 && weight >= 700);
  return { value: large ? 3 : 4.5, large };
}

// ------------------------------------------------------------------- main run

const args = process.argv.slice(2);
const label = (args.includes("--label") ? args[args.indexOf("--label") + 1] : "run") || "run";
const outArg = args.includes("--out") ? args[args.indexOf("--out") + 1] : null;

const projectReports = [];
let totalFail = 0;

for (const project of PROJECTS) {
  const dumpFile = path.join(HERE, "dumps", project.key + ".json");
  if (!fs.existsSync(dumpFile)) {
    console.log(`!! missing dump ${dumpFile} (run run-dumps.ps1 first)`);
    process.exit(2);
  }
  const dump = JSON.parse(fs.readFileSync(dumpFile, "utf8"));
  const rows = dump.rows || [];
  const rules = parseCss(project.css);
  const known = classNamesOf(rules);
  const literals = collectInlineLiterals(project.tsx);
  const literalHex = new Map();
  for (const lit of literals) {
    if (!literalHex.has(lit.hex)) literalHex.set(lit.hex, []);
    literalHex.get(lit.hex).push(`${lit.file}:${lit.line}`);
  }

  // ---- text pairs ----------------------------------------------------------
  const pairMap = new Map();
  for (const row of rows) {
    if (!row.color || !row.bg) continue;
    const colorHex = toHex(row.color);
    const bgHex = toHex(row.bg);
    if (!/^#[0-9a-f]{6}$/.test(colorHex) || !/^#[0-9a-f]{6}$/.test(bgHex)) continue;
    const cls = (row.cls || []).map((c) => localName(c, known)).join(" ");
    const key = [cls, colorHex, bgHex].join("|");
    const th = thresholdFor(row.fs, row.fw);
    const ratio = contrast(colorHex, bgHex);
    const pass = ratio >= th.value;
    const prev = pairMap.get(key);
    const entry = prev || {
      cls,
      color: colorHex,
      bg: bgHex,
      ratio,
      threshold: th.value,
      large: th.large,
      pass,
      count: 0,
      inline: false,
      scenes: new Set(),
      sample: row.text || "",
      trace: row.trace || "",
      fs: row.fs,
      fw: row.fw,
      path: cls ? (row.path || "") : "",
    };
    entry.count += 1;
    entry.scenes.add(row.scene || "");
    if (row.colorInline || (row.inline && /color/.test(row.inline))) entry.inline = true;
    if (ratio < entry.ratio) {
      entry.ratio = ratio;
      entry.pass = ratio >= entry.threshold;
      entry.sample = row.text || entry.sample;
    }
    // prefer the smallest font size seen for the group (worst case for the threshold)
    if (row.fs < entry.fs) {
      entry.fs = row.fs;
      entry.fw = row.fw;
      entry.threshold = th.value;
      entry.pass = entry.ratio >= entry.threshold;
    }
    entry.path = entry.path || row.path || "";
    pairMap.set(key, entry);
  }
  const pairs = [...pairMap.values()].sort((a, b) => a.ratio - b.ratio);

  // ---- text declarations that the rendered scenes never exercised ----------
  // Only *neutral dark* large surfaces count: a saturated button fill is never the
  // backdrop of an unrelated text colour, so including it would produce false hits.
  const observedColors = new Set(pairs.map((p) => p.color));
  const isNeutralDark = (hex) => {
    const h = hex.replace("#", "");
    const r = parseInt(h.slice(0, 2), 16), g = parseInt(h.slice(2, 4), 16), b = parseInt(h.slice(4, 6), 16);
    const spread = Math.max(r, g, b) - Math.min(r, g, b);
    return luminance(hex) < 0.06 && spread <= 40;
  };
  const panelSurfaces = [];
  {
    const area = new Map();
    for (const row of rows) {
      if (!row.own || !row.bg) continue;
      if (row.w * row.h < 4000) continue;
      // class-less big boxes are test-harness scaffolding (e.g. NaturalDisaster's
      // #stage), not UI surfaces -- they must not become contrast reference points.
      if (!(row.cls || []).length) continue;
      const own = String(row.own);
      if (own.includes("/")) continue; // translucent overlays are composited already
      const hex = toHex(own);
      if (!isNeutralDark(hex)) continue;
      area.set(hex, Math.max(area.get(hex) || 0, row.w * row.h));
    }
    for (const [hex] of [...area.entries()].sort((a, b) => b[1] - a[1])) panelSurfaces.push(hex);
    for (const base of ["#1a1f24", "#14181c"]) if (!panelSurfaces.includes(base)) panelSurfaces.push(base);
  }
  const staticRows = [];
  for (const rule of rules) {
    const value = rule.decls["color"];
    if (!value) continue;
    const local = (rule.selector.match(/\.([A-Za-z_][A-Za-z0-9_-]*)/) || [])[1] || rule.selector;
    const hex = normalizeHex(value);
    if (!hex) continue;
    if (observedColors.has(hex)) continue;
    let worst = null;
    for (const surf of panelSurfaces) {
      const ratio = contrast(hex, surf);
      if (!worst || ratio < worst.ratio) worst = { ratio, surf };
    }
    staticRows.push({
      cls: local,
      color: hex,
      bg: worst ? worst.surf : "#14181c",
      ratio: worst ? worst.ratio : 0,
      threshold: 4.5,
      pass: !!worst && worst.ratio >= 4.5,
      line: rule.line,
      selector: rule.selector,
      css: path.relative(REPO, project.css),
    });
  }
  staticRows.sort((a, b) => a.ratio - b.ratio);

  // ---- non-text (1.4.11) ---------------------------------------------------
  const nonTextMap = new Map();
  const addNonText = (cls, kind, fg, bg, where, functional) => {
    if (!fg || !bg) return;
    if (fg === bg) return; // the element IS the backdrop: nothing to contrast with
    const key = [kind, fg, bg].join("|");
    const ratio = contrast(fg, bg);
    const prev = nonTextMap.get(key);
    if (prev) {
      prev.count += 1;
      prev.classes.add(cls);
      return;
    }
    nonTextMap.set(key, {
      cls,
      classes: new Set([cls]),
      kind,
      fg,
      bg,
      ratio,
      pass: ratio >= 3,
      count: 1,
      where,
      functional,
    });
  };
  const FUNCTIONAL = /(track|thumb|fill|dot|legend|line|bar|grid|handle|knob|switch|arrow|pointer|cursor|scale|series|spark|candle|volume|axis)/i;
  for (const row of rows) {
    const cls = (row.cls || []).map((c) => localName(c, known)).join(" ");
    const bgHex = row.bg ? toHex(row.bg) : "";
    const parentBg = row.parentBg ? toHex(row.parentBg) : bgHex;
    if (row.border) addNonText(cls, "border", toHex(row.border), bgHex, row.path || "", FUNCTIONAL.test(cls));
    // for a painted surface the reference is the PARENT backdrop (self excluded)
    const own = row.own ? String(row.own) : "";
    if (own && !own.includes("/") && !row.color) addNonText(cls, "surface", toHex(own), parentBg, row.path || "", FUNCTIONAL.test(cls));
    if (row.stroke) addNonText(cls, "svg-stroke", toHex(row.stroke), bgHex, row.path || "", true);
    if (row.fill) addNonText(cls, "svg-fill", toHex(row.fill), bgHex, row.path || "", true);
  }
  const nonText = [...nonTextMap.values()].sort((a, b) => a.ratio - b.ratio);
  const nonTextFunctional = nonText.filter((n) => n.functional && !n.pass);
  const nonTextDecorative = nonText.filter((n) => !n.functional && !n.pass);

  // ---- inline literals (source side) --------------------------------------
  const inlineFail = [];
  for (const [hex, where] of literalHex) {
    const pair = pairs.find((p) => p.color === hex || p.bg === hex);
    if (!pair) continue;
    const shown = pairs.filter((p) => p.color === hex || p.bg === hex);
    const min = shown.reduce((acc, p) => Math.min(acc, p.ratio), Infinity);
    inlineFail.push({ hex, where: where.slice(0, 4), min, pairs: shown.length });
  }
  inlineFail.sort((a, b) => a.min - b.min);

  const textFails = pairs.filter((p) => !p.pass);
  const staticFails = staticRows.filter((r) => !r.pass);
  const nonTextFails = nonText.filter((r) => !r.pass);
  totalFail += textFails.length + staticFails.length;

  projectReports.push({
    project,
    pairs,
    textFails,
    staticRows,
    staticFails,
    nonText,
    nonTextFails,
    panelSurfaces,
    inlineLiterals: literals,
    literalHex,
    rowCount: rows.length,
    scenes: dump.scenes,
    cssRel: path.relative(REPO, project.css),
  });
}

// ------------------------------------------------------------------- reporting

const lines = [];
const say = (s) => lines.push(s === undefined ? "" : s);

say(`# 对比度审计（WCAG 2.1 AA） · ${label}`);
say("");
say(`生成时间：${new Date().toISOString()}`);
say("");
say("判据：正文（<18pt / <14pt 粗体）≥ 4.5:1；大字号（≥18pt 或 ≥14pt 粗体）≥ 3:1；非文本（边框/图标/滑轨/图表线）≥ 3:1。");
say("数据来源：四个工程各自构建产物在无头 Chromium（1920×1080）中的 **计算样式**，背景为**所有祖先背景层逐层合成**后的实际色（rgba 叠加已还原）。");
say("");
say("| 工程 | 场景数 | 采样元素 | 文字配对 | 不达标配对 | 未渲染声明 | 未渲染不达标 | 非文本不达标 |");
say("|---|---|---|---|---|---|---|---|");
for (const r of projectReports) {
  say(`| ${r.project.label} | ${(r.scenes || []).length} | ${r.rowCount} | ${r.pairs.length} | ${r.textFails.length} | ${r.staticRows.length} | ${r.staticFails.length} | ${r.nonTextFails.length} |`);
}
say("");

for (const r of projectReports) {
  say(`## ${r.project.label} — ${r.cssRel}`);
  say("");
  say(`大面积面板底色（实测，非文本判定基准）：${r.panelSurfaces.slice(0, 6).join(" · ")}`);
  say("");

  // --- failing text pairs, worst first
  if (r.textFails.length === 0) {
    say("**文字配对：全部达标。**");
    say("");
  } else {
    say(`**不达标文字配对（${r.textFails.length} 组，按对比度升序）**`);
    say("");
    say("| # | 对比度 | 阈值 | 选择器（本地类名） | 文字色 | 背景色 | 字号/字重 | 内联 | 示例 |");
    say("|---|---|---|---|---|---|---|---|---|");
    r.textFails.forEach((p, i) => {
      say(`| ${i + 1} | **${round2(p.ratio)}** | ${p.threshold} | \`${p.cls || "(inherited)"}\` | ${p.color} | ${p.bg} | ${p.fs}px/${p.fw} | ${p.inline ? "是" : ""} | ${escapeCell(p.sample)} |`);
    });
    say("");
  }

  if (r.staticFails.length > 0) {
    say(`**未渲染声明的兜底判定（${r.staticFails.length} 条不达标）** — 这些颜色在本轮场景里没出现，按实测面板底色取最不利值：`);
    say("");
    say("| 对比度 | 选择器 | 文字色 | 对照底色 | 语言 | 行号 |");
    say("|---|---|---|---|---|---|");
    r.staticFails.slice(0, 40).forEach((s) => {
      say(`| ${round2(s.ratio)} | \`${s.selector}\` | ${s.color} | ${s.bg} | ${s.css} | ${s.line} |`);
    });
    say("");
  }

  if (r.nonTextFails.length > 0) {
    say(`**非文本不达标（${r.nonTextFails.length} 组，按对比度升序）**`);
    say("");
    say("| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |");
    say("|---|---|---|---|---|---|---|---|");
    r.nonTextFails.forEach((n, i) => {
      say(`| ${i + 1} | ${round2(n.ratio)} | ${n.kind} | ${n.functional ? "功能" : "装饰"} | \`${n.cls}\` | ${n.fg} | ${n.bg} | ${n.count} |`);
    });
    say("");
  }

  // --- worst passing pairs
  const passing = r.pairs.filter((p) => p.pass).slice(0, 8);
  if (passing.length) {
    say("最接近阈值的达标配对（余量最小）：");
    say("");
    say("| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |");
    say("|---|---|---|---|---|");
    for (const p of passing) say(`| ${round2(p.ratio)} | ${p.threshold} | \`${p.cls}\` | ${p.color} | ${p.bg} |`);
    say("");
  }
}

say(`## 汇总`);
say("");
say(`- 文字配对不达标合计：**${totalFail}** 组`);
say("");
say(`- 非文本不达标合计：**${projectReports.reduce((a, r) => a + r.nonTextFails.length, 0)}** 组`);
say("");

function escapeCell(text) {
  return String(text || "").replace(/\|/g, "\\|").slice(0, 28);
}

const report = lines.join("\n");
const outFile = outArg ? path.resolve(outArg) : path.join(HERE, `report-${label}.md`);
fs.writeFileSync(outFile, report, "utf8");
console.log(report);
console.log(`\nreport written to ${outFile}`);
process.exit(totalFail === 0 ? 0 : 1);
