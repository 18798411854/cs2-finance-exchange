/*
 * 「新股」页签 —— 打新（一级市场申购）。
 *
 * 为什么需要它：这个模组的所有买卖都发生在**二级市场**（别人挂的价、别人接的盘），
 * 玩家从来没有机会"用发行价买到还没上市的东西"。而 A 股玩家最熟悉的一课恰恰是打新：
 * 申购 → 中签 → 上市首日抛，赚的是**一二级市场的价差**，不是看盘技术。
 * 这条玩法把「公司上市」从一条监管新闻（审批通过就自动挂牌）变成玩家能参与的事件。
 *
 * 口径纪律（与 C# `IpoRules.cs` 的分工）：
 *   · 超购倍数 / 中签率 / 热度 / 破发风险 / 预计首日涨幅 / 状态**全部由 C# 算好下发**，
 *     界面一律不得自算 —— 前端按 12%×ln(超购)−2% 推一遍，规则一改（比如调成 9%）界面就开始说谎；
 *   · 申购只回传「新股 id + 股数」，价格与拒绝理由都由 C# 决定，界面显示 statusMessage 原文；
 *   · 界面自己只做三件纯算术：剩余天数（截止日 − 当前日）、合计（Σ）、盈亏（现价 − 发行价）× 中签股数；
 *   · 缺数据（老存档 / 快照还没接打新）⇒ 走空态文案，**不显示 0 值的假发行价**；
 *   · 样式走**内联**、纯 flex，不改 styles.css（cohtml 不支持伪类 / toLocaleString）。
 */
import * as React from "react";
import { IpoRowView } from "exchange/types";

const num = (value: number | undefined) =>
  typeof value === "number" && isFinite(value) ? value : 0;

const text = (value: string | undefined) => (typeof value === "string" ? value : "");

/** 千分位（cohtml 禁用 toLocaleString，手写）。 */
const group = (value: string) => value.replace(/\B(?=(\d{3})+(?!\d))/g, ",");

/** 价格：两位小数。0 一律显示「—」（一级市场没有 0 元的发行价）。 */
const price = (value: number) => {
  const n = num(value);
  return n > 0 ? group(n.toFixed(2)) : "—";
};

/**
 * 金额自适应单位（万 / 亿），只输出数字 + 单位，不带符号。
 *
 * 为什么要自适应：现金可能上亿、单笔冻结通常几万，一个固定单位必然在某一端撑爆窄列
 * （「冻结 123,456.7 万」）或读不出量级（「冻结 0.0 万」）。万/亿两级就够覆盖全部场景。
 */
const money = (value: number) => {
  const n = num(value);
  const abs = Math.abs(n);
  if (abs >= 1e8) {
    return group((n / 1e8).toFixed(1)) + "亿";
  }

  if (abs >= 1e4) {
    return group((n / 1e4).toFixed(1)) + "万";
  }

  if (abs === 0) {
    return "—";
  }

  return group(n.toFixed(0)) + "元";
};

/** 股数：千分位整数。 */
const shares = (value: number) => group(String(Math.max(0, Math.round(num(value)))));

/** 带符号百分比（C# 下发小数 0.256 = 25.6%）。 */
const percent = (value: number) => {
  const n = num(value) * 100;
  return (n > 0 ? "+" : "") + n.toFixed(1) + "%";
};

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

const rowStyle: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  gap: 8,
  padding: "5px 10px",
  borderTop: "1px solid #15181a",
  boxSizing: "border-box",
};

const emptyStyle: React.CSSProperties = {
  padding: "14px 12px",
  border: "1px dashed " + COLORS.border,
  borderRadius: 4,
  color: COLORS.faint,
  fontSize: 14,
  lineHeight: 1.5,
  boxSizing: "border-box",
};

/**
 * 超购倍数的着色：≥ 8 倍当热门（红，中签率低但首日强）、< 1 倍当冷门（绿，可能破发）。
 * 这是**纯展示**偏好，不参与任何业务判定。
 */
const oversubColor = (x: number) => {
  const n = num(x);
  if (n >= 8) {
    return COLORS.up;
  }

  if (n > 0 && n < 1) {
    return COLORS.down;
  }

  return COLORS.text;
};

/** 一行是否是"招股中 / 已截止待交割"。 */
const isOffering = (row: IpoRowView) =>
  row.ipoStatus === "open" || row.ipoStatus === "closed";

/** 一行是否是"我的申购"。判据只有 ipoSigns（= C# 的 PlayerSigns）。 */
const isMine = (row: IpoRowView) => Math.round(num(row.ipoSigns)) > 0;

/** 申购结算状态文案：冻结中 / 已中签 / 未中签（三态，全部由 ipoSettled + 中签股数决定）。 */
const subscriptionStatus = (row: IpoRowView) => {
  if (row.ipoSettled !== true) {
    return "冻结中";
  }

  return Math.round(num(row.ipoAllottedShares)) > 0 ? "已中签" : "未中签";
};

/** 标的列：上排「代码 名称」，下排一小行定性信息。 */
const TargetCell = ({
  symbol,
  name,
  sub,
  subColor,
}: {
  symbol: string;
  name: string;
  sub: string;
  subColor: string;
}) => (
  <div style={{ display: "flex", flexDirection: "column", flex: "1 1 0", minWidth: 126, gap: 1 }}>
    <span style={{ ...cell, fontWeight: 600 }}>
      {(symbol || "—") + (name.length > 0 ? " " + name : "")}
    </span>
    <span style={{ ...cell, fontSize: 12, color: subColor }} title={sub}>
      {sub}
    </span>
  </div>
);

/** 招股表：**截止近的排前面**（玩家最怕错过今天截止的那只）。 */
const OfferTable = ({
  rows,
  lots,
  cash,
  onSubscribe,
}: {
  rows: IpoRowView[];
  lots: number;
  cash: number;
  onSubscribe?: (assetId: string, shareCount: number) => void;
}) => (
  <div style={cardStyle}>
    <div style={{ ...rowStyle, borderTop: 0, background: COLORS.head }}>
      <span style={{ ...headCell, flex: "1 1 0", minWidth: 126 }}>{"标的"}</span>
      <span style={{ ...headCell, flex: "0 0 64px", textAlign: "right" }}>{"发行价"}</span>
      <span style={{ ...headCell, flex: "0 0 70px", textAlign: "right" }} title="网上发行股数（单位：万股）">
        {"发行量"}
      </span>
      <span style={{ ...headCell, flex: "0 0 56px", textAlign: "right" }}>{"超购"}</span>
      <span style={{ ...headCell, flex: "0 0 62px", textAlign: "right" }}>{"中签率"}</span>
      <span style={{ ...headCell, flex: "0 0 62px", textAlign: "right" }}>{"截止"}</span>
      <span style={{ ...headCell, flex: "0 0 46px", textAlign: "right" }}>{"申购"}</span>
    </div>
    {rows.map((row, index) => {
      const id = text(row.ipoAssetId);
      const open = row.ipoStatus === "open";
      const need = num(row.ipoIssuePrice) * lots;
      const affordable = need <= 0 || cash >= need;
      const clickable = !!onSubscribe && open && lots > 0 && affordable && id.length > 0;
      // 剩余天数直读 C#（ipoDaysLeft）：截止日与上市日之间还有交割延迟，
      // 前端拿 ipoDaysToListing 减常数去凑，规则一改就会差一天。
      const endDay = num(row.ipoSubscribeEndDay);
      const daysLeft =
        typeof row.ipoDaysLeft === "number" ? Math.max(0, Math.round(row.ipoDaysLeft)) : -1;
      const sub =
        (text(row.ipoSector) || "—") +
        " · " +
        (text(row.ipoHotLabel) || "—") +
        " · 破发" +
        (text(row.ipoBreakRiskLabel) || "—") +
        (open ? " · 预计首日 " + percent(num(row.ipoExpectedOpenPremium)) : "");
      const leftLabel = !open
        ? "已截止"
        : daysLeft === 0
          ? "今日截止"
          : daysLeft > 0
            ? daysLeft + " 天"
            : "D" + Math.round(endDay);
      return (
        <div key={(id || "ipo") + "-" + index} style={index === 0 ? { ...rowStyle, borderTop: 0 } : rowStyle}>
          <TargetCell
            symbol={text(row.ipoSymbol)}
            name={text(row.ipoName)}
            sub={sub}
            subColor={text(row.ipoBreakRiskLabel) === "高" ? COLORS.up : COLORS.faint}
          />
          <span style={{ ...cell, flex: "0 0 64px", textAlign: "right", fontWeight: 600 }}>
            {price(row.ipoIssuePrice)}
          </span>
          <span style={{ ...cell, flex: "0 0 70px", textAlign: "right", color: COLORS.dim }}>
            {num(row.ipoIssueShares) > 0 ? group((num(row.ipoIssueShares) / 10000).toFixed(0)) : "—"}
          </span>
          <span
            style={{
              ...cell,
              flex: "0 0 56px",
              textAlign: "right",
              color: oversubColor(num(row.ipoOversubscribeX)),
              fontWeight: 600,
            }}
            title="超购倍数 = 总申购量 ÷ 网上发行量；本模组的首日预期就是由它推出来的"
          >
            {num(row.ipoOversubscribeX) > 0 ? num(row.ipoOversubscribeX).toFixed(1) + "x" : "—"}
          </span>
          <span style={{ ...cell, flex: "0 0 62px", textAlign: "right", color: COLORS.dim }}>
            {num(row.ipoWinRatePercent) > 0 ? num(row.ipoWinRatePercent).toFixed(2) + "%" : "—"}
          </span>
          <span
            style={{
              ...cell,
              flex: "0 0 62px",
              textAlign: "right",
              color: open ? (daysLeft === 0 ? COLORS.title : COLORS.dim) : COLORS.faint,
              fontWeight: open && daysLeft === 0 ? 800 : 400,
            }}
            title={
              "申购截止：第 " +
              Math.round(endDay) +
              " 天 · 中签交割：第 " +
              Math.round(num(row.ipoListingDay)) +
              " 天"
            }
          >
            {leftLabel}
          </span>
          <span style={{ ...cell, flex: "0 0 46px", textAlign: "right" }}>
            <button
              type="button"
              disabled={!clickable}
              onClick={() => {
                if (clickable && onSubscribe) {
                  onSubscribe(id, lots);
                }
              }}
              title={
                clickable
                  ? "按上方股数申购这只新股：冻结 " + money(need) + "，交割日结算中签与退款"
                  : !open
                    ? "已过申购截止日"
                    : !(lots > 0)
                      ? "先在上方填写申购股数"
                      : "可用现金不足（需冻结 " + money(need) + "）"
              }
              style={{
                padding: "1px 6px",
                fontSize: 14,
                fontWeight: 600,
                borderRadius: 3,
                border: "1px solid " + COLORS.border,
                background: clickable ? COLORS.button : "transparent",
                color: clickable ? COLORS.text : COLORS.faint,
                cursor: clickable ? "pointer" : "default",
              }}
            >
              {"申"}
            </button>
          </span>
        </div>
      );
    })}
  </div>
);

/** 我的申购：申了几签、冻了多少、中了几股、退回来多少、上市后赚没赚。 */
const MySubscriptionsTable = ({
  rows,
  priceOf,
}: {
  rows: IpoRowView[];
  priceOf?: (assetId: string) => number;
}) => (
  <div style={cardStyle}>
    <div style={{ ...rowStyle, borderTop: 0, background: COLORS.head }}>
      <span style={{ ...headCell, flex: "1 1 0", minWidth: 112 }}>{"标的"}</span>
      <span style={{ ...headCell, flex: "0 0 54px", textAlign: "right" }} title="申购签数（1 签 = 一手中签单位）">
        {"签"}
      </span>
      <span
        style={{ ...headCell, flex: "0 0 76px", textAlign: "right" }}
        title="申购当日冻结的资金（未中签部分交割日全额退回）"
      >
        {"冻结"}
      </span>
      <span style={{ ...headCell, flex: "0 0 60px", textAlign: "right" }} title="中签股数（0 = 没中）">
        {"中签"}
      </span>
      <span style={{ ...headCell, flex: "0 0 68px", textAlign: "right" }} title="交割日退回的未中签资金">
        {"退款"}
      </span>
      <span style={{ ...headCell, flex: "0 0 58px", textAlign: "right" }}>{"状态"}</span>
      <span
        style={{ ...headCell, flex: "1 1 0", minWidth: 68, textAlign: "right" }}
        title="已交割：中签股数 ×（现价 − 发行价）"
      >
        {"盈亏"}
      </span>
    </div>
    {rows.map((row, index) => {
      const allotted = Math.max(0, Math.round(num(row.ipoAllottedShares)));
      const settled = row.ipoSettled === true;
      // 盈亏是**纯算术**（现价 − 发行价）× 中签股数：现价来自 assets 快照，不做任何推导。
      // 查不到价（标的已退市 / assets 里没有）⇒ 不显示盈亏，绝不拿发行价冒充现价（那会显示成 0 盈亏）。
      const current = priceOf ? num(priceOf(text(row.ipoAssetId))) : 0;
      const hasPrice = current > 0;
      const pnl = hasPrice && allotted > 0 ? allotted * (current - num(row.ipoIssuePrice)) : 0;
      const tone = pnl > 0 ? COLORS.up : pnl < 0 ? COLORS.down : COLORS.text;
      return (
        <div
          key={(text(row.ipoAssetId) || "ipo") + "-" + index}
          style={index === 0 ? { ...rowStyle, borderTop: 0 } : rowStyle}
        >
          <div style={{ display: "flex", flexDirection: "column", flex: "1 1 0", minWidth: 112, gap: 1 }}>
            <span style={{ ...cell, fontWeight: 600 }}>
              {(text(row.ipoSymbol) || "—") + (text(row.ipoName).length > 0 ? " " + text(row.ipoName) : "")}
            </span>
            <span style={{ ...cell, fontSize: 12, color: COLORS.faint }}>
              {"发行价 " +
                price(row.ipoIssuePrice) +
                (num(row.ipoAllotmentRate) > 0
                  ? " · 中签率 " + num(row.ipoAllotmentRate).toFixed(2) + "%"
                  : "")}
            </span>
          </div>
          <span style={{ ...cell, flex: "0 0 54px", textAlign: "right", color: COLORS.dim }}>
            {shares(row.ipoSigns)}
          </span>
          <span style={{ ...cell, flex: "0 0 76px", textAlign: "right", color: COLORS.dim }}>
            {money(row.ipoFrozenCash)}
          </span>
          <span
            style={{
              ...cell,
              flex: "0 0 60px",
              textAlign: "right",
              color: allotted > 0 ? COLORS.text : COLORS.faint,
              fontWeight: allotted > 0 ? 700 : 400,
            }}
          >
            {allotted > 0 ? shares(allotted) : settled ? "未中" : "—"}
          </span>
          <span style={{ ...cell, flex: "0 0 68px", textAlign: "right", color: COLORS.faint }}>
            {money(row.ipoRefunded)}
          </span>
          <span
            style={{ ...cell, flex: "0 0 58px", textAlign: "right", color: COLORS.dim }}
            title={"中签交割：第 " + Math.round(num(row.ipoListingDay)) + " 天"}
          >
            {subscriptionStatus(row)}
          </span>
          <span
            style={{ ...cell, flex: "1 1 0", minWidth: 68, textAlign: "right", color: tone, fontWeight: 600 }}
            title={allotted > 0 ? "中签股数 ×（现价 − 发行价）" : "未中签的申购不影响盈亏"}
          >
            {hasPrice && allotted > 0
              ? (pnl > 0 ? "+" : pnl < 0 ? "−" : "") + money(Math.abs(pnl))
              : "—"}
          </span>
        </div>
      );
    })}
  </div>
);

export interface IpoPanelProps {
  /** 全部新股（`ext.ipo`）：`ipoSigns === 0` 是招股，`> 0` 是我的申购。 */
  rows?: IpoRowView[];
  /** 当前可用现金（只用于校验与文案，真正的冻结由 C# 执行）。 */
  availableCash?: number;
  /** 查现价（已上市申购的盈亏用）。不传则盈亏列显示「—」。 */
  priceOf?: (assetId: string) => number;
  /** 申购（新股 id / 股数）。不传则「申」按钮一律不可点。 */
  onSubscribe?: (assetId: string, shareCount: number) => void;
}

/**
 * 「新股」页签：先填要申多少股，再在招股表里点「申」。
 *
 * 为什么股数是一个**共享输入**而不是每行一个输入框：一行只有一个 46px 的按钮位，
 * 塞输入框必然溢出（窄列加字段的教训），而玩家申购时通常想"这只申多少"逐个决定，
 * 共享输入 + 逐行按钮既省宽度，也避免 20 个输入框带来的受控刷新开销。
 */
const IpoPanelImpl = ({
  rows,
  availableCash,
  priceOf,
  onSubscribe,
}: IpoPanelProps) => {
  const list = React.useMemo(() => (Array.isArray(rows) ? rows : []), [rows]);
  const cash = num(availableCash);

  const offers = React.useMemo(() => {
    const picked = list.filter(isOffering);
    // 申购中的排前面；同组按剩余天数升序（没有截止日的排最后）。
    const rank = (row: IpoRowView) => (row.ipoStatus === "open" ? 0 : 1);
    const left = (row: IpoRowView) =>
      typeof row.ipoDaysLeft === "number" ? Math.max(0, Math.round(row.ipoDaysLeft)) : 9999;
    return picked.slice().sort((a, b) => rank(a) - rank(b) || left(a) - left(b));
  }, [list]);

  const mine = React.useMemo(() => {
    const picked = list.filter(isMine);
    // 未结算的排前面（那是玩家正在等的钱），同组按上市日降序（刚上市的在上）。
    const rank = (row: IpoRowView) => (row.ipoSettled === true ? 1 : 0);
    return picked.slice().sort((a, b) => rank(a) - rank(b) || num(b.ipoListingDay) - num(a.ipoListingDay));
  }, [list]);

  // 合计：纯求和（不是规则推导），所以不必占快照键。
  const frozenTotal = mine.reduce(
    (sum, row) => sum + (row.ipoSettled === true ? 0 : num(row.ipoFrozenCash)),
    0,
  );
  const allottedTotal = mine.reduce(
    (sum, row) => sum + Math.max(0, Math.round(num(row.ipoAllottedShares))) * num(row.ipoIssuePrice),
    0,
  );
  const pendingCount = mine.filter((row) => row.ipoSettled !== true).length;

  // 一签多少股由引擎下发（`ipoMinLot`，沪市口径 1000）。界面**不得硬编码**：
  // 规则层从 500 改到 1000 时，写死的默认值会让玩家一开局就填错数量、按钮却显示可用。
  // 缺席时用 100 兜底（老快照 / 未接线），仅影响输入框初值，校验仍按引擎值走。
  const minLot = React.useMemo(() => {
    const lots = offers.map((row) => Math.max(0, Math.round(num(row.ipoMinLot)))).filter((n) => n > 0);
    return lots.length > 0 ? lots[0] : 1000;
  }, [offers]);

  // 申购股数：默认 1 签。输入非法（不是签的整数倍）⇒ 只给红字提示、按钮禁用，**不拦输入**
  // （拦住会导致输入框跳字，cohtml 下体验更差）。
  // 初值等引擎的 ipoMinLot 到了再填；玩家一旦改过就不再覆盖他的输入。
  const [draft, setDraft] = React.useState("");
  const draftTouched = React.useRef(false);
  React.useEffect(() => {
    if (!draftTouched.current) {
      setDraft(String(minLot));
    }
  }, [minLot]);
  const parsed = React.useMemo(() => {
    const value = Number((draft || "").replace(/[,\s]/g, ""));
    return isFinite(value) && value > 0 ? Math.floor(value) : 0;
  }, [draft]);

  const lotError =
    parsed <= 0
      ? "请填写申购股数"
      : parsed < minLot
        ? "最少申购 " + shares(minLot) + " 股"
        : parsed % minLot !== 0
          ? "申购股数必须是 " + shares(minLot) + " 股的整数倍"
          : "";

  return (
    <section
      style={{
        display: "flex",
        flexDirection: "column",
        flex: "0 0 auto",
        gap: 10,
        width: "100%",
        padding: 12,
        boxSizing: "border-box",
      }}
    >
      <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
        <span style={{ color: COLORS.title, fontSize: 18, fontWeight: 600 }}>{"打新"}</span>
        <span style={{ color: COLORS.dim, fontSize: 16 }}>
          {offers.length > 0 ? "在招 " + offers.length + " 只" : ""}
        </span>
        {mine.length > 0 ? (
          <span style={{ color: COLORS.dim, fontSize: 16 }}>{"我的申购 " + mine.length + " 笔"}</span>
        ) : null}
        {frozenTotal > 0 ? (
          <span style={{ color: COLORS.title, fontSize: 14 }} title="申购冻结中、交割日结算时自动退回未中签部分">
            {"冻结 " + money(frozenTotal)}
          </span>
        ) : null}
        {allottedTotal > 0 ? (
          <span style={{ color: COLORS.dim, fontSize: 14 }} title="已中签股份的市值（按发行价计）">
            {"待交割 " + money(allottedTotal)}
          </span>
        ) : null}
        {pendingCount > 0 ? (
          <span style={{ color: COLORS.faint, fontSize: 14 }}>{pendingCount + " 笔未结算"}</span>
        ) : null}
      </div>

      {/* 口径说明：一屏说清"一级市场和二级市场的区别"，避免玩家以为这是又一个买卖盘。 */}
      <div style={{ color: COLORS.faint, fontSize: 14, lineHeight: 1.5 }}>
        {"打新赚的是折价：标的在注册当天就已挂牌交易，而中签拿到的是按参考价折价 10%~20% 的股份。"}
        {"判断依据是「超购倍数」—— 全城申购资金除以发行量，倍数越高越难中签、但也说明越多人看好；"}
        {"越接近 1 倍越冷清，破发风险越高。申购后资金冻结到交割日，未中签部分全额退回。"}
      </div>

      {/* 申购股数：共享输入，逐行点「申」按这个数量申购 */}
      <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
        <span style={{ color: COLORS.dim, fontSize: 14 }}>{"申购股数"}</span>
        <input
          type="text"
          value={draft}
          onChange={(event: any) => {
            draftTouched.current = true;
            setDraft(event && event.target ? event.target.value : "");
          }}
          style={{
            width: 96,
            padding: "2px 6px",
            fontSize: 14,
            color: COLORS.text,
            background: "#0f1112",
            border: "1px solid " + (lotError ? COLORS.up : COLORS.border),
            borderRadius: 3,
            boxSizing: "border-box",
            outline: "none",
          }}
        />
        <span style={{ color: COLORS.faint, fontSize: 14 }}>
          {"股（1 签 = " + shares(minLot) + " 股）"}
        </span>
        {parsed > 0 ? (
          <span style={{ color: COLORS.dim, fontSize: 14 }}>
            {"= " + Math.round(parsed / Math.max(1, minLot)) + " 签"}
          </span>
        ) : null}
        {cash > 0 ? (
          <span style={{ color: COLORS.faint, fontSize: 14 }}>{"可用现金 " + money(cash)}</span>
        ) : null}
        {lotError ? <span style={{ color: COLORS.up, fontSize: 14 }}>{lotError}</span> : null}
      </div>

      {offers.length === 0 ? (
        <div style={emptyStyle}>
          {"暂无在招新股 —— 城里会有新公司陆续达到上市门槛（规模够了才受理），"}
          {"通过审批后进入申购窗口，这里就会列出它们的发行价、超购倍数与中签率。"}
        </div>
      ) : (
        <OfferTable
          rows={offers}
          lots={lotError ? 0 : parsed}
          cash={cash}
          onSubscribe={onSubscribe}
        />
      )}

      <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
        <span style={{ color: COLORS.title, fontSize: 16, fontWeight: 600 }}>{"我的申购"}</span>
        <span style={{ color: COLORS.faint, fontSize: 14 }}>{"未中签部分交割日全额退回"}</span>
      </div>

      {mine.length === 0 ? (
        <div style={emptyStyle}>
          {"还没有申购记录 —— 在上方填好股数，再点某只新股右侧的「申」（申购资金立即冻结，不可撤单）。"}
        </div>
      ) : (
        <MySubscriptionsTable rows={mine} priceOf={priceOf} />
      )}

      <div style={{ color: COLORS.faint, fontSize: 14, lineHeight: 1.5 }}>
        {"读法：超购 8 倍以上的热门股中签率通常不到 13%，但首日更容易冲高；低于 1 倍的冷门股几乎必中，却可能一上市就亏。"}
        {"申购一经提交不可撤单（A 股口径），未中签的资金在交割日结算时全额退回；"}
        {"中签按签抽，所以只申 1 签也有机会中，只是概率等于中签率本身。"}
      </div>
    </section>
  );
};

export const IpoPanel = React.memo(IpoPanelImpl);
