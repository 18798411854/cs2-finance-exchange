/*
 * 「进阶」页签 —— 大资金与长期持有的三个工具（第二批玩法 B/C/D）。
 *
 * 为什么是这三件放在一起，而 A（董事席位）单独一页：
 *   · B 分批出货 / C 接大宗 / D 定投 是**同一类动作的三个方向** ——
 *     都是「报一次参数、之后引擎每天自动执行」，节奏完全一样，玩家的心智模型也一致；
 *   · A（董事席位）虽然也是"设一次"，但它是**权力**不是订单：占席 → 举旗 → 否决，
 *     每一步都有即时反馈与配额，操作流与这三张"配置卡"不同，所以它单独占「席位」页签；
 *   · 页签栏宽度是硬约束：三张卡合占一页，1280 档的页签栏仍不挤（实测 14 个页签 1235px 放得下）。
 *
 * 口径纪律（与前面几轮完全一致，这里再钉一遍）：
 *   · 折价率 / 成交价 / 预计清仓天数 / 否决配额 / 冷却日 / 定投均价**全部由 C# 算好下发**，
 *     界面一律不得自算 —— 前端按换手率推一遍折价、按成交量推一遍天数，规则一改就开始说谎；
 *   · 界面只做**纯算术**：剩余可接 = 可接 − 已接、持股占比 = 持仓 ÷ 总股本、还要等几天 = 恢复日 − 当前日；
 *   · `sellPlanEstimatedDays === -1` 是哨兵值（当日无成交量），**必须显示「暂时无法成交」**，
 *     显示 -1 天会让玩家以为数据坏了；
 *   · 缺数据（老存档 / writer 还没接）⇒ 走引导空态，**不显示 0 值的假卡**；
 *   · 样式走**内联**、纯 flex，不改 styles.css（cohtml 不支持伪类 / toLocaleString）。
 */
import * as React from "react";
import { BlockTradeRowView, DipRowView, SellPlanRowView } from "exchange/types";
import { formatInteger, formatMoneyCompact, formatPercentFixed, formatPrice, formatShares, safeNumber } from "shared/format";

const num = (value: number | undefined) => safeNumber(value);
const text = (value: string | undefined) => (typeof value === "string" ? value : "");

const COLORS = {
  border: "#2a2d2f",
  head: "#15181a",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  faint: "#a09b91",
  /** 项目配色约定：涨 = 红、跌 = 绿（中国市场习惯），见 styles.css 的 .up / .down。 */
  up: "#e5726f",
  down: "#3f9e6a",
  button: "#1a1d1f",
  warn: "#c9964e",
};

const cell: React.CSSProperties = {
  fontSize: 14,
  color: COLORS.text,
  overflow: "hidden",
  textOverflow: "ellipsis",
  whiteSpace: "nowrap",
  minWidth: 0,
};

const headCell: React.CSSProperties = {
  ...cell,
  fontSize: 12,
  color: COLORS.faint,
  fontWeight: 600,
};

const cardStyle: React.CSSProperties = {
  display: "flex",
  flexDirection: "column",
  flex: "0 0 auto",
  width: "100%",
  border: "1px solid " + COLORS.border,
  borderRadius: 4,
  overflow: "hidden",
  boxSizing: "border-box",
};

const headStyle: React.CSSProperties = {
  display: "flex",
  alignItems: "baseline",
  flexWrap: "wrap",
  gap: 8,
  padding: "5px 10px",
  background: COLORS.head,
  boxSizing: "border-box",
};

const rowStyle: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  gap: 8,
  padding: "4px 10px",
  borderTop: "1px solid #15181a",
  boxSizing: "border-box",
};

const emptyStyle: React.CSSProperties = {
  padding: "10px 10px",
  color: COLORS.faint,
  fontSize: 14,
  lineHeight: 1.5,
  boxSizing: "border-box",
};

const inputStyle: React.CSSProperties = {
  padding: "2px 6px",
  fontSize: 14,
  color: COLORS.text,
  background: "#0f1112",
  border: "1px solid " + COLORS.border,
  borderRadius: 3,
  boxSizing: "border-box",
  outline: "none",
};

const buttonStyle = (clickable: boolean): React.CSSProperties => ({
  padding: "1px 6px",
  fontSize: 12,
  fontWeight: 600,
  borderRadius: 3,
  border: "1px solid " + COLORS.border,
  background: clickable ? COLORS.button : "transparent",
  color: clickable ? COLORS.text : COLORS.faint,
  cursor: clickable ? "pointer" : "default",
});

/** 卡片外壳：标题 + 说明 + 内容。说明必须在，否则玩家不知道这卡是干什么的。 */
const Card = ({
  title,
  sub,
  children,
}: {
  title: string;
  sub: string;
  children: React.ReactNode;
}) => (
  <section style={cardStyle}>
    <div style={headStyle}>
      <span style={{ ...cell, fontSize: 14, fontWeight: 600, color: COLORS.title }}>{title}</span>
      <span style={{ ...cell, fontSize: 12, color: COLORS.faint, flex: "1 1 0" }} title={sub}>
        {sub}
      </span>
    </div>
    {children}
  </section>
);

/** 表头一行（列宽与数据行逐列对齐，写在一处便于核对总宽）。 */
const HeadRow = ({ cells }: { cells: { label: string; flex: string; title: string; align?: "left" | "right" }[] }) => (
  <div style={{ ...rowStyle, borderTop: "none", background: "#0f1112" }}>
    {cells.map((item) => (
      <span
        key={item.label}
        style={{ ...headCell, flex: item.flex, textAlign: item.align === "right" ? "right" : "left" }}
        title={item.title}
      >
        {item.label}
      </span>
    ))}
  </div>
);

/**
 * 股数 → 万股（只输出数字，单位写在列头）。
 *
 * 为什么不用 `formatShares`（它给「1.20 万股」）：这一列要塞「成交/目标」两个数，
 * 带单位后缀就会变成「1.20 万股/5.00 万股」，在 84px 里必然溢出（窄列教训）。
 */
const wan = (value: number) => {
  const n = num(value);
  if (n === 0) {
    return "0";
  }

  const abs = Math.abs(n);
  if (abs >= 1e4) {
    return (n / 1e4).toFixed(1);
  }

  return formatInteger(n);
};

/** 供外部（ExchangeApp / 审计）复用的空态判据：数组是不是真的没有内容。 */
const listOf = <T,>(rows?: T[]): T[] => (Array.isArray(rows) ? rows : []);

// ============================================================================
// B 分批出货
// ============================================================================

/**
 * **分批出货**（玩法 B）。
 *
 * 解决的问题很具体：一次性把几万股砸到卖一上，价格会被自己打穿，滑点全落在自己身上。
 * 分批按「当日成交量的 X%」逐日拆单，把冲击摊到多天 —— 代价是要等，而且**遇到无量日就停摆**。
 *
 * `estimatedDays = -1` 时显示「无成交」而不是 -1：那不是"还有 -1 天"，是"今天没人接，算不出"。
 * `lockedExcludedShares` 必须单列一列：被 5% 举牌锁住的那部分不计入可卖基数，
 * 所以"剩余 3.8 万股"有可能永远卖不完 —— 不显示这一列，玩家会以为订单卡住了。
 */
export const SellPlansPanel = ({
  plans,
  onSet,
  onCancel,
}: {
  plans?: SellPlanRowView[];
  onSet?: (assetId: string, targetShares: number, dayCapPercent: number) => void;
  onCancel?: (assetId: string) => void;
}) => {
  const list = listOf(plans);
  const [code, setCode] = React.useState("");
  const [target, setTarget] = React.useState("");
  const [cap, setCap] = React.useState("10");

  const targetValue = Math.round(num(Number(target)));
  const capValue = num(Number(cap));
  const codeOk = code.replace(/\s/g, "").length > 0;
  // 只做"填没填"的校验，范围夹取交给 C#（SellPlanRules.ClampDayCapPercent：5~25，0 走默认 10）。
  const canSubmit = codeOk && targetValue > 0;

  return (
    <Card
      title="分批出货"
      sub="按「当日成交量的 X%」逐日拆单，避免一次砸穿自己的价格 · 同一标的只留一张在途单"
    >
      {list.length === 0 ? (
        <div style={emptyStyle}>
          {"还没有在途分批单 · 仓位太大时可分批卖出，避免自己把价格打穿（一次性挂出去，成交价会越卖越低）。"}
          {"在下面填标的代码、目标股数与每日上限即可开始，之后每天自动按量卖出。"}
        </div>
      ) : (
        <>
          <HeadRow
            cells={[
              { label: "标的", flex: "1 1 0", title: "在途分批单的标的" },
              { label: "成交/目标", flex: "0 0 84px", title: "已成交 / 目标股数（单位：万股）", align: "right" },
              { label: "剩余", flex: "0 0 58px", title: "还没卖掉的股数（单位：万股，含被锁定部分）", align: "right" },
              { label: "每日", flex: "0 0 48px", title: "每日成交量占比上限（5%~25%）", align: "right" },
              { label: "预计", flex: "0 0 78px", title: "预计清仓天数；「无成交」= 当日成交量为 0，算不出天数", align: "right" },
              { label: "锁定", flex: "0 0 56px", title: "被 5% 举牌锁排除、不计入可卖基数的股数（万股）", align: "right" },
              { label: "操作", flex: "0 0 44px", title: "撤掉这张在途单（已成交的部分不会回滚）", align: "right" },
            ]}
          />
          {list.map((row, index) => {
            const days = Math.round(num(row.sellPlanEstimatedDays));
            const noVolume = days < 0;
            const locked = Math.round(num(row.sellPlanLockedExcludedShares));
            return (
              <div style={rowStyle} key={text(row.sellPlanAssetId) + "-" + index}>
                <span style={{ ...cell, flex: "1 1 0", fontWeight: 600 }}>{text(row.sellPlanSymbol) || "—"}</span>
                <span style={{ ...cell, flex: "0 0 84px", textAlign: "right" }}>
                  {wan(num(row.sellPlanFilledShares)) + "/" + wan(num(row.sellPlanTargetShares))}
                </span>
                <span style={{ ...cell, flex: "0 0 58px", textAlign: "right" }}>
                  {wan(num(row.sellPlanRemainingShares))}
                </span>
                <span style={{ ...cell, flex: "0 0 48px", textAlign: "right" }}>
                  {Math.round(num(row.sellPlanDayCapPercent)) + "%"}
                </span>
                <span
                  style={{ ...cell, flex: "0 0 78px", textAlign: "right", color: noVolume ? COLORS.up : COLORS.text }}
                  title={
                    noVolume
                      ? "当日成交量为 0，分批单今天不会成交（不是卡单，等有量就会继续）"
                      : "预计清仓天数"
                  }
                >
                  {noVolume ? "无成交" : days + " 天"}
                </span>
                <span
                  style={{ ...cell, flex: "0 0 56px", textAlign: "right", color: locked > 0 ? COLORS.warn : COLORS.faint }}
                  title={locked > 0 ? "这部分股数被 5% 举牌锁住，卖不掉也不算进可卖基数" : "没有被锁定的股数"}
                >
                  {locked > 0 ? wan(locked) : "—"}
                </span>
                <span style={{ ...cell, flex: "0 0 44px", textAlign: "right" }}>
                  <button
                    type="button"
                    onClick={() => {
                      if (onCancel) {
                        onCancel(text(row.sellPlanAssetId));
                      }
                    }}
                    title="撤掉这张在途单：已成交的股数不会回滚，剩余部分不再自动卖出"
                    style={buttonStyle(true)}
                  >
                    {"撤单"}
                  </button>
                </span>
              </div>
            );
          })}
        </>
      )}
      <div style={{ ...rowStyle, flexWrap: "wrap", gap: 8, background: "#0f1112" }}>
        <span style={{ ...cell, fontSize: 12, color: COLORS.faint }}>{"设单"}</span>
        <input
          type="text"
          value={code}
          placeholder="代码"
          onChange={(event: any) => setCode(event && event.target ? event.target.value : "")}
          style={{ ...inputStyle, width: 84 }}
          title="要分批卖出的标的代码（必须持有）"
        />
        <input
          type="text"
          value={target}
          placeholder="目标股数"
          onChange={(event: any) => setTarget(event && event.target ? event.target.value : "")}
          style={{ ...inputStyle, width: 96, border: "1px solid " + (target.length > 0 && targetValue <= 0 ? COLORS.up : COLORS.border) }}
          title="要卖出的总股数（整数，必须持有这么多）"
        />
        <input
          type="text"
          value={cap}
          placeholder="每日%"
          onChange={(event: any) => setCap(event && event.target ? event.target.value : "")}
          style={{ ...inputStyle, width: 62 }}
          title="每日成交量占比上限：5~25，留空或填 0 走默认 10"
        />
        <span style={{ ...cell, fontSize: 12, color: COLORS.faint }}>
          {"%（5~25，0 = 默认 10）"}
        </span>
        <span style={{ ...cell, flex: "1 1 0" }} />
        <button
          type="button"
          disabled={!canSubmit}
          onClick={() => {
            if (canSubmit && onSet) {
              onSet(code.replace(/\s/g, ""), targetValue, capValue);
            }
          }}
          title={
            canSubmit
              ? "按「每日成交量的 " + (capValue > 0 ? capValue : 10) + "%」逐日卖出 " + formatInteger(targetValue) + " 股"
              : "先填标的代码与目标股数（> 0）"
          }
          style={buttonStyle(canSubmit)}
        >
          {"设单"}
        </button>
      </div>
    </Card>
  );
};

// ============================================================================
// C 接大宗
// ============================================================================

/**
 * **接大宗折价单**（玩法 C）。
 *
 * 机构持仓超过集中度上限（8%）时必须减仓，公开市场吃不掉，于是按 8%~12% 折价放出大宗。
 * 玩家接单 = 用折价买筹码，代价是锁 5 个游戏日不能卖 —— 这是"时间换折价"，
 * 不是白捡的便宜：接完之后股价若跌过折价幅度，反而亏。
 *
 * 界面**不让玩家填股数**：接多少由引擎按「剩余可接量 ∩ 现金」自动定。
 * 让玩家填就会出现"我填了 5,000 股、只成交了 2,000 股"的错位，而错位会让人怀疑是不是 bug。
 */
export const BlockTradesPanel = ({
  rows,
  onAccept,
}: {
  rows?: BlockTradeRowView[];
  onAccept?: (assetId: string) => void;
}) => {
  const list = listOf(rows);

  return (
    <Card
      title="接大宗"
      sub="机构超配（>8% 集中度）时会按 8%~12% 折价放出大额卖单 · 接单后锁 5 个游戏日不能卖 · 接多少由引擎按可接量与现金自动定"
    >
      {list.length === 0 ? (
        <div style={emptyStyle}>
          {"暂无可接的大宗 · 机构持仓超过集中度上限时会放出大额折价单，暂无时可以等下一轮。"}
          {"折价 8%~12% 是补偿你「接了之后 5 天内不能卖」的流动性风险，不是无风险套利。"}
        </div>
      ) : (
        <>
          <HeadRow
            cells={[
              { label: "标的 / 对手方", flex: "1 1 0", title: "标的代码，副行是减持的机构" },
              { label: "可接", flex: "0 0 62px", title: "还能接的股数 = 可接总量 − 已被接走（单位：万股）", align: "right" },
              { label: "已接", flex: "0 0 54px", title: "已经被接走的股数（万股）", align: "right" },
              { label: "折价", flex: "0 0 52px", title: "相对现价的折价率（8%~12%，由引擎按换手率算）", align: "right" },
              { label: "成交价", flex: "0 0 66px", title: "已含折价的成交价（元/股）", align: "right" },
              { label: "锁定至", flex: "0 0 78px", title: "接单后锁到这一游戏日，之前不能卖", align: "right" },
              { label: "操作", flex: "0 0 44px", title: "接单（股数由引擎决定）", align: "right" },
            ]}
          />
          {list.map((row, index) => {
            const remain = Math.max(0, num(row.blockTradeOfferedShares) - num(row.blockTradeFilledShares));
            const canAccept = remain > 0;
            const lockDay = Math.round(num(row.blockTradeLockedUntilDay));
            return (
              <div style={rowStyle} key={text(row.blockTradeAssetId) + "-" + index}>
                <div style={{ display: "flex", flexDirection: "column", flex: "1 1 0", minWidth: 84, gap: 1 }}>
                  <span style={{ ...cell, fontWeight: 600 }}>{text(row.blockTradeSymbol) || "—"}</span>
                  <span style={{ ...cell, fontSize: 12, color: COLORS.faint }} title="减持的机构">
                    {text(row.blockTradeCounterparty) || "—"}
                  </span>
                </div>
                <span style={{ ...cell, flex: "0 0 62px", textAlign: "right", color: canAccept ? COLORS.text : COLORS.faint }}>
                  {wan(remain)}
                </span>
                <span style={{ ...cell, flex: "0 0 54px", textAlign: "right", color: COLORS.faint }}>
                  {wan(num(row.blockTradeFilledShares))}
                </span>
                <span style={{ ...cell, flex: "0 0 52px", textAlign: "right", color: COLORS.down }}>
                  {formatPercentFixed(num(row.blockTradeDiscountPercent))}
                </span>
                <span style={{ ...cell, flex: "0 0 66px", textAlign: "right" }}>
                  {num(row.blockTradeDealPrice) > 0 ? formatPrice(num(row.blockTradeDealPrice)) : "—"}
                </span>
                <span style={{ ...cell, flex: "0 0 78px", textAlign: "right", color: COLORS.dim }}>
                  {lockDay > 0 ? "D" + formatInteger(lockDay) : "—"}
                </span>
                <span style={{ ...cell, flex: "0 0 44px", textAlign: "right" }}>
                  <button
                    type="button"
                    disabled={!canAccept}
                    onClick={() => {
                      if (canAccept && onAccept) {
                        onAccept(text(row.blockTradeAssetId));
                      }
                    }}
                    title={canAccept ? "接单：按剩余可接量与你的现金自动定量，成交后锁定 5 个游戏日" : "这笔已经被接完了"}
                    style={buttonStyle(canAccept)}
                  >
                    {"接"}
                  </button>
                </span>
              </div>
            );
          })}
        </>
      )}
    </Card>
  );
};

// ============================================================================
// D 定投
// ============================================================================

/**
 * **指数定投**（玩法 D）。
 *
 * 定投的全部价值在「不用盯盘」，所以这张卡的第一职责不是展示收益，而是**让玩家确认它真的在跑**：
 * 上次买入是哪天、跳过几次、为什么跳过。`lastSkipReason` 不显示，
 * 玩家看到"我开了它，份额一直没变"只会认为功能坏了 —— 而实际原因可能只是当天现金不够。
 *
 * 摊薄均价直接读 `dipPlanAvgCost`（C# 用 TotalCost ÷ Shares 算的），前端不重复累加：
 * 两份累加必然在"除权 / 换标的清零"这类边界上分叉。
 */
type DipMode = "single" | "market";

export const DipPlanPanel = ({
  dip,
  onSet,
}: {
  dip?: DipRowView;
  onSet?: (assetId: string, amountPerCycle: number, mode: DipMode) => void;
}) => {
  const enabled = dip != null && dip.dipPlanEnabled === true;
  const cycleDays = Math.max(1, Math.round(num(dip?.dipPlanCycleDays) || 5));
  const lastBuyDay = Math.round(num(dip?.dipPlanLastBuyDay));
  const skipped = Math.max(0, Math.round(num(dip?.dipPlanSkippedCount)));
  const skipReason = text(dip?.dipPlanLastSkipReason);
  const activeMode: DipMode = text(dip?.dipPlanMode) === "market" ? "market" : "single";
  const constituentCount = Math.max(0, Math.round(num(dip?.dipPlanConstituentCount)));
  const lastBoughtCount = Math.max(0, Math.round(num(dip?.dipPlanLastBoughtCount)));
  const lastSpent = Math.max(0, num(dip?.dipPlanLastSpent));
  const [code, setCode] = React.useState("");
  const [amount, setAmount] = React.useState("");
  const [mode, setMode] = React.useState<DipMode>("single");

  React.useEffect(() => {
    // 已开启时把当前模式 / 标的与金额填进输入框（改额度不必重新输代码）；只在切到本页/快照变化时同步。
    if (enabled) {
      setMode(activeMode);
      setCode(activeMode === "market" ? "" : text(dip?.dipPlanSymbol));
      const current = Math.round(num(dip?.dipPlanAmountPerCycle));
      setAmount(current > 0 ? String(current) : "");
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled, activeMode, dip?.dipPlanSymbol, dip?.dipPlanAmountPerCycle]);

  const amountValue = num(Number(amount));
  const codeOk = mode === "market" || code.replace(/\s/g, "").length > 0;
  const canSubmit = codeOk && amountValue > 0;
  const marketRunning = enabled && activeMode === "market";
  const modeButtonStyle = (selected: boolean): React.CSSProperties => ({
    ...buttonStyle(true),
    color: selected ? COLORS.title : COLORS.dim,
    borderColor: selected ? COLORS.title : COLORS.border,
  });

  return (
    <Card
      title="指数定投"
      sub={`每 ${cycleDays} 个游戏日自动买入一笔（现金不足当日跳过，不透支）· 金额区间 1 万 ~ 5,000 万（由引擎夹取）`}
    >
      {!enabled ? (
        <div style={emptyStyle}>
          {"定投未开启 · 每 " + cycleDays + " 个游戏日自动买入一笔，设好就不用盯盘。"}
          {"「单只」摊薄一只票的成本；「全市场」按指数权重买入全部成分股，适合托底指数。在下面选模式并填每期金额。"}
        </div>
      ) : (
        <>
          <div style={{ ...rowStyle, flexWrap: "wrap", gap: 12 }}>
            <span style={{ ...cell, fontWeight: 600, color: COLORS.title }}>
              {"● 运行中 " + (text(dip?.dipPlanSymbol) || "")}
            </span>
            <span style={{ ...cell, color: COLORS.dim }} title="每期投入金额">
              {"每期 " + formatMoneyCompact(num(dip?.dipPlanAmountPerCycle))}
            </span>
            {marketRunning ? (
              <span
                style={{ ...cell, color: COLORS.dim }}
                title="上期实际买入的标的数 / 当前可买成分股数（按指数权重分配，不足一手当期跳过）"
              >
                {"上期 " + formatInteger(lastBoughtCount) + " 只 / 可买 " + formatInteger(constituentCount) + " 只"}
              </span>
            ) : null}
            {marketRunning ? (
              <span style={{ ...cell, color: COLORS.dim }} title="上期实际投入金额（整手取整后，可能小于每期金额）">
                {"上期投入 " + formatMoneyCompact(lastSpent)}
              </span>
            ) : null}
            <span style={{ ...cell, color: COLORS.dim }} title="累计买入份额（股）">
              {"累计 " + formatShares(num(dip?.dipPlanShares))}
            </span>
            <span style={{ ...cell, color: COLORS.dim }} title="摊薄均价 = 累计成本 ÷ 累计份额（引擎算）">
              {"均价 " + (num(dip?.dipPlanAvgCost) > 0 ? formatPrice(num(dip?.dipPlanAvgCost)) : "—")}
            </span>
            <span style={{ ...cell, color: COLORS.dim }} title="累计投入成本">
              {"成本 " + formatMoneyCompact(num(dip?.dipPlanTotalCost))}
            </span>
          </div>
          <div style={{ ...rowStyle, flexWrap: "wrap", gap: 12 }}>
            <span style={{ ...cell, fontSize: 12, color: COLORS.faint }} title="上次成功买入的游戏日">
              {lastBuyDay > 0 ? "上次买入 D" + formatInteger(lastBuyDay) : "还没买入过"}
            </span>
            <span style={{ ...cell, fontSize: 12, color: COLORS.faint }} title="每 5 个游戏日一个周期">
              {"下次约 D" + formatInteger(lastBuyDay > 0 ? lastBuyDay + cycleDays : 0)}
            </span>
            <span
              style={{ ...cell, fontSize: 12, color: skipped > 0 ? COLORS.warn : COLORS.faint }}
              title="现金不足 / 买不到 1 手都会跳过并记原因"
            >
              {skipped > 0 ? "跳过 " + skipped + " 次" : "从未跳过"}
            </span>
            {skipped > 0 || skipReason.length > 0 ? (
              <span
                style={{ ...cell, fontSize: 12, color: COLORS.up }}
                title={marketRunning ? "上期覆盖情况（引擎原文）" : "上次跳过的原因（引擎原文）"}
              >
                {"· " + (marketRunning ? "" : "上次：") + (skipReason.length > 0 ? skipReason : "未记录原因")}
              </span>
            ) : null}
          </div>
        </>
      )}
      <div style={{ ...rowStyle, flexWrap: "wrap", gap: 8, background: "#0f1112" }}>
        <span style={{ ...cell, fontSize: 12, color: COLORS.faint }}>{enabled ? "修改" : "开启"}</span>
        <button
          type="button"
          onClick={() => setMode("single")}
          title="单只标的：摊薄一只票的持仓成本"
          style={modeButtonStyle(mode === "single")}
        >
          {"单只"}
        </button>
        <button
          type="button"
          onClick={() => setMode("market")}
          title="全市场：按指数权重买入全部可买成分股，用于托底指数"
          style={modeButtonStyle(mode === "market")}
        >
          {"全市场"}
        </button>
        {mode === "single" ? (
          <input
            type="text"
            value={code}
            placeholder="代码"
            onChange={(event: any) => setCode(event && event.target ? event.target.value : "")}
            style={{ ...inputStyle, width: 84 }}
            title="定投标的代码（换标的会把累计份额清零，避免成本线串到另一只票上）"
          />
        ) : (
          <span
            style={{ ...cell, fontSize: 12, color: COLORS.dim }}
            title="按大盘指数的自由流通市值权重分配，每只预算整手向下取整，不足一手当期跳过"
          >
            {"按指数权重买入 " + formatInteger(constituentCount) + " 只成分股（不足一手自动跳过）"}
          </span>
        )}
        <input
          type="text"
          value={amount}
          placeholder="每期金额"
          onChange={(event: any) => setAmount(event && event.target ? event.target.value : "")}
          style={{ ...inputStyle, width: 110, border: "1px solid " + (amount.length > 0 && amountValue <= 0 ? COLORS.up : COLORS.border) }}
          title="每期投入金额（元）；1 万 ~ 5,000 万，超范围由引擎夹取"
        />
        <span style={{ ...cell, flex: "1 1 0" }} />
        <button
          type="button"
          disabled={!canSubmit}
          onClick={() => {
            if (canSubmit && onSet) {
              onSet(mode === "market" ? "" : code.replace(/\s/g, ""), amountValue, mode);
            }
          }}
          title={canSubmit ? "开启 / 修改定投" : "先选择模式并填每期金额（> 0；单只模式还需填代码）"}
          style={buttonStyle(canSubmit)}
        >
          {enabled ? "修改" : "开启"}
        </button>
        <button
          type="button"
          disabled={!enabled}
          onClick={() => {
            if (enabled && onSet) {
              // 金额传 0 = 关闭（契约：`setDipPlan` 的 amountPerCycle <= 0 即关闭）。
              onSet("", 0, activeMode);
            }
          }}
          title={enabled ? "关闭定投：已买入的份额保留，只是不再自动买" : "当前未开启"}
          style={buttonStyle(enabled)}
        >
          {"关闭"}
        </button>
      </div>
    </Card>
  );
};
