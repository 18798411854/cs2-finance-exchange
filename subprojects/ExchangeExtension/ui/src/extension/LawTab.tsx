import { useState } from "react";

import { EmptyHint, MiniButton, Section, Stepper } from "./Controls";
import { RegulationConvict, RegulationLawArticle, RegulationSnapshot } from "./types";
import {
  formatDay,
  formatInteger,
  formatMoney,
  formatNumber,
  formatPercentPlain,
  safeNumber,
} from "./format";
import {
  applyLawPreset,
  clearConvictions,
  launchCrackdown,
  releaseConvict,
  setConfiscationPercent,
  setJailDays,
  setLawEnabled,
  setSuspicionThreshold,
  toggleArticle,
} from "./bindings";

import styles from "./styles.css";

/**
 * ⑤ 法规标签页（docs\FINANCIAL_LAW-CONTRACT.md §3 字段 / §4 触发器 / §6 界面）。
 *
 * 内容映射：
 *   law.enabled / crackdownActive            → 执法总览（总开关状态、专项打击状态）
 *   law.jailedNow / convictedTotal /
 *   confiscatedTotal / lastSweepDay / scannedToday → 顶部指标
 *   law.articles[]                           → 法规条文列表（toggleArticle）
 *   law.suspicionThreshold / jailDays /
 *   confiscationPercent                      → 参数调节（步进 + 预设，**没有滑条**）
 *   law.convicted[]                          → 公示名单表格（releaseConvict）
 *
 * 界面约束：
 *  - **绝不使用 `<input type="range">`**（cohtml 下拖不动且不报错，触发器根本不会被调用），
 *    也**绝不使用 `<select>`/`<option>`**（react-dom 客户端挂载时会读 DOM 的 options
 *    集合，cohtml 没有该集合 → 整个面板被错误边界替换）。数值一律 `−`/`+` + 预设按钮，
 *    多选一用按钮行。
 *  - 数字全部经 format.ts 手写千分位 + `toFixed(2)`，**禁止 toLocaleString**；
 *    所有字段过 `safeNumber`，界面上不允许出现 NaN。
 *  - 样式尺寸全部明确 px / %，只用 Flexbox（禁用清单见 docs\PLAYBOOK.md 第二节）。
 */

/** 整数夹取：三个参数都是整数档位，避免下发越界值（如刑期 0）。 */
const clampInt = (value: number | undefined, min: number, max: number) => {
  const safe = Math.round(safeNumber(value));
  if (safe < min) {
    return min;
  }

  if (safe > max) {
    return max;
  }

  return safe;
};

/** 步进：`−` / `+` 一次，结果夹取在 [min, max]。 */
const stepInt = (
  current: number | undefined,
  delta: number,
  step: number,
  min: number,
  max: number,
) => clampInt(safeNumber(current) + delta * step, min, max);

/**
 * 契约 §2 的条文目录（id / 名称 / 判定重心，一个字不改地照抄）。
 *
 * 为什么要有这份静态目录：与 PolicyTab 的 POLICY_CATALOG 同样的理由 ——
 * C# 侧（并行开发）尚未下发 `law.articles` 时，界面也必须能展示完整的 5 条法规，
 * 否则玩家看到的是一个空区块。此时**如实标注为静态目录**，不假装是真实开关状态。
 */
const LAW_ARTICLE_FALLBACK: RegulationLawArticle[] = [
  {
    id: "excessive_trading",
    name: "禁止过度投机",
    summary: "判定重心：市场成交量 × 家庭财产",
    enabled: false,
  },
  {
    id: "excessive_leverage",
    name: "禁止高杠杆投机",
    summary: "判定重心：杠杆使用强度 × 家庭财产",
    enabled: false,
  },
  {
    id: "market_manipulation",
    name: "禁止操纵市场",
    summary: "判定重心：异常交易警示 alertCount × 教育程度",
    enabled: false,
  },
  {
    id: "hoarding",
    name: "禁止囤积居奇",
    summary: "判定重心：市民持仓集中度 × 家庭财产",
    enabled: false,
  },
  {
    id: "insider_trading",
    name: "禁止内幕交易",
    summary: "判定重心：教育与财富显著偏离均值",
    enabled: false,
  },
];

export const LawTab = ({ snapshot }: { snapshot: RegulationSnapshot }) => {
  const law = snapshot.law;
  const articles = law.articles;
  const convicted = law.convicted;
  const enabledArticles = articles.filter((item) => item && item.enabled === true).length;
  /** C# 尚未下发条文目录时退回契约 §2 的静态目录（并在界面上如实标注）。 */
  const usingFallback = articles.length === 0;
  const articleRows = usingFallback ? LAW_ARTICLE_FALLBACK : articles;

  /**
   * 「清空公示名单」不可撤销，先点一次进入待确认状态，再点一次才真正下发
   * （对齐本面板一贯的"显式两步"风格，避免误点丢掉公示记录）。
   */
  const [clearArmed, setClearArmed] = useState(false);

  // ===== 暂存 → 【保存设置】才生效（上架前需求）=====
  //
  // 调参控件改动只写本地暂存（draft）；点【保存设置】才一次性下发全部改动。
  // 未保存时按钮上会带「● 未保存」，避免"以为已经生效"。
  //
  // ⚠️ 两个例外（界面上有明确文案）：
  //   1. **法规条文开关**（每条条文）仍然是即时生效的；
  //   2. **预设方案按钮**（宽松/中性/严格）是**立即应用并保存**的。
  type LawDraft = {
    enabled: boolean;
    threshold: number;
    jailDays: number;
    confiscation: number;
  };

  const [draft, setDraft] = useState<LawDraft | null>(null);

  const baseEnabled = law.enabled === true;
  const baseThreshold = clampInt(law.suspicionThreshold, 0, 100);
  const baseJailDays = clampInt(law.jailDays, 1, 360);
  const baseConfiscation = clampInt(law.confiscationPercent, 0, 100);

  const draftEnabled = draft ? draft.enabled : baseEnabled;
  const draftThreshold = draft ? draft.threshold : baseThreshold;
  const draftJailDays = draft ? draft.jailDays : baseJailDays;
  const draftConfiscation = draft ? draft.confiscation : baseConfiscation;
  const dirty = draft !== null;

  const editDraft = (patch: Partial<LawDraft>) => {
    setDraft({
      enabled: draft ? draft.enabled : baseEnabled,
      threshold: draft ? draft.threshold : baseThreshold,
      jailDays: draft ? draft.jailDays : baseJailDays,
      confiscation: draft ? draft.confiscation : baseConfiscation,
      ...patch,
    });
  };

  /** 【保存设置】：把暂存值一次性全部下发。 */
  const saveDraft = () => {
    if (!draft) {
      return;
    }

    setLawEnabled(draft.enabled);
    setSuspicionThreshold(draft.threshold);
    setJailDays(draft.jailDays);
    setConfiscationPercent(draft.confiscation);
    setDraft(null);
  };

  /**
   * 预设方案按钮：**立即应用并保存**（C# 侧 applyLawPreset 一次写好三项参数），
   * 同时把暂存里的这三项同步成预设值，避免暂存与真实状态不一致。
   */
  const applyPreset = (presetId: string) => {
    const preset = law.presets.find((item) => item.id === presetId);
    if (!preset) {
      return;
    }

    applyLawPreset(presetId);
    if (draft) {
      setDraft({
        enabled: draft.enabled,
        threshold: clampInt(preset.suspicionThreshold, 0, 100),
        jailDays: clampInt(preset.jailDays, 1, 360),
        confiscation: clampInt(preset.confiscationPercent, 0, 100),
      });
    }
  };

  const lastSweep = safeNumber(law.lastSweepDay);
  const jailedNow = clampInt(law.jailedNow, 0, 999999);

  return (
    <>
      <Section
        title="执法总览"
        extra={
          law.enabled ? (law.crackdownActive ? "专项打击进行中" : "例行执法") : "总开关已停用"
        }
      >
        <div className={styles.cellRow}>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>金融法规</span>
            <span className={`${styles.cellValue} ${law.enabled ? styles.lawOn : styles.lawOff}`}>
              {law.enabled ? "已启用" : "已停用"}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>当前在押</span>
            <span className={styles.cellValue}>{`${formatInteger(jailedNow)} 人`}</span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>累计判决</span>
            <span className={styles.cellValue}>
              {`${formatInteger(law.convictedTotal)} 人`}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>累计没收（入财政）</span>
            <span className={`${styles.cellValue} ${styles.up}`}>
              {formatMoney(law.confiscatedTotal)}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>上次执法游戏日</span>
            <span className={styles.cellValue}>
              {lastSweep < 0 ? "尚未执法" : formatDay(lastSweep)}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>本日已审查</span>
            <span className={styles.cellValue}>{`${formatInteger(law.scannedToday)} 人`}</span>
          </div>
        </div>
        <div className={styles.noteText}>
          {law.enabled
            ? `法规总开关已开启；全部条文关闭时停止执法。上次执法：${
                lastSweep < 0 ? "尚未执法" : formatDay(lastSweep)
              }。`
            : "法规总开关已关闭：停止一切例行执法与专项打击，已有的在押状态与公示记录保持不变。"}
        </div>
      </Section>

      {/* 全屏版式：条文用**两栏**排布（3 + 2），既省下一半纵向空间，
          也避免 2500px 宽的单行摘要；参数调节与执法操作放进右侧固定宽列，
          两者合起来正好和条文卡片一样高，横向不再浪费。 */}
      <div className={styles.splitRow}>
        <div className={styles.splitCol}>
          <Section
            title="法规条文"
            extra={
              usingFallback
                ? "契约 §2 静态目录（C# 尚未下发 law.articles）"
                : `${formatInteger(enabledArticles)} / ${formatInteger(articles.length)} 已启用`
            }
          >
            <div className={styles.splitRow}>
              <div className={styles.splitCol}>
                {articleRows.slice(0, 3).map((article, index) => (
                  <ArticleRow
                    key={`${(article && article.id) || "article"}#${index}`}
                    article={article}
                  />
                ))}
              </div>
              <div className={styles.splitCol}>
                {articleRows.slice(3).map((article, index) => (
                  <ArticleRow
                    key={`${(article && article.id) || "article"}#${index + 3}`}
                    article={article}
                  />
                ))}
              </div>
            </div>
            {usingFallback ? (
              <div className={styles.noteText}>
                上面是契约 §2 的冻结目录，仅作占位展示（开关状态未知）；
                C# 侧开始下发 law.articles 后会显示真实条文与开关状态。
              </div>
            ) : null}
          </Section>
        </div>

        <div className={styles.splitColSide}>
          <Section
            title="参数调节"
            extra={dirty ? "● 有未保存的改动" : "改动需点【保存设置】生效"}
          >
            <div className={styles.stepperRowWrap}>
              <Stepper
                label="投机嫌疑阈值"
                valueText={`${formatInteger(draftThreshold)} / 100`}
                hint="每步 ±1（0..100）"
                activeValue={draftThreshold}
                presets={[
                  { label: "宽松 50", value: 50 },
                  { label: "默认 70", value: 70 },
                  { label: "严格 85", value: 85 },
                  { label: "零容忍 100", value: 100 },
                ]}
                onStep={(delta) => editDraft({ threshold: stepInt(draftThreshold, delta, 1, 0, 100) })}
                onSet={(value) => editDraft({ threshold: clampInt(value, 0, 100) })}
              />
              <Stepper
                label="基准刑期（游戏日）"
                valueText={`${formatInteger(draftJailDays)} 天`}
                hint="每步 ±5（1..360）"
                activeValue={draftJailDays}
                presets={[
                  { label: "7 天", value: 7 },
                  { label: "30 天（默认）", value: 30 },
                  { label: "90 天", value: 90 },
                  { label: "360 天", value: 360 },
                ]}
                onStep={(delta) => editDraft({ jailDays: stepInt(draftJailDays, delta, 5, 1, 360) })}
                onSet={(value) => editDraft({ jailDays: clampInt(value, 1, 360) })}
              />
              <Stepper
                label="没收比例"
                valueText={formatPercentPlain(draftConfiscation)}
                hint="每步 ±5%（0..100%）"
                activeValue={draftConfiscation}
                presets={[
                  { label: "不没收 0%", value: 0 },
                  { label: "50%", value: 50 },
                  { label: "80%", value: 80 },
                  { label: "全额 100%（默认）", value: 100 },
                ]}
                onStep={(delta) =>
                  editDraft({ confiscation: stepInt(draftConfiscation, delta, 5, 0, 100) })
                }
                onSet={(value) => editDraft({ confiscation: clampInt(value, 0, 100) })}
              />
            </div>

            {/* 【保存设置】+ 三套预设方案（宽松 / 中性 / 严格） */}
            <div className={styles.cellRow}>
              <MiniButton
                label={dirty ? "保存设置 ●" : "保存设置"}
                onClick={saveDraft}
              />
              <MiniButton
                label="放弃改动"
                muted
                onClick={() => setDraft(null)}
              />
              <span className={styles.hint}>
                {dirty
                  ? "有未保存的改动：上面三项与法规总开关都还没生效。"
                  : "改动先暂存，点【保存设置】一次性生效。条文开关仍是即时生效。"}
              </span>
            </div>

            <div className={styles.presetRow}>
              {law.presets.length === 0 ? (
                <span className={styles.hint}>预设方案由 C# 侧下发（暂未收到）。</span>
              ) : (
                law.presets.map((preset) => (
                  <button
                    key={`law-preset-${preset.id}`}
                    className={styles.presetButton}
                    onClick={() => applyPreset(preset.id)}
                  >
                    {`${preset.name}（阈值 ${formatInteger(preset.suspicionThreshold)} / 刑期 ${formatInteger(preset.jailDays)} 日 / 没收 ${formatPercentPlain(preset.confiscationPercent)}）`}
                  </button>
                ))
              )}
            </div>
            <div className={styles.noteText}>
              预设方案按钮是**立即应用并保存**的（一次性写入阈值 / 基准刑期 / 没收比例）；
              步进器与预设档位则走"暂存 →【保存设置】"。
              刑期按嫌疑度缩放：实际刑期 = round(基准刑期 × (0.5 + 嫌疑度 / 200))，夹在 [1, 720] 游戏日。
              没收比例作用于判决对象的家庭财产（保底留 0，不可为负）。
            </div>
          </Section>

          <Section title="执法操作" extra={law.crackdownActive ? "进行中" : "待命"}>
            <div className={styles.actionRow}>
              <button className={styles.actionButton} onClick={() => launchCrackdown()}>
                发起专项打击
              </button>
              <button
                className={styles.actionButton}
                onClick={() => editDraft({ enabled: !draftEnabled })}
              >
                {draftEnabled ? "停用法规（待保存）" : "启用法规（待保存）"}
              </button>
              <button
                className={clearArmed ? styles.actionButtonDanger : styles.actionButton}
                onClick={() => {
                  if (clearArmed) {
                    clearConvictions();
                    setClearArmed(false);
                  } else {
                    setClearArmed(true);
                  }
                }}
              >
                {clearArmed ? "确认清空名单" : "清空公示名单"}
              </button>
            </div>
            <div className={styles.noteText}>
              「发起专项打击」会立即执行一次全量执法（仍受单次审查 / 判决限流约束）；
              「清空公示名单」只删除公示记录，不影响在押状态与已没收金额。
            </div>
          </Section>
        </div>
      </div>

      {/* 名单最多 200 条：吃掉这一页剩余高度，在卡片内部滚动
          （不再是固定 260px；max-width:100% 宽度护栏 + box-sizing 必须有 —— 
          PLAYBOOK 第三节第 3 条：overflow 只裁视觉不裁布局宽度）。 */}
      <Section
        title="执法公示名单"
        extra={`${formatInteger(convicted.length)} 条`}
        fill
        center={convicted.length === 0}
      >
        {convicted.length === 0 ? (
          <EmptyHint text="公示名单为空。例行执法或专项打击判决后会在这里公布被没收财产并关入监狱的市民。" />
        ) : (
          <>
            <div className={styles.convictHead}>
              <span className={`${styles.convictName} ${styles.th}`}>市民姓名</span>
              <span className={`${styles.convictArticle} ${styles.th}`}>罪名</span>
              <span className={`${styles.convictSuspicion} ${styles.th}`}>嫌疑度</span>
              <span className={`${styles.convictJail} ${styles.th}`}>刑期</span>
              <span className={`${styles.convictMoney} ${styles.th}`}>没收金额</span>
              <span className={`${styles.convictDay} ${styles.th}`}>判决游戏日</span>
              <span className={`${styles.convictStatus} ${styles.th}`}>状态</span>
              <span className={`${styles.convictAction} ${styles.th}`}>操作</span>
            </div>
            <div className={`${styles.convictScroll} ${styles.listScroll}`}>
              {convicted.map((item, index) => (
                <ConvictRow
                  key={`${(item && item.citizenId) || "convict"}#${index}`}
                  item={item}
                />
              ))}
            </div>
          </>
        )}
      </Section>

      <div className={styles.disclaimer}>
        <div className={styles.disclaimerTitle}>模型口径（务必先读）</div>
        <div className={styles.disclaimerText}>
          嫌疑度按家庭财产、教育程度与市场强度等可观测代理建模；游戏没有逐笔市民交易记录。
          公示名单是模型推断的结果，不是对每个市民逐笔交易的审计。
        </div>
        <div className={styles.disclaimerText}>
          代理量：家庭财产（Household.m_Resources）、教育程度（CitizenFlags.EducationBit*）、
          市场侧强度（成交量 / 波动 / 市民持仓集中度 / 异常交易警示次数）、以及每条法规各自的权重。
        </div>
        <div className={styles.disclaimerText}>
          执行口径：判决时按没收比例真实扣减家庭财产，并把等额资金计入财政；
          沙盒无限资金模式下只扣市民、不加财政，金额照常记录。释放会移除 Criminal 组件并标记为已释放，
          不退还已没收金额。
        </div>
      </div>
    </>
  );
};

/** 单条法规：名称 + 说明 + 启用状态（颜色与文案双区分）+ 开关按钮。 */
const ArticleRow = ({ article }: { article: RegulationLawArticle }) => {
  const on = article && article.enabled === true;
  const id = (article && article.id) || "";
  const name = (article && article.name) || id || "未命名条文";

  return (
    <div className={styles.lawRow}>
      <div className={styles.lawMain}>
        <div className={styles.lawHead}>
          <span className={styles.lawName}>{name}</span>
          <span className={`${styles.lawStatus} ${on ? styles.lawOn : styles.lawOff}`}>
            {on ? "已启用" : "已停用"}
          </span>
        </div>
        <div className={styles.lawSummary}>
          {(article && article.summary) || "（该条文暂无说明）"}
        </div>
        <div className={styles.lawId}>{id || "—"}</div>
      </div>
      <div className={styles.lawAction}>
        <MiniButton
          label={on ? "停用" : "启用"}
          muted={on}
          onClick={() => {
            if (id) {
              toggleArticle(id);
            }
          }}
        />
      </div>
    </div>
  );
};

/** 公示名单一行：姓名 / 罪名（或死因）/ 嫌疑度 / 刑期 / 没收金额 / 判决日 / 状态 / 释放。 */
const ConvictRow = ({ item }: { item: RegulationConvict }) => {
  const released = item && item.released === true;
  // 契约 §7：因债务违约死亡的记录复用同一张表，用 cause + debtAmount 区分展示。
  const deceased = item && item.deceased === true;
  const cause = (item && item.cause) || "";
  const citizenId = (item && item.citizenId) || "";

  return (
    <div
      className={
        deceased
          ? styles.convictRowDeceased
          : released
            ? styles.convictRowReleased
            : styles.convictRow
      }
    >
      <span className={`${styles.convictName} ${styles.cellStrong}`}>
        {(item && item.name) || "—"}
      </span>
      <span className={styles.convictArticle}>
        {deceased ? `死因：${cause}` : (item && (item.articleName || item.articleId)) || "—"}
      </span>
      <span className={styles.convictSuspicion}>{formatInteger(item && item.suspicion)}</span>
      <span className={styles.convictJail}>
        {deceased ? "—" : `${formatInteger(item && item.jailDays)} 天`}
      </span>
      <span className={styles.convictMoney}>
        {deceased ? formatMoney(item && item.debtAmount) : formatMoney(item && item.confiscated)}
      </span>
      <span className={styles.convictDay}>{formatDay(item && item.dayIndex)}</span>
      <span
        className={`${styles.convictStatus} ${
          deceased ? styles.convictDeceased : released ? styles.convictReleased : styles.convictJailed
        }`}
      >
        {deceased ? "已死亡" : released ? "已释放" : "在押"}
      </span>
      <span className={styles.convictAction}>
        {deceased ? (
          <span className={styles.buttonSlotBlocked}>
            <MiniButton label="已死亡" muted onClick={() => undefined} />
          </span>
        ) : released ? (
          <span className={styles.buttonSlotBlocked}>
            <MiniButton label="已释放" muted onClick={() => undefined} />
          </span>
        ) : (
          <span className={styles.buttonSlot}>
            <MiniButton
              label="释放"
              onClick={() => {
                if (citizenId) {
                  releaseConvict(citizenId);
                }
              }}
            />
          </span>
        )}
      </span>
    </div>
  );
};
