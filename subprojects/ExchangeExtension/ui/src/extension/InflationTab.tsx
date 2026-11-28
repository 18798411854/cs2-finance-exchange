import { EmptyHint, ProgressBar, Section } from "./Controls";
import { RegulationSnapshot } from "./types";
import {
  clampPercent,
  formatMoneySigned,
  formatNumber,
  formatSigned,
  levelClass,
  levelText,
  safeNumber,
} from "./format";

import styles from "./styles.css";

/**
 * ③ 通胀标签页。
 *
 * 内容映射（契约 §2 inflation + §5 口径）：
 *   index    → 大号数字（100 = 基准）
 *   pressure → 0..100 压力条
 *   injected / drained / net → 资金流向三格
 *   level    → 等级文案，按 §5 阈值着色（温和/偏高/严重/恶性）
 *
 * ⚠️ 必须如实标注：这是**本模组自身注入城市的资金规模**，不是游戏原生通胀。
 */

export const InflationTab = ({ snapshot }: { snapshot: RegulationSnapshot }) => {
  const inflation = snapshot.inflation;
  const index = safeNumber(inflation.index);
  const pressure = clampPercent(inflation.pressure);
  const level = levelText(inflation.level, inflation.index);
  const flowEmpty =
    safeNumber(inflation.injected) === 0 &&
    safeNumber(inflation.drained) === 0 &&
    safeNumber(inflation.net) === 0;

  return (
    <>
      {/* 全屏版式：大号指数吃掉内容区剩余高度并**纵向居中**（全屏下 92px 的数字居中显示，
          而不是顶在上沿、下面空掉一大片）；资金流向与口径说明依次贴在其下。 */}
      <Section title="通胀指数" extra="100 = 基准" fill center>
        <div className={styles.indexHero}>
          <span className={`${styles.indexBig} ${levelClass(inflation.index)}`}>
            {formatNumber(index)}
          </span>
          <span className={`${styles.levelTag} ${levelClass(inflation.index)}`}>{level}</span>
        </div>
        <div className={styles.pressureRow}>
          <span className={styles.pressureLabel}>压力</span>
          <ProgressBar
            percent={pressure}
            barClassName={index >= 220 ? styles.progressDanger : undefined}
          />
          <span className={styles.pressureValue}>{`${pressure} / 100`}</span>
        </div>
        <div className={styles.noteText}>
          等级阈值：&lt;110 温和 / &lt;150 偏高 / &lt;220 严重 / 其余 恶性。
        </div>
      </Section>

      <Section title="资金流向" extra="本模组口径">
        {flowEmpty ? <EmptyHint text="尚无资金流水：进入城市并开始交易后这里会出现数据。" /> : null}
        <div className={styles.cellRow}>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>累计流入</span>
            <span className={`${styles.cellValue} ${styles.up}`}>
              {formatMoneySigned(Math.abs(safeNumber(inflation.injected)))}
            </span>
            <span className={styles.cellFoot}>本模组付给玩家的钱</span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>累计回笼</span>
            <span className={`${styles.cellValue} ${styles.down}`}>
              {formatMoneySigned(-Math.abs(safeNumber(inflation.drained)))}
            </span>
            <span className={styles.cellFoot}>印花税 / 罚没 / 平准基金回吐</span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>净流动性</span>
            <span className={`${styles.cellValue} ${netToneClass(inflation.net)}`}>
              {formatSigned(inflation.net)}
            </span>
            <span className={styles.cellFoot}>= 累计流入 − 累计回笼</span>
          </div>
        </div>
      </Section>

      <div className={styles.disclaimer}>
        <div className={styles.disclaimerTitle}>口径说明（务必先读）</div>
        <div className={styles.disclaimerText}>
          本指数衡量的是「本模组自身注入城市的资金规模」，不是游戏原生通胀。
          它只统计本模组付给玩家与从玩家处回笼的资金（行情盈亏结算、税率加成、市民服务费、印花税、
          罚没、平准基金回吐），与游戏内商品价格、工资、地价等原生经济无关。
        </div>
        <div className={styles.disclaimerText}>
          计算口径：index = 100 × (1 + net / (base × 12))，夹在 [0, 500]；
          pressure = normalize(index, 100, 300) × 100；base 取城市月度预算收入，保底 1。
        </div>
      </div>
    </>
  );
};

/** 净流动性着色：正为注入（红）、负为回笼（绿）。 */
const netToneClass = (net: number) => {
  const safe = safeNumber(net);
  if (Math.abs(safe) < 0.0001) {
    return "";
  }

  return safe > 0 ? styles.up : styles.down;
};
