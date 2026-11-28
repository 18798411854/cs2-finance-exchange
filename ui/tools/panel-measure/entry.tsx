import React from "react";
import { createRoot } from "react-dom/client";

import { ExchangeFailure, ExchangePanelHost } from "exchange/ExchangeApp";
import { ErrorBoundary } from "shared/ErrorBoundary";
import { fxDensityOf, fxSizeOf, fxWidthOf } from "shared/fxSize";
import { exchangePanel } from "exchange/panelStore";
import styles from "exchange/styles.css";

import { __setValues, triggerLog } from "./cs2-api-stub";
import { audit, Violation } from "./audit";
import {
  buildingCenterSnapshot,
  makeEmptySnapshot,
  makeFullSnapshot,
  makeSparseSnapshot,
} from "./mock";

/**
 * 主模组 UI 的**真渲染布局审查**（文字重合 / 挤压 / 排版不合理）。
 *
 * 为什么必须这样量：历史三轮返工（.smallStat 竖排、.loanDetailCol 塌 0、
 * 借款明细无限长高、顶栏按钮被裁）全部是"读 CSS 看不出来、游戏里不对"的问题。
 * 因此在真正的 Chromium 里用 getBoundingClientRect() 量真实像素，再按四类规则判定。
 *
 * 默认覆盖 800×600、1024×768、常见笔记本、1080p、带鱼屏与 4K；可用 measure.ps1 -Tiers 指定。
 * 面板是 position:fixed + 100vw/100vh，所以**不能用嵌套 stage 模拟视口**（尺寸会不真实）。
 */

interface Assertion {
  name: string;
  ok: boolean;
  detail: string;
}

interface DiagRow {
  name: string;
  tier: string;
  scenario: string;
  x: number;
  y: number;
  w: number;
  h: number;
  scrollW: number;
  clientW: number;
  scrollH: number;
  clientH: number;
}

const results: {
  violations: Violation[];
  assertions: Assertion[];
  diag: DiagRow[];
  scenarios: string[];
  errors: string[];
} = { violations: [], assertions: [], diag: [], scenarios: [], errors: [] };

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
  const all = Array.from(document.querySelectorAll("." + styles.panel)) as HTMLElement[];
  for (const element of all) {
    if (!element.className.split(/\s+/).includes(styles.bankPanel)) {
      return element;
    }
  }
  return all.length > 0 ? all[0] : null;
}

function bankElement(): HTMLElement | null {
  return q("." + styles.bankPanel);
}

function tabButtons(): HTMLElement[] {
  const bar = q("." + styles.tabBar);
  if (!bar) {
    return [];
  }
  return Array.from(bar.querySelectorAll("button")) as HTMLElement[];
}

function tabGroupButtons(): HTMLElement[] {
  const bar = q("." + styles.tabGroups);
  if (!bar) {
    return [];
  }
  return Array.from(bar.querySelectorAll("button")) as HTMLElement[];
}

async function selectTab(index: number): Promise<boolean> {
  const buttons = tabButtons();
  if (index >= buttons.length) {
    return false;
  }
  buttons[index].click();
  // OffsetScroll 自己的测量轮询是 300ms；tab 内容 key={tab} 会重挂。
  await delay(600);
  await nextFrame();
  return true;
}

/** 自绘滚动条契约：内容高于可视窗口 ⇒ 必须存在滚动条，否则内容被裁且无法滚动。 */
function assertCustomScroll(scenario: string): void {
  const viewports = Array.from(
    document.querySelectorAll("." + styles.offsetViewport),
  ) as HTMLElement[];
  viewports.forEach((viewport, index) => {
    const content = viewport.firstElementChild as HTMLElement | null;
    const row = viewport.parentElement;
    const hasBar = !!(
      row &&
      Array.from(row.children).some((child) =>
        (child.getAttribute("class") || "").indexOf(styles.scrollBar) >= 0,
      )
    );
    const contentH = content ? content.offsetHeight : 0;
    const viewH = viewport.clientHeight;
    const needScroll = contentH > viewH + 4;
    assert(
      scenario + " 自绘滚动 #" + index + " 内容高则必须有滚动条",
      !needScroll || hasBar,
      "contentH=" + Math.round(contentH) + " viewH=" + Math.round(viewH) + " scrollbar=" + hasBar,
    );
  });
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
  assertCustomScroll(scenario);
}

async function runFundOnboardingChecks(panel: HTMLElement): Promise<void> {
  __setValues([{ group: "FinanceExchange", name: "fundOnboardingCompleted", value: false }]);
  await delay(80);
  // 「资管」在资产组里，先切组再点页签。
  const assetGroup = tabGroupButtons().find(
    (button) => (button.textContent || "").indexOf("资产") >= 0,
  ) as HTMLElement | undefined;
  assetGroup?.click();
  await delay(300);
  const opened = clickButtonByText(panel, "资管");
  await delay(200);
  const dialog = () => panel.querySelector("." + styles.guideCard) as HTMLElement | null;
  assert("基金引导首次进入资管可见", opened && !!dialog(), "首次进入资管页没有显示基金引导");
  if (!dialog()) {
    return;
  }
  assert(
    "基金引导第一步",
    (dialog()?.textContent || "").indexOf("资管是什么") >= 0,
    "基金引导没有停在第一步",
  );

  for (let index = 0; index < 3; index++) {
    const next = Array.from(dialog()?.querySelectorAll("button") || []).find(
      (button) => (button.textContent || "").trim() === "下一步",
    ) as HTMLButtonElement | undefined;
    assert("基金引导下一步 #" + index, !!next && !next.disabled, "下一步按钮不可用");
    next?.click();
    await delay(80);
  }

  const finish = Array.from(dialog()?.querySelectorAll("button") || []).find(
    (button) => (button.textContent || "").trim() === "去成立基金",
  ) as HTMLButtonElement | undefined;
  finish?.click();
  await delay(120);
  assert("基金引导可完成", !dialog(), "点击去成立基金后引导未关闭");
  const completed = triggerLog[triggerLog.length - 1];
  assert(
    "基金引导完成状态持久化",
    completed?.group === "FinanceExchange"
      && completed.name === "setFundOnboardingCompleted"
      && completed.args[0] === 1,
    "完成基金引导没有以 1/0 形式写入设置绑定",
  );

  // 后续审计不要再被引导遮住。
  __setValues([{ group: "FinanceExchange", name: "fundOnboardingCompleted", value: true }]);
  await delay(80);
}

async function runOnboardingChecks(panel: HTMLElement): Promise<void> {
  const dialog = () => panel.querySelector("." + styles.guideCard) as HTMLElement | null;
  assert("新手引导首次打开可见", !!dialog(), "首次进入没有显示引导");
  if (!dialog()) {
    return;
  }
  assert("新手引导第一步", (dialog()?.textContent || "").indexOf("先选一只股票") >= 0, "首次进入没有停在第一步");

  for (let index = 0; index < 3; index++) {
    const next = Array.from(dialog()?.querySelectorAll("button") || []).find(
      (button) => (button.textContent || "").trim() === "下一步",
    ) as HTMLButtonElement | undefined;
    assert("新手引导下一步 #" + index, !!next && !next.disabled, "下一步按钮不可用");
    next?.click();
    await delay(80);
  }
  const start = Array.from(dialog()?.querySelectorAll("button") || []).find(
    (button) => (button.textContent || "").trim() === "开始交易",
  ) as HTMLButtonElement | undefined;
  start?.click();
  await delay(120);
  assert("新手引导可完成", !dialog(), "点击开始交易后引导未关闭");
  const completed = triggerLog[triggerLog.length - 1];
  assert(
    "新手引导完成状态持久化",
    completed?.group === "FinanceExchange" && completed.name === "setOnboardingCompleted" && completed.args[0] === 1,
    "完成引导没有以 1/0 形式写入设置绑定",
  );

  const help = Array.from(panel.querySelectorAll("button")).find(
    (button) => (button.textContent || "").trim() === "引导",
  ) as HTMLButtonElement | undefined;
  help?.click();
  await delay(120);
  assert("新手引导顶栏可重播", !!dialog(), "点击顶栏引导没有重新打开");
  const close = Array.from(dialog()?.querySelectorAll("button") || []).find(
    (button) => (button.textContent || "").trim() === "关闭",
  ) as HTMLButtonElement | undefined;
  close?.click();
  await delay(120);
  assert("新手引导可关闭", !dialog(), "关闭按钮没有收起引导");
}

const ThrowOnRender = ({ fail }: { fail: boolean }) => {
  if (fail) {
    throw new Error("审计专用渲染失败");
  }
  return <div className={styles.guideCue}>界面已恢复</div>;
};

const ErrorRecoveryHarness = () => {
  const [fail, setFail] = React.useState(true);
  return (
    <ErrorBoundary
      tag="FinanceExchange"
      label="panel"
      fallback={(message, retry) => (
        <ExchangeFailure message={message} retry={() => { setFail(false); retry(); }} />
      )}
    >
      <ThrowOnRender fail={fail} />
    </ErrorBoundary>
  );
};

async function runErrorRecoveryChecks(): Promise<void> {
  const host = document.createElement("div");
  document.body.appendChild(host);
  const root = createRoot(host);
  root.render(React.createElement(ErrorRecoveryHarness, null));
  await delay(160);
  const overlay = host.querySelector("." + styles.errorRecoveryOverlay) as HTMLElement | null;
  assert("渲染错误恢复入口可见", !!overlay, "渲染异常后没有可见恢复层");
  assert(
    "渲染错误信息可见",
    (overlay?.textContent || "").indexOf("审计专用渲染失败") >= 0 &&
      (overlay?.textContent || "").indexOf("UI.log") >= 0,
    "恢复层没有显示错误消息与日志指引",
  );
  const retry = Array.from(overlay?.querySelectorAll("button") || []).find(
    (button) => (button.textContent || "").trim() === "重试加载",
  ) as HTMLButtonElement | undefined;
  retry?.click();
  await delay(160);
  assert("渲染错误可重试恢复", !host.querySelector("." + styles.errorRecoveryOverlay), "重试后恢复层仍在");
  assert("渲染错误恢复后内容返回", (host.textContent || "").indexOf("界面已恢复") >= 0, "重试后原子组件未恢复");
  root.unmount();
  host.remove();
}

async function runPanelTabs(prefix: string, panel: HTMLElement | null): Promise<void> {
  if (!panel) {
    assert(prefix + " 主面板仍在渲染", false, "panel=null（面板整棵消失）");
    return;
  }
  const body = q("." + styles.body);
  assert(
    prefix + " 正文容器高度可用",
    !!body && body.clientHeight >= 240,
    "bodyHeight=" + (body ? body.clientHeight : -1),
  );
  const overlay = panel.closest("." + styles.overlay) as HTMLElement | null;
  if (overlay?.getAttribute("data-fx-width") === "narrow") {
    const orderBar = q("." + styles.orderBar);
    assert(
      prefix + " 窄窗口下单区可滚动到达",
      !!orderBar && panel.scrollHeight >= orderBar.offsetTop + orderBar.offsetHeight,
      "panelScroll=" + panel.scrollHeight + " orderBottom=" + (orderBar ? orderBar.offsetTop + orderBar.offsetHeight : -1),
    );
  }
  const groups = tabGroupButtons();
  assert(prefix + " 右栏页签分组数量", groups.length === 4, "groups=" + groups.length);
  if (groups.length !== 4) {
    return;
  }
  let totalTabs = 0;
  for (let groupIndex = 0; groupIndex < groups.length; groupIndex++) {
    groups[groupIndex].click();
    await delay(600);
    await nextFrame();
    const count = tabButtons().length;
    totalTabs += count;
    assert(prefix + " 页签组内容 #" + groupIndex, count >= 1, "tabs=" + count);
    for (let index = 0; index < count; index++) {
      const ok = await selectTab(index);
      if (!ok) {
        assert(prefix + " 页签可点击 #" + groupIndex + "." + index, false, "按钮缺失");
        continue;
      }
      const label = (tabButtons()[index].textContent || "").replace(/\s+/g, "");
      if (["债券", "期权", "新股", "进阶", "席位", "财报"].indexOf(label) >= 0) {
        const guide = panelElement()?.querySelector("." + styles.featureGuide) as HTMLDetailsElement | null;
        const guideText = guide?.textContent || "";
        assert(
          prefix + " 高级玩法一句话说明 " + label,
          guideText.indexOf("玩法说明与解锁条件") >= 0 && guideText.indexOf("解锁 / 当前状态") >= 0,
          label + " 页缺少折叠说明或解锁状态",
        );
        (guide?.querySelector("summary") as HTMLElement | null)?.click();
        await delay(650);
        assert(prefix + " 高级玩法说明可展开 " + label, guide?.open === true, label + " 页说明无法展开");
      }
    // 交易所页签必须包含「政策评估」卡片（第一批 ②）。没有这条断言，
    // 卡片"没渲染"和"渲染了但没违规"在审计结果里长得一模一样（都是 0 违规）。
    if (label === "交易所") {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 政策评估卡片",
        text.indexOf("政策评估") >= 0,
        "交易所页签里找不到「政策评估」（卡片未渲染，或 mock 的 ext.policyImpact 没生效）",
      );
      assert(
        prefix + " 持仓集中度卡片",
        text.indexOf("持仓集中度") >= 0,
        "交易所页签里找不到「持仓集中度」（卡片未渲染）",
      );
      // 机构账本（T-20261106-006）：institutions[] 一直下发、界面此前零渲染。
      assert(
        prefix + " 机构账本卡片",
        text.indexOf("机构账本") >= 0 && text.indexOf("天际线资本") >= 0,
        "交易所页签看不到「机构账本 / 天际线资本」（ext.institutions 仍未消费）",
      );
      assert(
        prefix + " 机构账本板块偏好",
        text.indexOf("只做主板") >= 0 && text.indexOf("只做成长板") >= 0,
        "机构行没显示板块偏好（preferredBoard 没做 any/mainOnly/growthOnly 三态映射）",
      );
      assert(
        prefix + " 机构账本锁定态",
        text.indexOf("锁定至 D745120") >= 0,
        "锁定期内的机构没显示「锁定至 D…」（locked/lockedUntilDay 没被消费）",
      );
      assert(
        prefix + " 最近分红卡片",
        text.indexOf("最近分红") >= 0,
        "交易所页签里找不到「最近分红」（卡片未渲染）",
      );
      assert(
        prefix + " 公司行动提议卡片",
        text.indexOf("公司行动提议") >= 0,
        "交易所页签里找不到「公司行动提议」（卡片未渲染）",
      );
      // 并购套利（第二批 ⑦）：卡片的**风险提示**必须与标题一起出现。
      // 只断言标题不够 —— 少了那句「折价是承担失败风险的报酬」，玩家会以为是无风险捡钱。
      assert(
        prefix + " 并购套利卡片",
        text.indexOf("并购套利") >= 0,
        "交易所页签里找不到「并购套利」（卡片未渲染，或 mock 的 ext.mergerArbitrage 没生效）",
      );
      assert(
        prefix + " 并购套利风险提示",
        text.indexOf("承担失败风险的报酬") >= 0 && text.indexOf("跌回独立经营价") >= 0,
        "缺少「折价 = 承担失败风险的报酬 / 失败跌回独立经营价」提示（会被当成无风险捡钱）",
      );
    }

    // 两融口径（`docs/LEVERAGE-MARGIN-DESIGN.md` §六）：持仓表的担保比例汇总与超限标记。
    // 只在 full 场景断言 —— sparse 是**空态**场景（positions: []），本来就不该有汇总行。
    if (label.indexOf("持仓") === 0 && prefix.indexOf("sparse") < 0) {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 持仓担保比例",
        text.indexOf("担保最低") >= 0,
        "持仓页没有「担保最低 X%」汇总（collateralRatioPercent 没被消费）",
      );
      assert(
        prefix + " 持仓超限标记",
        text.indexOf("超限仓") >= 0,
        "高于股票杠杆上限的老仓没有「超限仓 N（只减不增）」（玩家会以为还能加仓）",
      );
      // 5% 大股东锁定（T-20261106-006）：blockHolder* 9 键一直下发，界面此前零渲染。
      assert(
        prefix + " 大股东锁定卡",
        text.indexOf("大股东锁定") >= 0 && text.indexOf("5% 总股本") >= 0,
        "持仓页看不到「大股东锁定 / ≥5% 总股本」（blockHolder* 仍未消费，玩家会以为平仓按钮坏了）",
      );
      assert(
        prefix + " 大股东锁定三桶",
        text.indexOf("3 仓被锁") >= 0 && text.indexOf("最短剩 4 天") >= 0,
        "锁定卡没按散户/大户/机构三桶显示仓数与最短剩余天数",
      );
      // 逐仓两融的**数据位置**（T-20261105-033）：真值在 ext.positionFinance[]，不在 positions[] 里。
      // mock 只给前 4 个仓发 121/133/168/145，其余仓位不出现（= 全款仓）⇒ 汇总行的最低值必须是 121。
      // 如果界面还在读 positions[].collateralRatioPercent，最低值会是 mock 旧值 128。
      assert(
        prefix + " 两融读 ext 合并",
        text.indexOf("担保最低 121%") >= 0,
        "担保最低值不是 121%（说明没把 ext.positionFinance 按 positionId 合进持仓，还在读核心 positions[]）",
      );
    }

    // 账户区的融资行：有负债才显示，显示时必须同时给利率与今日利息。
    if ((label.indexOf("账户") === 0 || label.indexOf("资金") === 0) && prefix.indexOf("sparse") < 0) {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 账户融资行",
        text.indexOf("融资 ") >= 0 && text.indexOf("今日利息") >= 0,
        "账户区没有「融资 X% · 负债 · 今日利息」（financeDebt 没被消费）",
      );
      // 账户级两融同样只在 ext（T-20261105-033）：mock 的 ext.financeDebt = $51.23 亿、利率 8.5%，
      // 而核心 account 上放的是 48.23 亿 / 8% —— 界面显示前者才证明它优先读了 ext、而不是回退到旧键。
      assert(
        prefix + " 融资行读 ext 负债",
        text.indexOf("51.23 亿") >= 0,
        "融资负债显示的不是 ext.financeDebt（$51.23 亿），说明界面还在读核心 account.financeDebt",
      );
      assert(
        prefix + " 融资行读 ext 利率",
        text.indexOf("8.50%") >= 0,
        "融资利率不是 ext.financeRatePercent（8.50%），说明利率仍取核心键的默认 8%",
      );
      // 战绩对比（T-20261105-042）：startingCapital 此前在 types 里声明、界面零消费 ——
      // 玩家只能看到绝对金额，判断不了自己跑赢还是跑输。三条数都按 mock 手算：
      // 我的收益 =（已实现 9,876,543,210.98 + 未结算 −1,234,567,890.12）÷ 期初 8,888,888,888.88 = +97.2%
      // 大盘     =（3,421.78 − 1,000）÷ 1,000 = +242.2%
      // 超额     = +97.2% − 242.2% = −145.0 个点 ⇒ 跑输
      assert(
        prefix + " 战绩·我的收益",
        text.indexOf("我的收益 +97.2%") >= 0,
        "资金页看不到「我的收益 +97.2%」（startingCapital 仍未消费，或分母取错成 equity）",
      );
      assert(
        prefix + " 战绩·大盘与超额",
        text.indexOf("大盘 +242.2%") >= 0 && text.indexOf("跑输 145.0 个点") >= 0,
        "缺少大盘基准或超额对比（跑输 145.0 个点），玩家判断不了自己有没有跑赢大盘",
      );
    }

    // 期权页签（0.6.9 之后的新玩法）：断言"卡片真的渲染 + mock 的 ext.optionChain 生效"。
    // 没有这几条，期权页"渲染成空态"和"渲染了 20 张合约但无违规"在结果里都是 0 违规，分不清。
    if (label === "期权") {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 期权链卡片",
        text.indexOf("期权链") >= 0,
        "期权页签里找不到「期权链」（组件未渲染）",
      );
      assert(
        prefix + " 期权链表头",
        text.indexOf("行权价") >= 0 && text.indexOf("看涨") >= 0 && text.indexOf("看跌") >= 0,
        "期权链缺 T 型表头（行权价 / 看涨 / 看跌），说明 mock 的 ext.optionChain 没生效",
      );
      assert(
        prefix + " 期权口径说明",
        text.indexOf("到期现金交割") >= 0 && text.indexOf("Black-Scholes") >= 0,
        "缺少「欧式 · 到期现金交割 · Black-Scholes」口径说明（玩家会当成美式期权去提前行权）",
      );
      assert(
        prefix + " 期权标的行",
        text.indexOf("SKYH") >= 0,
        "找不到 mock 标的 SKYH（期权链分组逻辑没吃到数据）",
      );
      assert(
        prefix + " 期权持仓表",
        text.indexOf("我的期权") >= 0 && text.indexOf("浮动盈亏") >= 0,
        "找不到「我的期权 / 浮动盈亏」表（mock 的 ext.options 没生效，或持仓表被条件裁掉）",
      );
      // 平仓（T-20261105-022）：玩家买了期权必须能中途止损，只能拿到期是最大体验缺口。
      // 这三条分别防"列根本没渲染"/"有按钮但拿不出金额"/"到期日还能平仓（会和当日结算抢同一笔）"。
      assert(
        prefix + " 期权平仓列",
        text.indexOf("平仓") >= 0,
        "持仓表没有「平仓」列（C# 未下发 optionBidPrice 时也该保留列头，只是按钮不可点）",
      );
      assert(
        prefix + " 期权全平可收回",
        text.indexOf("全平可收回") >= 0,
        "缺少「全平可收回 X（即时盈亏 ±Y）」汇总 —— 玩家看不到现在平仓到底能拿回多少钱",
      );
      const closeRoot = panelElement() || panel;
      const closeBtns = closeRoot
        ? (Array.from(closeRoot.querySelectorAll("button")) as HTMLElement[]).filter(
            (b) => (b.textContent || "").trim() === "平",
          )
        : [];
      assert(
        prefix + " 期权平仓按钮",
        closeBtns.length > 0,
        "持仓行没有「平」按钮（onClose 没接到 OptionChainPanel）",
      );
      assert(
        prefix + " 期权到期日不可平",
        closeBtns.some((b) => (b as HTMLButtonElement).disabled),
        "到期日当天的持仓仍可点「平」（应置灰，只能等当日现金交割）",
      );
    }

    // 财报页签（0.7.0 之后的新玩法）：断言"两张表真的渲染 + mock 的 ext.earnings 生效"。
    // 只在 full 场景断言 —— sparse 场景用的是同一份 ext，断在 sparse 上等于重复测一遍。
    if (label === "财报" && prefix.indexOf("sparse") < 0) {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 财报页标题",
        text.indexOf("季度财报") >= 0,
        "财报页签里找不到「季度财报」（EarningsPanel 未渲染）",
      );
      assert(
        prefix + " 财报在途预告表",
        text.indexOf("在途业绩预告") >= 0 && text.indexOf("披露前 5 天") >= 0,
        "缺少「在途业绩预告」表（mock 的 ext.earningsGuidance 没生效）",
      );
      assert(
        prefix + " 财报披露记录表",
        text.indexOf("最近财报") >= 0 && text.indexOf("实际 EPS") >= 0 && text.indexOf("超预期") >= 0,
        "缺少「最近财报」表头（披露日 / 标的 / 预告区间 / 实际 EPS / 超预期）",
      );
      // 定性标签必须用 C# 下发的原文：这几条防"前端自己按阈值重拼标签"（阈值一改就分叉）。
      assert(
        prefix + " 财报定性标签",
        text.indexOf("业绩暴雷") >= 0 && text.indexOf("大幅预增") >= 0 && text.indexOf("符合预期") >= 0,
        "找不到三种定性标签（earningsLabel 原文没用上，或前端自己拼了标签）",
      );
      // 估值锚封顶必须能在界面上看到 ×1.25 / ×0.75，否则玩家不知道"重定标有上限"。
      assert(
        prefix + " 财报估值锚封顶",
        text.indexOf("×1.25") >= 0 && text.indexOf("×0.75") >= 0,
        "看不到估值锚的上下封顶（×1.25 / ×0.75），超预期被误读成可以无限重定标",
      );
      // 口径说明：财报不只是数字，它会改动合理估值 —— 少了这句玩家不会拿它做决策。
      assert(
        prefix + " 财报口径说明",
        text.indexOf("重定标") >= 0 && text.indexOf("封顶") >= 0,
        "缺少「超预期 → 估值锚重定标（封顶 25%）」口径说明（会被当成纯数字面板）",
      );
    }

    // 打新页签（一级市场）：断言"招股表 + 我的申购表真的渲染 + mock 的 ext.ipo 生效"。
    // 只在 full 场景断言 —— sparse 场景用的是同一份 ext，断在 sparse 上等于重复测一遍。
    if (label === "新股" && prefix.indexOf("sparse") < 0) {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 打新页标题",
        text.indexOf("打新") >= 0,
        "新股页签里找不到「打新」（IpoPanel 未渲染）",
      );
      assert(
        prefix + " 打新口径说明",
        text.indexOf("打新赚的是折价") >= 0 && text.indexOf("超购倍数") >= 0,
        "缺少「折价 10%~20% / 超购倍数」口径说明（玩家不会懂为什么已挂牌的票还能打新）",
      );
      assert(
        prefix + " 招股表表头",
        text.indexOf("发行价") >= 0 && text.indexOf("超购") >= 0 && text.indexOf("中签率") >= 0,
        "招股表缺表头（发行价 / 超购 / 中签率），说明 mock 的 ext.ipo 没生效",
      );
      assert(
        prefix + " 招股表数据行",
        text.indexOf("6018") >= 0 && text.indexOf("城市能源") >= 0,
        "找不到 mock 新股 6018 城市能源（招股表没吃到数据）",
      );
      // 热度与破发风险必须用 C# 原文（极热 / 冷清 / 破发高），这几条防"前端按倍数自己重拼标签"。
      assert(
        prefix + " 打新热度标签",
        text.indexOf("极热") >= 0 && text.indexOf("冷清") >= 0,
        "找不到「极热 / 冷清」热度标签（ipoHotLabel 原文没用上，或前端自己拼了标签）",
      );
      assert(
        prefix + " 打新破发风险",
        text.indexOf("破发高") >= 0,
        "找不到「破发高」（ipoBreakRiskLabel 原文没用上）",
      );
      assert(
        prefix + " 我的申购表",
        text.indexOf("我的申购") >= 0 && text.indexOf("退款") >= 0 && text.indexOf("盈亏") >= 0,
        "缺少「我的申购」表（mock 的 ext.ipoSubscriptions 没生效）",
      );
      // 三种结算状态必须都能看到：冻结中 / 已中签 / 未中签（缺一种就说明状态映射漏了分支）。
      assert(
        prefix + " 打新三种状态",
        text.indexOf("冻结中") >= 0 && text.indexOf("已中签") >= 0 && text.indexOf("未中签") >= 0,
        "申购记录缺「冻结中 / 已中签 / 未中签」之一（subscriptionStatus 漏了分支）",
      );
      // 盈亏只在已上市那笔显示：6002 中 1 签 = 1,000 股 ×（87.50 − 85.04）= 2,460 元。
      // 这个数是**界面用 assets 现价算的**（现价 − 发行价）× 中签股数，查不到价就不显示。
      assert(
        prefix + " 打新上市盈亏",
        text.indexOf("2,460元") >= 0,
        "已上市申购看不到盈亏 +2,460 元（priceOf 现价没接上，或中签股数与发行价对不上）",
      );
      const ipoRoot = panelElement() || panel;
      const subBtns = ipoRoot
        ? (Array.from(ipoRoot.querySelectorAll("button")) as HTMLElement[]).filter(
            (b) => (b.textContent || "").trim() === "申",
          )
        : [];
      assert(
        prefix + " 打新申购按钮",
        subBtns.length >= 3,
        "招股表没有「申」按钮（onSubscribe 没接到 IpoPanel）",
      );
      assert(
        prefix + " 打新已截止不可申",
        subBtns.some((b) => (b as HTMLButtonElement).disabled),
        "已过截止日的新股仍可点「申」（应置灰，申购窗口由 C# 判定）",
      );
    }

    if (label === "资管" && prefix.indexOf("sparse") < 0) {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 资管基金卡片",
        text.indexOf("稳健增长") >= 0 && text.indexOf("红利低波") >= 0,
        "资管页没有渲染基金卡片（ext.funds 没被消费）",
      );
      assert(
        prefix + " 资管外部高水位与市民费",
        text.indexOf("外部高水位金额") >= 0 && text.indexOf("市民交易费") >= 0,
        "资管页缺外部高水位金额 / 市民交易费列",
      );
      assert(
        prefix + " 资管已清盘行",
        text.indexOf("已清盘") >= 0,
        "资管页没有显示已清盘留痕",
      );
      assert(
        prefix + " 资管净值曲线与回撤",
        text.indexOf("近期净值") >= 0 && text.indexOf("最大回撤") >= 0,
        "资管页缺净值曲线 / 最大回撤（fundNavHistory / fundDrawdown 没被消费）",
      );
      assert(
        prefix + " 资管近3日简报",
        text.indexOf("近 3 日策略盈亏") >= 0 && text.indexOf("近 3 日成本") >= 0,
        "资管页缺近 3 日简报（fundReport* 没被消费）",
      );
      assert(
        prefix + " 资管策略权重",
        text.indexOf("策略权重") >= 0,
        "资管页缺策略权重块（fundBasket 没被消费）",
      );

      // ===== 任务卡 A005：净值解释 / 清盘确认 / 可访问性 =====
      const fundRoot = panelElement() || panel;

      // ① 净值解释卡：可折叠展开；费用拆分必须如实——调仓费没有累计快照键，
      //    只能明示「未单独下发」并列出口径，绝不能臆造 0 或自己按费率推。
      const navExplain = fundRoot
        ? (Array.from(fundRoot.querySelectorAll("details")).find((node) =>
            (node.querySelector("summary")?.textContent || "").indexOf("净值解释") >= 0,
          ) as HTMLDetailsElement | undefined)
        : undefined;
      assert(prefix + " 资管净值解释卡", !!navExplain, "基金卡缺少「净值解释」折叠卡（A005 ①）");
      if (navExplain) {
        (navExplain.querySelector("summary") as HTMLElement).click();
        await delay(160);
        const detail = navExplain.textContent || "";
        assert(
          prefix + " 净值解释期初期末",
          detail.indexOf("期初净值") >= 0 && detail.indexOf("期末净值") >= 0 && detail.indexOf("区间涨跌") >= 0,
          "净值解释缺期初 / 期末 / 区间涨跌（fundNavHistory 没做口径化展示）",
        );
        assert(
          prefix + " 净值解释费用拆分",
          detail.indexOf("管理费累计") >= 0 && detail.indexOf("业绩报酬累计") >= 0 && detail.indexOf("费用合计") >= 0,
          "费用拆分缺管理费 / 业绩报酬 / 合计（fundMgmtFeePaid / fundPerfFeePaid 没被消费）",
        );
        assert(
          prefix + " 净值解释调仓费缺键如实标注",
          detail.indexOf("调仓费累计") >= 0 && detail.indexOf("未单独下发") >= 0,
          "调仓费没有累计快照键（只有近 3 日口径 fundReportFee），必须显示「未单独下发」而不是臆造 0",
        );
        assert(
          prefix + " 净值解释缺口与净流",
          detail.indexOf("外部净流") >= 0 && detail.indexOf("市民结算缺口") >= 0,
          "净值解释缺外部净流 / 市民结算缺口行",
        );
        (navExplain.querySelector("summary") as HTMLElement).click();
        await delay(80);
      }

      // ② 清盘确认框：先「Esc 可取消且不发触发器」，再「确认才发 closeFund」，
      //    参数必须是基金 id 的单字符串字段。
      const fundCloseButton = () =>
        fundRoot
          ? (Array.from(fundRoot.querySelectorAll("button")).find(
              (button) => (button.textContent || "").trim() === "清盘",
            ) as HTMLElement | undefined)
          : undefined;
      const fundLayer = () => document.querySelector("." + styles.fundConfirmLayer) as HTMLElement | null;
      const closeFundCount = () => triggerLog.filter((entry) => entry.name === "closeFund").length;
      const baselineCloseTriggers = closeFundCount();
      if (!fundCloseButton()) {
        assert(prefix + " 资管清盘按钮", false, "基金卡没有「清盘」按钮（A005 ② 无从验收）");
      } else {
        fundCloseButton()?.click();
        await delay(160);
        const layer = fundLayer();
        assert(prefix + " 清盘确认框弹出", !!layer, "点「清盘」直接执行了（点一下就是不可逆清仓，必须先弹确认框）");
        const layerText = layer ? layer.textContent || "" : "";
        assert(
          prefix + " 清盘确认份额与兑付",
          layerText.indexOf("玩家份额") >= 0 && layerText.indexOf("外部份额") >= 0 &&
            layerText.indexOf("预计兑付") >= 0 && layerText.indexOf("合计兑付") >= 0,
          "确认框缺玩家 / 外部份额或预计兑付（清盘后果没被量化展示）",
        );
        assert(
          prefix + " 清盘确认兑付金额",
          layerText.indexOf("1,234.50亿") >= 0 && layerText.indexOf("289.57亿") >= 0,
          "预计兑付不对（玩家 1000 亿份 × 1.2345 = 1,234.50 亿；外部 23,456,789,012 份 × 1.2345 ≈ 289.57 亿）",
        );
        document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape" }));
        await delay(160);
        assert(
          prefix + " 清盘确认可 Esc 取消",
          !fundLayer() && closeFundCount() === baselineCloseTriggers,
          "Esc 没有关掉确认框，或取消路径也发了 closeFund 触发器（危险操作必须可以键盘反悔）",
        );
        fundCloseButton()?.click();
        await delay(140);
        const confirmButton = Array.from((fundLayer() || document.body).querySelectorAll("button")).find(
          (button) => (button.textContent || "").indexOf("确认清盘") >= 0,
        ) as HTMLElement | undefined;
        assert(prefix + " 清盘确认按钮", !!confirmButton, "确认框里找不到「确认清盘」按钮");
        confirmButton?.click();
        await delay(160);
        assert(
          prefix + " 清盘确认发触发器",
          !fundLayer() && closeFundCount() === baselineCloseTriggers + 1,
          "确认后确认框应关闭且只发一次 closeFund（found=" + (closeFundCount() - baselineCloseTriggers) + "）",
        );
        const lastClose = triggerLog[triggerLog.length - 1];
        assert(
          prefix + " 清盘触发器参数",
          lastClose && lastClose.name === "closeFund" && lastClose.args[0] === "fund-1-742600",
          "closeFund 参数应是基金 id 单字符串 fund-1-742600（got " + (lastClose ? String(lastClose.args[0]) : "none") + "）",
        );

        // 市民池关闭 + 仍有外部份额：确认框必须提示「引擎将拒绝清盘并保留权益」（T008 规则）。
        const poolOffSnapshot = makeFullSnapshot();
        if (poolOffSnapshot.ext) {
          poolOffSnapshot.ext.fundPoolAvailable = 0;
        }
        await applySnapshot(poolOffSnapshot);
        await delay(200);
        fundCloseButton()?.click();
        await delay(160);
        assert(
          prefix + " 市民池关闭的清盘告警",
          (fundLayer()?.textContent || "").indexOf("拒绝清盘") >= 0,
          "市民资金池未启用且外部份额 > 0 时，确认框缺「引擎将拒绝清盘并保留权益」告警",
        );
        document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape" }));
        await delay(140);
        // 恢复满数据快照，给后续分组 / 收尾断言用。
        await applySnapshot(makeFullSnapshot());
        await delay(200);
      }

      // ③ 禁用原因内联 + aria-live：金额输非法值时原因必须可见可读，而不是只有悬停 title。
      const fundText = () => (panelElement() || panel).textContent || "";
      const flowInput = fundRoot
        ? (Array.from(fundRoot.querySelectorAll("input")).find((node) =>
            (node.getAttribute("title") || "").indexOf("申购 / 赎回金额") >= 0,
          ) as HTMLInputElement | undefined)
        : undefined;
      assert(
        prefix + " 申赎金额输入表单标签",
        !!flowInput && flowInput.getAttribute("aria-label") === "申购 / 赎回金额（元）",
        "金额输入缺 aria-label（A005 ③ 表单标签）",
      );
      if (flowInput) {
        const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value")?.set;
        const setFlow = (value: string) => {
          setter?.call(flowInput, value);
          flowInput.dispatchEvent(new Event("input", { bubbles: true }));
        };
        setFlow("0");
        await nextFrame();
        assert(
          prefix + " 金额过低原因内联",
          fundText().indexOf("金额低于 1 万") >= 0,
          "输入 0 元时看不到「金额低于 1 万」的禁用原因（只有 title 悬停提示，键盘 / 读屏用户不可达）",
        );
        assert(
          prefix + " 禁用原因走 aria-live",
          !!fundRoot?.querySelector('[aria-live="polite"]'),
          "禁用原因容器没有 aria-live（读屏不会播报状态变化）",
        );
        setFlow("999999999999999");
        await nextFrame();
        assert(
          prefix + " 现金不足原因内联",
          fundText().indexOf("账户现金不足") >= 0 && fundText().indexOf("超过持仓市值") >= 0,
          "输入超额金额时看不到「账户现金不足 / 超过持仓市值」申购与赎回各自的禁用原因",
        );
        setFlow("10000");
        await nextFrame();
      }

      // 创建区：满 mock 已达上限 + 未填名称 → 两条原因必须内联可见。
      assert(
        prefix + " 创建禁用原因内联",
        fundText().indexOf("已达基金数量上限") >= 0 && fundText().indexOf("请输入基金名称") >= 0,
        "成立基金按钮置灰但看不到「已达上限 / 请输入基金名称」原因",
      );

      // 焦点高对比描边（A005 ③）：聚焦后必须有 2px 金色 outline。
      const probeButton = fundRoot
        ? (fundRoot.querySelector("." + styles.fundFocusAid + " button") as HTMLElement | null) || undefined
        : undefined;
      if (probeButton) {
        probeButton.focus();
        const outlineWidth = window.getComputedStyle(probeButton).outlineWidth;
        assert(
          prefix + " 焦点高对比描边",
          outlineWidth === "2px",
          "聚焦后按钮没有 2px 高对比描边（got " + outlineWidth + "）——键盘用户无法判断焦点位置",
        );
        probeButton.blur();
      }
    }

    if (label === "进阶" && prefix.indexOf("sparse") < 0) {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 进阶三张卡",
        text.indexOf("分批出货") >= 0 && text.indexOf("接大宗") >= 0 && text.indexOf("指数定投") >= 0,
        "进阶页缺卡片（分批出货 / 接大宗 / 指数定投 至少一张没渲染）",
      );
      // estimatedDays = -1 是哨兵值：必须显示「无成交」，绝不能把 -1 当天数画出来。
      assert(
        prefix + " 分批无成交日",
        text.indexOf("无成交") >= 0 && text.indexOf("-1 天") < 0,
        "分批单在 estimatedDays = -1 时没显示「无成交」（显示成 -1 天会让玩家以为数据坏了）",
      );
      // 锁定排除列：分批 #1 被 5% 举牌锁排除 2,000 股，这一列不显示玩家会以为单子卡住。
      assert(
        prefix + " 分批锁定排除",
        text.indexOf("锁定") >= 0 && text.indexOf("2,000") >= 0,
        "分批表没有「锁定」列或没显示被锁的 2,000 股（lockExcluded 没被消费）",
      );
      // 大宗：折价率直读 C#（9.40%），接满的那笔按钮必须置灰。
      assert(
        prefix + " 大宗折价与对手方",
        text.indexOf("9.40%") >= 0 && text.indexOf("天际线资本") >= 0,
        "大宗表没有折价率 9.40% 或对手方（discountPercent / counterparty 没被消费）",
      );
      const root = panelElement() || panel;
      const acceptBtns = root
        ? (Array.from(root.querySelectorAll("button")) as HTMLElement[]).filter(
            (b) => (b.textContent || "").trim() === "接",
          )
        : [];
      assert(
        prefix + " 大宗接单按钮",
        acceptBtns.length >= 2 && acceptBtns.some((b) => (b as HTMLButtonElement).disabled),
        "大宗表没有「接」按钮，或已接满的那笔仍可点（应按 remaining = 0 置灰）",
      );
      // 定投：跳过原因必须显示（现金不足），否则玩家会以为定投坏了。
      assert(
        prefix + " 定投跳过原因",
        text.indexOf("跳过 2 次") >= 0 && text.indexOf("现金不足") >= 0,
        "定投卡没显示「跳过 2 次 / 上次：现金不足」（lastSkipReason 没被消费）",
      );
      assert(
        prefix + " 定投均价与份额",
        text.indexOf("15.20 万股") >= 0 && text.indexOf("32.89") >= 0,
        "定投卡没显示累计 15.20 万股 / 均价 32.89（shares / avgCost 没被消费，或前端自己又算了一遍）",
      );
    }

    if (label === "席位" && prefix.indexOf("sparse") < 0) {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 席位表数据",
        text.indexOf("SKYH") >= 0 && text.indexOf("已举旗") >= 0,
        "席位页没显示 mock 的 SKYH / 已举旗（ext.directorSeats 没被消费）",
      );
      // 已持天数 = currentDay − seatDay。currentDay 没接线时这里会变成 -745,080 这种负数，
      // 而负数不会触发任何几何审计 —— 只能靠内容断言兜住。
      assert(
        prefix + " 席位已持天数非负",
        text.indexOf("-745") < 0,
        "席位页出现负数天数（`currentDay` 传了 0，没接快照的当前日）",
      );
      // mock 的 ext.currentDay = 745100：席位 #1 占席 745080 ⇒ 已持 20 天；
      // 席位 #2 占席 745040 ⇒ 已持 60 天。没接 currentDay 时这两格都是「—」。
      assert(
        prefix + " 席位已持天数用 currentDay",
        text.indexOf("20 天") >= 0 && text.indexOf("60 天") >= 0,
        "席位页没有「已持 20 天 / 60 天」（ext.currentDay 没传到 DirectorSeatPanel，仍显示「—」）",
      );
      // 冷却剩余 = nextReadyDay − currentDay：745110 − 745100 = 10 天；745120 − 745100 = 20 天。
      // 这两个数只在 currentDay 存在时才算得出；缺键时面板降级成绝对日「D745110」。
      assert(
        prefix + " 席位冷却剩余用 currentDay",
        text.indexOf("10 天") >= 0 && text.indexOf("20 天") >= 0,
        "席位页冷却列没显示「还剩 10 天 / 20 天」（说明仍在显示绝对日，currentDay 未生效）",
      );
    }

    if (label === "债券" && prefix.indexOf("sparse") < 0) {
      const text = (panelElement() || panel).textContent || "";
      assert(
        prefix + " 可转债卡片",
        text.indexOf("可转债") >= 0 && text.indexOf("CVB-A0") >= 0,
        "债券页看不到「可转债 / CVB-A0」（ext.convertibleBonds 没被消费，或面板没挂进债券页）",
      );
      // 转股价值与面值(100)的比较：112.40 ⇒ 划算、91.25 ⇒ 不如持债。这两个词就是玩家的决策依据。
      assert(
        prefix + " 可转债划算判定",
        text.indexOf("转股划算") >= 0 && text.indexOf("不如持债") >= 0,
        "可转债没显示「转股划算 / 不如持债」（conversionValue 没跟面值 100 比，玩家看不出该不该转）",
      );
      assert(
        prefix + " 可转债转股价值",
        text.indexOf("112.40") >= 0 && text.indexOf("91.25") >= 0,
        "转股价值数字不对（应直读 convertibleBondConversionValue，不得前端按现价重算）",
      );
      // 连击进度：强赎 26/30 与回售 28/30 都必须出现——这是"还有几天触发条款"的唯一线索。
      assert(
        prefix + " 可转债连击进度",
        text.indexOf("强赎 26/30") >= 0 && text.indexOf("回售 28/30") >= 0,
        "可转债没显示「强赎 26/30 / 回售 28/30」（above130 / below70 连击没被消费）",
      );
      // 没持有的那张「全转」必须置灰：否则玩家点下去只会得到一句"没有持仓"。
      const bondRoot = panelElement() || panel;
      const convertBtns = bondRoot
        ? (Array.from(bondRoot.querySelectorAll("button")) as HTMLElement[]).filter(
            (b) => (b.textContent || "").trim() === "全转",
          )
        : [];
      assert(
        prefix + " 可转债全转按钮",
        convertBtns.length >= 3 && convertBtns.some((b) => (b as HTMLButtonElement).disabled),
        "可转债「全转」按钮缺失，或没持仓的那张仍可点（应按 faceValue = 0 置灰）",
      );
      assert(
        prefix + " 可转债买入面值输入",
        text.indexOf("买入面值") >= 0,
        "缺「买入面值」输入（buyConvertibleBond 的第二个参数没有入口）",
      );
    }

    runAudit(prefix + "/tab:" + label, panelElement() || panel);
    }
  }
  assert(prefix + " 可访问页签总数", totalTabs === 15, "tabs=" + totalTabs);

  const panelText = (panelElement() || panel).textContent || "";
  assert(
    prefix + " 下单方向语义",
    panelText.indexOf("买入·开多") >= 0 && panelText.indexOf("卖出·开空") >= 0,
    "下单区没有明确区分开多与开空",
  );
  assert(prefix + " 保证金风险预览", panelText.indexOf("保证金占用") >= 0, "缺少保证金占用预览");

  const searchInput = q("." + styles.assetSearchInput) as HTMLInputElement | null;
  assert(prefix + " 标的搜索入口", !!searchInput, "找不到标的搜索输入框");
  if (searchInput) {
    const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value")?.set;
    setter?.call(searchInput, "SKYH");
    searchInput.dispatchEvent(new Event("input", { bubbles: true }));
    await nextFrame();
    const root = panelElement() || panel;
    const matchingRows = root.querySelectorAll("." + styles.assetItem);
    assert(prefix + " 标的名称代码搜索", matchingRows.length === 1, "rows=" + matchingRows.length);
    setter?.call(searchInput, "__NO_MATCHING_ASSET__");
    searchInput.dispatchEvent(new Event("input", { bubbles: true }));
    await nextFrame();
    assert(prefix + " 搜索无结果提示", !!root.querySelector("." + styles.assetEmpty), "缺少空结果提示");
    const submitButton = Array.from(root.querySelectorAll("button")).find(
      (button) => (button.textContent || "").trim() === "确认开多",
    ) as HTMLButtonElement | undefined;
    assert(
      prefix + " 搜索无结果禁止下单",
      !!submitButton?.disabled,
      "搜索无结果时仍可对旧标的提交委托",
    );
    assert(
      prefix + " 搜索无结果反馈",
      (root.textContent || "").indexOf("未找到匹配标的，请清除搜索") >= 0,
      "搜索无结果时没有明确说明需要重新选择标的",
    );
    const clearButton = root.querySelector("." + styles.assetSearchClear) as HTMLElement | null;
    clearButton?.click();
    await nextFrame();
    assert(prefix + " 搜索可清除", (searchInput.value || "").length === 0, "清除后输入仍非空");
  }

  // 杠杆上限说明：股票区间从 20x 收到 2.8x 后必须解释，否则玩家会以为滑块坏了。
  const lowerText = (panelElement() || panel).textContent || "";
  assert(
    prefix + " 杠杆上限说明",
    lowerText.indexOf("股票最高") >= 0 || lowerText.indexOf("非两融标的") >= 0,
    "下单区没有「股票最高 Xx」或「非两融标的」说明（杠杆区间被收窄却不解释）",
  );
}

async function runViewportStateChecks(): Promise<void> {
  assert("尺寸分档边界", fxSizeOf(1890, 1080) === "standard", "1920 屏幕的实际视口 1890 应保持标准三栏");
  assert("窄窗口分档", fxWidthOf(800) === "narrow" && fxWidthOf(1280) === "regular", "窄窗口阈值错误");
  assert("矮窗口密度", fxDensityOf(720) === "dense" && fxDensityOf(1080) === "normal", "矮窗口阈值错误");

  const overlay = panelElement()?.closest("." + styles.overlay) as HTMLElement | null;
  if (!overlay) {
    assert("尺寸状态根节点", false, "overlay=null");
    return;
  }
  const originalWidth = window.innerWidth;
  const originalHeight = window.innerHeight;
  const setViewport = (width: number, height: number) => {
    Object.defineProperty(window, "innerWidth", { configurable: true, value: width });
    Object.defineProperty(window, "innerHeight", { configurable: true, value: height });
  };
  const restoreViewport = () => {
    setViewport(originalWidth, originalHeight);
    window.dispatchEvent(new Event("resize"));
  };

  try {
    setViewport(900, 600);
    window.dispatchEvent(new Event("resize"));
    await delay(120);
    assert(
      "resize 事件更新尺寸档位",
      overlay.getAttribute("data-fx-width") === "narrow" &&
        overlay.getAttribute("data-fx-density") === "dense",
      "resize 后根节点属性未更新",
    );

    restoreViewport();
    await delay(120);
    assert(
      "恢复尺寸更新窄窗口档位",
      overlay.getAttribute("data-fx-width") ===
        (fxWidthOf(originalWidth) === "narrow" ? "narrow" : null),
      "恢复后窄窗口属性与原视口不一致",
    );

    setViewport(900, 600);
    await delay(650);
    assert(
      "轮询兜底更新尺寸档位",
      overlay.getAttribute("data-fx-width") === "narrow",
      "未派发 resize 时轮询没有更新档位",
    );
  } finally {
    restoreViewport();
    await delay(120);
  }
}

function clickButtonByText(root: HTMLElement, text: string): boolean {
  const buttons = Array.from(root.querySelectorAll("button")) as HTMLElement[];
  for (const button of buttons) {
    if ((button.textContent || "").indexOf(text) >= 0) {
      button.click();
      return true;
    }
  }
  return false;
}

async function applySnapshot(snapshot: unknown): Promise<void> {
  __setValues([
    { group: "FinanceExchange", name: "snapshot", value: snapshot },
    { group: "FinanceExchange", name: "smallWindowMode", value: false },
    { group: "FinanceExchange", name: "uiScalePercent", value: 100 },
    { group: "ExchangeBuilding", name: "snapshot", value: buildingCenterSnapshot },
  ]);
  await delay(900);
  await nextFrame();
}

/** 关键容器的几何数据（交付里的「三档测量数据」）。 */
const DIAG_KEYS = [
  "topBar",
  "topBarLeft",
  "topBarRight",
  "indexBlock",
  "body",
  "colLeft",
  "colCenter",
  "colRight",
  "tabBar",
  "tabBarButton",
  "tabBadge",
  "colLeftInner",
  "factorGrid",
  "distRow",
  "quoteStat",
  "smallStat",
  "orderBar",
  "orderMain",
  "orderControls",
  "orderQty",
  "orderPreview",
  "orderAction",
  "impactNote",
  "selectorHead",
  "metricsGrid",
  "metricCell",
  "assetItem",
  "quoteTop",
  "quoteStats",
  "bookRow",
  "fillGrid",
  "tableRow",
  "leaderHead",
  "leaderSeatRow",
  "eventRow",
  "pickRow",
  "auctionRow",
  "settlementRow",
  "bankTwoCol",
  "bankOpsRow",
  "bankRateRow",
  "pairFlow",
  "pairItem",
  "orderFeedback",
  "dragHead",
  "previewRow",
];

function captureDiag(scenario: string, panel: HTMLElement): void {
  const tier = window.innerWidth + "x" + window.innerHeight;
  const panelRect = panel.getBoundingClientRect();
  results.diag.push({
    name: "PANEL",
    tier,
    scenario,
    x: Math.round(panelRect.left),
    y: Math.round(panelRect.top),
    w: Math.round(panelRect.width),
    h: Math.round(panelRect.height),
    scrollW: panel.scrollWidth,
    clientW: panel.clientWidth,
    scrollH: panel.scrollHeight,
    clientH: panel.clientHeight,
  });
  for (const key of DIAG_KEYS) {
    const cls = (styles as Record<string, string>)[key];
    if (!cls) {
      continue;
    }
    const element = document.querySelector("." + cls) as HTMLElement | null;
    if (!element) {
      continue;
    }
    const rect = element.getBoundingClientRect();
    results.diag.push({
      name: key,
      tier,
      scenario,
      x: Math.round(rect.left),
      y: Math.round(rect.top),
      w: Math.round(rect.width),
      h: Math.round(rect.height),
      scrollW: element.scrollWidth,
      clientW: element.clientWidth,
      scrollH: element.scrollHeight,
      clientH: element.clientHeight,
    });
  }
}

/**
 * 截图模式（?shot=main / ?shot=bank）：只把面板渲染出来就停，交给
 * msedge --screenshot 逐档出图（三档截图验收用）。不跑审查、不写 #result 结果块。
 */
async function shotMode(scene: string): Promise<void> {
  document.body.style.margin = "0";
  document.body.style.background = "#1a1e24";
  __setValues([
    { group: "FinanceExchange", name: "onboardingCompleted", value: scene !== "guide" },
    { group: "FinanceExchange", name: "fundOnboardingCompleted", value: true },
  ]);

  const rootElement = document.createElement("div");
  rootElement.id = "root";
  document.body.appendChild(rootElement);
  createRoot(rootElement).render(React.createElement(ExchangePanelHost, null));

  await delay(150);
  await applySnapshot(makeFullSnapshot());
  exchangePanel.open();
  await delay(1200);
  await nextFrame();

  if (scene === "bank") {
    const mainPanel = panelElement();
    if (mainPanel) {
      clickButtonByText(mainPanel, "市银行");
    }
    await delay(1200);
    await nextFrame();
  }

  const result = q("#result");
  if (result) {
    result.textContent =
      "SHOT_READY " + scene + " " + window.innerWidth + "x" + window.innerHeight +
      " fx=" + (document.querySelector("[data-fx-size]") || { getAttribute: () => "-" }).getAttribute("data-fx-size");
  }
}

async function main(): Promise<void> {
  const shot = /[?&]shot=([a-z]+)/.exec(window.location.search || "");
  if (shot) {
    await shotMode(shot[1]);
    return;
  }

  document.body.style.margin = "0";
  document.body.style.background = "#1a1e24";

  const rootElement = document.createElement("div");
  rootElement.id = "root";
  document.body.appendChild(rootElement);

  const root = createRoot(rootElement);
  root.render(React.createElement(ExchangePanelHost, null));

  await delay(150);

  // ---------- 场景 A：真实满数据 + 八个页签 ----------
  await applySnapshot(makeFullSnapshot());
  exchangePanel.open();
  await delay(900);
  await nextFrame();

  const panel = panelElement();
  assert("主面板已渲染", !!panel, "panel=" + (panel ? "yes" : "no"));
  if (!panel) {
    throw new Error("主面板没有渲染：无法测量");
  }
  await runOnboardingChecks(panel);
  await runFundOnboardingChecks(panel);
  captureDiag("full", panel);
  await runPanelTabs("full", panel);

  // ---------- 场景 A10（A010）：存档暂停警告条出现 / 消失 ----------
  // 读档失败时持久层停写，此前玩家无感知；快照 ext.saveSuspended=1 必须给出可见警告，
  // 恢复 0 后警告必须消失（不能卡死在面板上）。同时量一次横幅出现时的几何不越界。
  {
    const suspendedSnapshot = makeFullSnapshot();
    suspendedSnapshot.ext = { ...(suspendedSnapshot.ext || {}), saveSuspended: 1 };
    await applySnapshot(suspendedSnapshot);
    await delay(400);
    await nextFrame();
    const bannerText = (panelElement() || document.body).textContent || "";
    assert(
      "full 存档暂停警告条出现",
      bannerText.indexOf("自动存档已暂停") >= 0 && bannerText.indexOf("不会被保存") >= 0,
      "ext.saveSuspended=1 时顶部没有出现「自动存档已暂停」警告横幅",
    );
    const suspendedPanel = panelElement();
    if (suspendedPanel) {
      runAudit("full-save-suspended", suspendedPanel);
    }

    const resumedSnapshot = makeFullSnapshot();
    resumedSnapshot.ext = { ...(resumedSnapshot.ext || {}), saveSuspended: 0 };
    await applySnapshot(resumedSnapshot);
    await delay(400);
    await nextFrame();
    const afterResume = (panelElement() || document.body).textContent || "";
    assert(
      "full 存档暂停警告条消失",
      afterResume.indexOf("自动存档已暂停") < 0,
      "ext.saveSuspended 回 0 后警告横幅没有消失",
    );
  }

  // ---------- 场景 B：稀疏数据（新开局 / 旧版快照 ⇒ 全部走空状态） ----------
  await applySnapshot(makeSparseSnapshot());
  await delay(500);
  await runPanelTabs("sparse", panelElement());

  // ---------- 场景 C：市银行独立窗口（满数据） ----------
  await applySnapshot(makeFullSnapshot());
  await delay(400);
  const mainPanel = panelElement();
  const openedBank = mainPanel ? clickButtonByText(mainPanel, "市银行") : false;
  await delay(900);
  await nextFrame();
  const bank = bankElement();
  assert(
    "市银行窗口已打开",
    openedBank && !!bank,
    "clicked=" + openedBank + " bank=" + (bank ? "yes" : "no"),
  );
  if (bank) {
    captureDiag("bank", bank);
    runAudit("bank/full", bank);
  }

  // ---------- 场景 D：市银行窗口 + 稀疏数据 ----------
  await applySnapshot(makeSparseSnapshot());
  await delay(600);
  const bankSparse = bankElement();
  if (bankSparse) {
    runAudit("bank/sparse", bankSparse);
  }

  // ---------- 场景 E：零点快照（assets 为空）——只看面板是否还在 ----------
  await applySnapshot(makeEmptySnapshot());
  await delay(700);
  assert(
    "零点快照（assets=[]）时面板仍渲染",
    !!panelElement(),
    "panel=" + (panelElement() ? "yes" : "no") + " errors=" + results.errors.slice(0, 2).join(" | "),
  );

  await runViewportStateChecks();
  await runErrorRecoveryChecks();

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
    diag: results.diag,
    errors: results.errors,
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
