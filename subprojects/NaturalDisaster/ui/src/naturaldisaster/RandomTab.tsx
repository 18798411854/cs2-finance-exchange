import {
  setChance,
  setCooldownSeconds,
  setDailyLimit,
  setManualDailyLimit,
  setMinInterval,
  setRandomDailyLimit,
  setRandomEnabled,
} from "naturaldisaster/bindings";
import { ChoiceRow, KeyValue, Section, Stepper, ToggleRow } from "naturaldisaster/Controls";
import { DisasterSnapshot } from "naturaldisaster/types";
import { formatFramesAsSeconds, formatInteger, formatPercent } from "naturaldisaster/format";
import styles from "naturaldisaster/styles.css";

/**
 * 随机页：随机开关 + 频率 + 全部节流参数。
 *
 * 节流为什么这么复杂（都是真实约束）：
 *   1. **游戏自己也会随机生成灾害**（`WeatherHazardSystem` 按气候掷骰）。
 *      检测到游戏已有灾害在生效时，本模组**跳过**随机掷骰，避免把城市打成灾荒；
 *   2. 玩家可以手动连点 ⇒ 手动触发有冷却 + 每日手动上限；
 *   3. 同一天既随机又手动 ⇒ 三层上限（总 / 手动 / 随机）+ 随机最小间隔。
 */
export const RandomTab = ({ snapshot }: { snapshot: DisasterSnapshot }) => {
  const settings = snapshot.settings;
  if (!settings) {
    return null;
  }

  const chance = settings.chancePercentPerDay;
  const randomOn = settings.mode === "random";

  return (
    <>
      <Section title="随机发生" extra={randomOn ? "已开启" : "已关闭（默认）"}>
        <ToggleRow
          label="随机模式"
          hint="开启后灾害会按频率自动发生；关闭时只有玩家手动触发。默认关闭，最不影响既有城市节奏。"
          value={randomOn}
          onLabel="开启"
          offLabel="关闭"
          onChange={(next) => setRandomEnabled(next)}
        />

        <Stepper
          label="随机频率"
          hint="每个游戏日掷一次骰子的命中概率。掷骰由存档内的固定种子驱动，读档不会刷新结果。"
          valueText={formatPercent(chance, 0) + " / 游戏日"}
          presets={[
            { label: "2%", value: 2 },
            { label: "5%", value: 5 },
            { label: "12%", value: 12 },
            { label: "25%", value: 25 },
            { label: "50%", value: 50 },
          ]}
          activeValue={chance}
          onStep={(delta) =>
            setChance(Math.max(0, Math.min(100, Math.round(chance) + delta * 1)))
          }
          onSet={(value) => setChance(value)}
        />

        <Stepper
          label="两次触发的最小间隔"
          hint="避免连续打击；只约束随机触发的间隔。"
          valueText={formatInteger(settings.randomMinIntervalDays) + " 游戏日"}
          presets={[
            { label: "0 天", value: 0 },
            { label: "1 天", value: 1 },
            { label: "2 天", value: 2 },
            { label: "5 天", value: 5 },
            { label: "10 天", value: 10 },
          ]}
          activeValue={settings.randomMinIntervalDays}
          onStep={(delta) =>
            setMinInterval(Math.max(0, Math.min(30, settings.randomMinIntervalDays + delta)))
          }
          onSet={(value) => setMinInterval(value)}
        />
      </Section>

      <Section title="节流与上限">
        <Stepper
          label="每日总上限"
          hint="手动 + 随机合计。0 表示完全不触发。"
          valueText={formatInteger(settings.dailyLimit) + " 次 / 天"}
          presets={[
            { label: "1", value: 1 },
            { label: "3", value: 3 },
            { label: "5", value: 5 },
            { label: "10", value: 10 },
          ]}
          activeValue={settings.dailyLimit}
          onStep={(delta) =>
            setDailyLimit(Math.max(0, Math.min(20, settings.dailyLimit + delta)))
          }
          onSet={(value) => setDailyLimit(value)}
        />

        <Stepper
          label="每日手动上限"
          hint="每个游戏日玩家最多手动触发几次。"
          valueText={formatInteger(settings.manualDailyLimit) + " 次 / 天"}
          presets={[
            { label: "1", value: 1 },
            { label: "2", value: 2 },
            { label: "5", value: 5 },
          ]}
          activeValue={settings.manualDailyLimit}
          onStep={(delta) =>
            setManualDailyLimit(Math.max(0, Math.min(20, settings.manualDailyLimit + delta)))
          }
          onSet={(value) => setManualDailyLimit(value)}
        />

        <Stepper
          label="每日随机上限"
          hint="每个游戏日随机调度最多触发几次。"
          valueText={formatInteger(settings.randomDailyLimit) + " 次 / 天"}
          presets={[
            { label: "1", value: 1 },
            { label: "2", value: 2 },
            { label: "3", value: 3 },
          ]}
          activeValue={settings.randomDailyLimit}
          onStep={(delta) =>
            setRandomDailyLimit(Math.max(0, Math.min(20, settings.randomDailyLimit + delta)))
          }
          onSet={(value) => setRandomDailyLimit(value)}
        />

        <Stepper
          label="手动触发冷却"
          hint="两次手动点击之间的最短间隔，防止连点刷屏。"
          valueText={formatFramesAsSeconds(settings.manualCooldownFrames)}
          presets={[
            { label: "0 秒", value: 0 },
            { label: "5 秒", value: 5 },
            { label: "15 秒", value: 15 },
            { label: "60 秒", value: 60 },
          ]}
          activeValue={Math.round(settings.manualCooldownFrames / 60)}
          onStep={(delta) =>
            setCooldownSeconds(
              Math.max(
                0,
                Math.min(60, Math.round(settings.manualCooldownFrames / 60) + delta),
              ),
            )
          }
          onSet={(value) => setCooldownSeconds(value)}
        />
      </Section>

      <Section title="当前调度状态">
        <KeyValue
          name="今日触发"
          value={
            formatInteger(snapshot.triggersToday) +
            " 次（手动 " +
            formatInteger(snapshot.manualToday) +
            " / 随机 " +
            formatInteger(snapshot.randomToday) +
            "）"
          }
        />
        <KeyValue
          name="随机冷却"
          value={
            snapshot.cooldownDaysRemaining > 0
              ? "还需 " + snapshot.cooldownDaysRemaining + " 游戏日"
              : "无冷却"
          }
        />
        <KeyValue
          name="游戏自身灾害"
          value={
            snapshot.activeGameDisasters > 0
              ? formatInteger(snapshot.activeGameDisasters) +
                " 场生效中（随机掷骰已跳过，避免叠加）"
              : "无（随机掷骰可正常进行）"
          }
        />
        <KeyValue name="活动明细" value={snapshot.gameActivityText ? snapshot.gameActivityText : "—"} />
        <div className={styles.rowHint}>
          说明：游戏自己也会按气候随机生成灾害。检测到游戏已有灾害在生效时，
          本模组会跳过随机掷骰；手动触发不受此限制（但仍受每日上限与冷却约束）。
        </div>
      </Section>

      <Section title="随机池" extra="真实优先，模拟兜底">
        <KeyValue
          name="可触发灾害"
          value={
            (snapshot.kinds || []).filter((kind) => kind.available).length +
            " / " +
            (snapshot.kinds || []).length
          }
        />
        <ChoiceRow<string>
          label="模式"
          hint="随机模式与手动模式共用同一份灾害目录。"
          value={snapshot.mode}
          options={[
            { value: "manual", label: "仅手动" },
            { value: "random", label: "随机 + 手动" },
          ]}
          onChange={(next) => setRandomEnabled(next === "random")}
        />
      </Section>
    </>
  );
};
