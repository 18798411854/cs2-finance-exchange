import { EmptyHint, MiniButton, ProgressBar, Section } from "./Controls";
import { RegulationPolicy, RegulationSnapshot } from "./types";
import {
  directionClass,
  directionLabel,
  formatInteger,
  groupThousands,
  progressPercent,
  safeNumber,
} from "./format";
import { issuePolicy } from "./bindings";

import styles from "./styles.css";

/**
 * ② 政策标签页。
 *
 * 内容映射：
 *   契约 §4 政策目录 → 12 张可发布政策卡片（id / 名称 / 方向 / 说明 / 发布按钮）
 *   契约 §2 policies[] → 顶部「当前生效政策数」+ 每张生效卡的剩余天数与进度条
 *
 * 方向着色沿用全局约定：宽松 = 红、收紧 = 绿（与涨跌语义一致）。
 * 契约 §4 明确：同一政策不可叠加，重复发布只刷新持续时间 → 按钮文案写「发布 / 刷新」。
 */

interface PolicyCatalogEntry {
  id: string;
  name: string;
  direction: string;
  summary: string;
}

/** 契约 §4 政策目录，一字不改地照抄；C 侧只展示 id/name/summary/direction。 */
const POLICY_CATALOG: PolicyCatalogEntry[] = [
  {
    id: "rrr_cut",
    name: "降准",
    direction: "loose",
    summary: "流动性↑、指数托底、通胀压力↑",
  },
  {
    id: "rate_hike",
    name: "加息",
    direction: "tight",
    summary: "指数承压、通胀压力↓、资金回笼↑",
  },
  {
    id: "stamp_cut",
    name: "下调印花税",
    direction: "loose",
    summary: "印花税减半、成交活跃",
  },
  {
    id: "stamp_hike",
    name: "上调印花税",
    direction: "tight",
    summary: "印花税上调、资金回笼↑（治理通胀主力）",
  },
  {
    id: "widen_limit",
    name: "放宽涨跌停",
    direction: "loose",
    summary: "涨跌停 ×2、波动↑",
  },
  {
    id: "tighten_limit",
    name: "收紧涨跌停",
    direction: "tight",
    summary: "涨跌停 ÷2、波动↓",
  },
  {
    id: "margin_tighten",
    name: "限制融资",
    direction: "tight",
    summary: "杠杆上限降半",
  },
  {
    id: "margin_ease",
    name: "放宽融资",
    direction: "loose",
    summary: "杠杆上限提高",
  },
  {
    id: "ipo_pause",
    name: "暂停 IPO",
    direction: "tight",
    summary: "ipoOpen = false 一段时间",
  },
  {
    id: "ipo_resume",
    name: "恢复 IPO",
    direction: "loose",
    summary: "ipoOpen = true",
  },
  {
    id: "stabilization_fund",
    name: "平准基金入场",
    direction: "loose",
    summary: "指数托底 + 回笼资金（买入后回吐）",
  },
  {
    id: "speculation_crackdown",
    name: "打击投机",
    direction: "tight",
    summary: "大额申报限制 + 异常交易警示增多",
  },
];

/** 生效政策与目录的对应关系，用于在卡片上显示剩余天数。 */
const findActive = (policies: RegulationPolicy[], id: string) =>
  policies.filter((policy) => policy && policy.id === id)[0];

const remainingText = (policy: RegulationPolicy | undefined) => {
  if (!policy) {
    return "未生效";
  }

  const remaining = Math.max(0, Math.round(safeNumber(policy.remainingDays)));
  const total = Math.max(0, Math.round(safeNumber(policy.totalDays)));
  return `剩余 ${groupThousands(String(remaining))} / ${groupThousands(String(total))} 天`;
};

export const PolicyTab = ({ snapshot }: { snapshot: RegulationSnapshot }) => {
  const activeCount = snapshot.policies.length;

  return (
    <>
      <Section
        title="政策总览"
        extra={
          <span className={styles.tagNeutral}>{`当前生效 ${formatInteger(activeCount)} 项`}</span>
        }
      >
        <div className={styles.noteText}>
          监管会按条件自动出台政策（异常交易、指数急跌、通胀超标都会触发）；你也可以在这里主动发布，
          主动发布与自动发布共用同一套持续天数与冷却。
          同一政策不可叠加，重复发布只刷新持续时间。
        </div>
      </Section>

      <Section title="生效中的政策" extra={`${formatInteger(activeCount)} 项`}>
        {activeCount === 0 ? (
          <EmptyHint text="当前没有生效政策。下方目录中任选一项发布即可。" />
        ) : (
          snapshot.policies.map((policy) => (
            <ActivePolicyRow key={policy.id} policy={policy} />
          ))
        )}
      </Section>

      {/* 全屏版式：目录是这一页最长的一块，让它吃掉内容区剩余高度，
          条目在卡片内部滚动（不再出现"12 条目录下面空一大片"）。 */}
      <Section title="政策目录" extra="契约 §4（发布即整组作用到主模组参数）" fill>
        <div className={`${styles.tableScroll} ${styles.listScroll}`}>
          {POLICY_CATALOG.map((entry) => (
            <CatalogCard
              key={entry.id}
              entry={entry}
              active={findActive(snapshot.policies, entry.id)}
            />
          ))}
        </div>
      </Section>
    </>
  );
};

const ActivePolicyRow = ({ policy }: { policy: RegulationPolicy }) => {
  const percent = progressPercent(policy.remainingDays, policy.totalDays);
  const fillClass =
    policy.direction === "tight" ? styles.progressTight : styles.progressLoose;

  return (
    <div className={styles.policyRow}>
      <div className={styles.policyRowHead}>
        <span className={styles.policyName}>{policy.name || policy.id}</span>
        <span className={`${styles.tag} ${directionClass(policy.direction)}`}>
          {directionLabel(policy.direction)}
        </span>
        <span className={styles.policyDays}>{remainingText(policy)}</span>
      </div>
      <ProgressBar percent={percent} barClassName={fillClass} />
      <div className={styles.policySummary}>{policy.summary || "—"}</div>
    </div>
  );
};

const CatalogCard = ({
  entry,
  active,
}: {
  entry: PolicyCatalogEntry;
  active: RegulationPolicy | undefined;
}) => {
  const percent = active ? progressPercent(active.remainingDays, active.totalDays) : 0;
  const fillClass = entry.direction === "tight" ? styles.progressTight : styles.progressLoose;

  return (
    <div className={styles.catalogCard}>
      <div className={styles.catalogMain}>
        <div className={styles.policyRowHead}>
          <span className={styles.policyName}>{entry.name}</span>
          <span className={`${styles.tag} ${directionClass(entry.direction)}`}>
            {directionLabel(entry.direction)}
          </span>
          <span className={active ? styles.policyDaysActive : styles.policyDays}>
            {remainingText(active)}
          </span>
        </div>
        <div className={styles.policySummary}>{entry.summary}</div>
        <ProgressBar percent={percent} barClassName={fillClass} />
        <div className={styles.policyId}>{entry.id}</div>
      </div>
      <div className={styles.catalogAction}>
        <MiniButton
          label={active ? "刷新" : "发布"}
          onClick={() => issuePolicy(entry.id)}
        />
      </div>
    </div>
  );
};
