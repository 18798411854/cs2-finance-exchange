import { useState } from "react";

import { EmptyHint, MiniButton, Section, Stepper } from "./Controls";
import { CitizenTierCard } from "./CitizenTierCard";
import { RegulationSnapshot, RegulationSuspendedAsset } from "./types";
import {
  formatDay,
  formatInteger,
  formatMoney,
  formatMultiple,
  formatNumber,
  formatPercentPlain,
  safeNumber,
} from "./format";
import {
  resetRegulation,
  resumeAsset,
  setLeverageCap,
  setPriceLimit,
  setStampDuty,
  setTradingHours,
  suspendAsset,
} from "./bindings";

import styles from "./styles.css";

/**
 * ① 监管标签页。
 *
 * 内容映射（契约 §2 regulator 字段）：
 *   priceLimitPercent / stampDutyPercent / leverageCap / circuitBreakerThreshold
 *     → 顶部关键指标
 *   circuitBroken / circuitBrokenUntilDay → 熔断横幅
 *   suspended[]                          → 停牌清单（复牌按钮 → resumeAsset）
 *   collectedTotal / alertCount          → 顶部关键指标
 *
 * 手动调节用 `−` / `+` 步进按钮 + 快捷预设按钮，**没有滑条**（cohtml 拖不动）。
 * 预设档位照抄契约 §零 的 A 股默认机制：主板 ±10%、ST ±5%、科创/创业 ±20%。
 */

interface StepperSpec {
  value: number;
  step: number;
  min: number;
  max: number;
}

/** 步进 + 夹取：避免下发 −3% 税率或 0 倍杠杆这类无效参数。 */
const clampStep = (spec: StepperSpec, delta: number) => {
  const next = safeNumber(spec.value) + delta * spec.step;
  if (next < spec.min) {
    return spec.min;
  }

  if (next > spec.max) {
    return spec.max;
  }

  return Math.round(next * 100) / 100;
};

const clampTo = (spec: StepperSpec, value: number) => {
  const next = safeNumber(value);
  if (next < spec.min) {
    return spec.min;
  }

  if (next > spec.max) {
    return spec.max;
  }

  return Math.round(next * 100) / 100;
};

export const RegulationTab = ({ snapshot }: { snapshot: RegulationSnapshot }) => {
  const regulator = snapshot.regulator;
  const [suspendTarget, setSuspendTarget] = useState("");

  // 契约 §5-R1：两套熔断互通。
  //   · `regulator.circuitBroken` = 本子项目的指数跌幅熔断；
  //   · `regulator.mainMarketHalted` = **主模组**的熔断（会拦所有下单）的只读镜像。
  // 面板的显示口径是**任一为真**（`haltActive`，C# 侧 `MarketHaltRules.IsHaltedForDisplay`
  // 算好下发，`readSnapshot` 再按同一规则兜底），并分别注明原因来源。
  // 只读其中一套就会出现"主模组已熔断、面板显示正常"的自相矛盾。
  const haltActive = regulator.haltActive === true;
  const haltByMain = regulator.mainMarketHalted === true;
  const haltByRegulator = regulator.circuitBroken === true;
  const haltSourceShort = haltByMain && haltByRegulator
    ? "主模组+监管"
    : haltByMain
      ? "主模组"
      : "监管";
  const haltReasonMain = (regulator.mainHaltReason || "").length > 0
    ? regulator.mainHaltReason
    : "未给出原因";
  const haltReasonRegulator =
    `指数跌幅触及 ${formatPercentPlain(regulator.circuitBreakerThreshold)}`
    + (safeNumber(regulator.circuitBrokenUntilDay) < 0
      ? "，解除日待定"
      : `，解除日 ${formatDay(regulator.circuitBrokenUntilDay)}`);
  const haltReasonText = haltByMain && haltByRegulator
    ? `主模组：${haltReasonMain}　/　监管：${haltReasonRegulator}`
    : haltByMain
      ? `主模组：${haltReasonMain}`
      : `监管：${haltReasonRegulator}`;

  const priceLimitSpec: StepperSpec = {
    value: regulator.priceLimitPercent,
    step: 1,
    min: 0,
    max: 50,
  };
  const stampDutySpec: StepperSpec = {
    value: regulator.stampDutyPercent,
    step: 0.01,
    min: 0,
    max: 1,
  };
  const leverageSpec: StepperSpec = {
    value: regulator.leverageCap,
    step: 1,
    min: 1,
    max: 100,
  };

  return (
    <>
      <Section title="关键指标">
        <div className={styles.cellRow}>
          {/* 契约 §八：交易时段状态（只读同步自主模组的闸门）。
              ⚠️ 如实口径：这里的"星期"由游戏日历映射导出（游戏不模拟"星期"这一社会概念），
              周期固定 7 天，与现实日历/节假日无关；闰年进位会让某年"第 1 天"的星期偏移，
              属确定性行为。 */}
          <div className={styles.cell}>
            <span className={styles.cellLabel}>交易时段</span>
            <span className={styles.cellValue}>
              {(regulator.tradingSessionLabel || "").length > 0
                ? regulator.tradingSessionLabel
                : "不限时段"}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>下一次开盘</span>
            <span className={styles.cellValue}>
              {(regulator.tradingSessionNextOpen || "").length > 0
                ? regulator.tradingSessionNextOpen
                : "—"}
            </span>
          </div>
          {/* 一键切换「规定时段 ↔ 不限时段」（契约 §八 v1.1）。
              唯一事实来源是**主模组设置**：这里只是按下按钮，转发给主模组的同一个写入口。
              主模组缺失 / 版本过旧（桥接不支持）时**隐藏按钮**并给出说明，绝不显示错误态。 */}
          <div className={styles.cell}>
            <span className={styles.cellLabel}>时段切换</span>
            <span className={styles.cellValue}>
              {regulator.tradingSessionToggleAvailable ? (
                <MiniButton
                  label={regulator.tradingSessionEnabled ? "切换为不限时段" : "切换为按规则"}
                  onClick={() => setTradingHours(!regulator.tradingSessionEnabled)}
                />
              ) : (
                <span className={styles.hint}>需要主模组（未连接）</span>
              )}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>涨跌停幅度</span>
            <span className={styles.cellValue}>
              {safeNumber(regulator.priceLimitPercent) <= 0
                ? "不限制"
                : formatPercentPlain(regulator.priceLimitPercent)}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>印花税率</span>
            <span className={styles.cellValue}>
              {formatPercentPlain(regulator.stampDutyPercent)}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>杠杆上限</span>
            <span className={styles.cellValue}>{formatMultiple(regulator.leverageCap)}</span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>熔断阈值</span>
            <span className={styles.cellValue}>
              {formatPercentPlain(regulator.circuitBreakerThreshold)}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>累计税收</span>
            <span className={styles.cellValue}>{formatMoney(regulator.collectedTotal)}</span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>异常交易警示</span>
            <span className={styles.cellValue}>{formatInteger(regulator.alertCount)} 次</span>
          </div>
          {/* 全屏版式：9 个指标格放在**同一个** cellRow 里，这样它们平分整行宽度
              （分成两行时，6 格那行每格 ~415px、3 格那行每格 ~830px，宽窄不一很难看）。 */}
          <div className={styles.cell}>
            <span className={styles.cellLabel}>停牌标的</span>
            <span className={styles.cellValue}>
              {formatInteger(regulator.suspendedCount)} 只
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>熔断状态</span>
            <span className={styles.cellValue}>
              {haltActive ? `熔断中（${haltSourceShort}）` : "正常"}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>熔断解除日</span>
            <span className={styles.cellValue}>
              {regulator.circuitBroken && safeNumber(regulator.circuitBrokenUntilDay) >= 0
                ? formatDay(regulator.circuitBrokenUntilDay)
                : "—"}
            </span>
          </div>
        </div>
      </Section>

      {haltActive ? (
        <div className={styles.circuitBanner}>
          <div className={styles.circuitBannerTop}>
            <span className={styles.circuitDot}>●</span>
            <span className={styles.circuitText}>
              {`全市场熔断中（${haltSourceShort}）：禁止开仓`}
            </span>
          </div>
          <div className={styles.circuitBannerBottom}>
            {/* 原因来源逐条写清：主模组的原因来自 `marketHalted/haltReason`，
                监管的原因是自己的指数跌幅与解除日。两套都触发时两条都显示。 */}
            <span className={styles.circuitUntil}>{haltReasonText}</span>
            <div className={styles.circuitBar}>
              <div className={styles.circuitBarFill} style={{ width: "100%" }} />
            </div>
          </div>
        </div>
      ) : (
        <div className={styles.circuitBannerOff}>熔断未触发，市场正常交易</div>
      )}

      {/* 全屏版式：主列表与侧栏**并排**，两列都由 flex 吃掉剩余高度。
          左列放停牌清单（列表在剩余高度内滚动），右列放参数与手动停牌；
          两者都不再是"固定高度的横带"，底部不会剩下大片空白。 */}
      <div className={`${styles.splitRow} ${styles.splitRowFill}`}>
        <div className={styles.splitCol}>
          <Section
            title="停牌清单"
            fill
            center={regulator.suspended.length === 0}
            extra={`共 ${formatInteger(
              regulator.suspendedCount > 0 ? regulator.suspendedCount : regulator.suspended.length,
            )} 只`}
          >
            {regulator.suspended.length === 0 ? (
              <EmptyHint text="当前没有停牌标的。" />
            ) : (
              <>
                <div className={styles.tableHead}>
                  <span className={`${styles.cellCode} ${styles.th}`}>代码</span>
                  <span className={`${styles.cellReason} ${styles.th}`}>原因</span>
                  <span className={`${styles.cellDay} ${styles.th}`}>停牌游戏日</span>
                  <span className={`${styles.cellAction} ${styles.th}`}>操作</span>
                </div>
                {/* 行放进可滚动容器：表头留在外面，滚动时始终可见 */}
                <div className={`${styles.tableScroll} ${styles.listScroll}`}>
                  {regulator.suspended.map((item) => (
                    <SuspendedRow key={item.assetId} item={item} />
                  ))}
                </div>
              </>
            )}
          </Section>
        </div>

        <div className={styles.splitColSide}>
          <Section title="手动调节" extra="步进按钮 + 快捷预设（本引擎不支持滑条）">
            <div className={styles.stepperRowWrap}>
              <Stepper
                label="涨跌停幅度"
                valueText={
                  regulator.priceLimitPercent <= 0
                    ? "0.00%（不限制）"
                    : formatPercentPlain(regulator.priceLimitPercent)
                }
                hint="每步 ±1.00%；0 = 不限制（价格不再被涨跌停夹住）"
                activeValue={regulator.priceLimitPercent}
                presets={[
                  { label: "主板 10%", value: 10 },
                  { label: "ST 5%", value: 5 },
                  { label: "科创 20%", value: 20 },
                  { label: "不限制", value: 0 },
                ]}
                onStep={(delta) => setPriceLimit(clampStep(priceLimitSpec, delta))}
                onSet={(value) => setPriceLimit(clampTo(priceLimitSpec, value))}
              />
              <Stepper
                label="印花税率"
                valueText={formatPercentPlain(regulator.stampDutyPercent)}
                hint="每步 ±0.01%"
                presets={[
                  { label: "0.05%（现行）", value: 0.05 },
                  { label: "0.10%", value: 0.1 },
                  { label: "0.20%", value: 0.2 },
                  { label: "免征", value: 0 },
                ]}
                onStep={(delta) => setStampDuty(clampStep(stampDutySpec, delta))}
                onSet={(value) => setStampDuty(clampTo(stampDutySpec, value))}
              />
              <Stepper
                label="杠杆上限"
                valueText={formatMultiple(regulator.leverageCap)}
                hint="每步 ±1x"
                presets={[
                  { label: "5x", value: 5 },
                  { label: "20x（默认）", value: 20 },
                  { label: "50x", value: 50 },
                  { label: "100x", value: 100 },
                ]}
                onStep={(delta) => setLeverageCap(clampStep(leverageSpec, delta))}
                onSet={(value) => setLeverageCap(clampTo(leverageSpec, value))}
              />
            </div>
            <div className={styles.actionRow}>
              <button className={styles.actionButton} onClick={() => resetRegulation()}>
                恢复默认监管参数
              </button>
              <span className={styles.noteText}>
                恢复默认会同时清空已发布政策；涨跌停为 0 表示不限制。
              </span>
            </div>
          </Section>

          {/*
            注意：这里**不能**用原生 <select>。
            react-dom 在客户端挂载 <select> 时会走宿主逻辑读取 `node.options` 集合
            （见 react-dom 的 ReactDOMSelect → updateOptions：`var options = node.options;
            for (var i = 0; i < options.length; i++)`），而 cohtml 的 DOM 没有 `options`
            集合，于是抛 "Cannot read properties of undefined (reading 'length')"，
            整个面板被错误边界替换成「金融监管界面渲染失败」。
            服务端渲染（renderToStaticMarkup）不会走这段逻辑，所以离线测试抓不到它。
            结论：表单类原生控件一律换成按钮列表。详见 docs\PLAYBOOK.md。
          */}
          <Section
            title="手动停牌"
            extra="从已上市本地公司中选择"
            fill
            center={snapshot.listings.listed.length === 0}
          >
            {snapshot.listings.listed.length === 0 ? (
              <EmptyHint text="尚无可用标的：先在「上市审批」标签页批准一家本地公司。" />
            ) : (
              <div className={`${styles.pickList} ${styles.listScroll}`}>
                {snapshot.listings.listed.map((item) => {
                  const value = item.symbol || item.companyId;
                  return (
                    <button
                      key={item.companyId}
                      className={
                        suspendTarget === value
                          ? `${styles.pickRow} ${styles.pickRowActive}`
                          : styles.pickRow
                      }
                      onClick={() => setSuspendTarget(value)}
                    >
                      <span className={`${styles.cellCode} ${styles.cellStrong}`}>{value}</span>
                      <span className={styles.listedName}>{item.name}</span>
                      <span className={styles.listedPrice}>{formatMoney(item.price)}</span>
                    </button>
                  );
                })}
              </div>
            )}
            <div className={styles.actionRow}>
              <button
                // 基类必须始终在：只给修饰类会让按钮丢掉 padding / 字号 / 边框圆角，
                // 退化成浏览器原生按钮（2006 年的观感），对比度与可读性一起崩。
                className={`${styles.actionButton}${
                  suspendTarget ? "" : " " + styles.actionButtonMuted
                }`}
                onClick={() => {
                  if (suspendTarget) {
                    suspendAsset(suspendTarget);
                  }
                }}
              >
                停牌
              </button>
              <span className={styles.noteText}>
                {suspendTarget
                  ? `已选择 ${suspendTarget}：停牌期间主模组会拒绝该标的的一切开仓与平仓；复牌请在上方停牌清单里点「复牌」。`
                  : "先在上方选择一个标的，再点「停牌」。"}
              </span>
            </div>
          </Section>

          {/* 风险警示与退市已**拆到独立页签**（②「风险警示」）：

              - 原「风险警示与退市」区（标的列表 + 实施 ST/*ST/摘帽/强制退市/重组上市）
                整块移走，绝不在这里再显示一份（否则同一操作两处入口、两处状态）；
              - 新页签的组件是 RiskTab.tsx，数据同样只读自主模组快照的 `risk` 镜像。 */}
        </div>
      </div>

      {/* 市民与机构持仓 / 交易冻结额：**从主模组「市银行」窗口搬到这里**
          （纯 UI 位置调整，不是复制）。填充「监管」页下方原本空着的区域；
          数据仍来自主模组快照的 8 个 citizen* 字段，本组件只读不写。 */}
      <CitizenTierCard />

      <div className={styles.note}>
        {`当前快照 revision ${formatInteger(snapshot.revision)}${
          snapshot.statusMessage ? ` · ${snapshot.statusMessage}` : ""
        }`}
      </div>
    </>
  );
};

/**
 * 停牌清单的一行。
 */
const SuspendedRow = ({ item }: { item: RegulationSuspendedAsset }) => (  <div className={styles.tableRow}>
    <span className={`${styles.cellCode} ${styles.cellStrong}`}>{item.symbol || item.assetId}</span>
    <span className={styles.cellReason}>{item.reason || "—"}</span>
    <span className={styles.cellDay}>{formatDay(item.dayIndex)}</span>
    <span className={styles.cellAction}>
      <MiniButton label="复牌" onClick={() => resumeAsset(item.assetId)} />
    </span>
  </div>
);
