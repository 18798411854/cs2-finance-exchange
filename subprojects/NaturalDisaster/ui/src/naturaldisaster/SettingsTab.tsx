import {
  rescanPrefabs,
  resetSettings,
  setAllowDestruction,
  setAllowRealWeather,
  setEnabled,
  setOverrideMapSetting,
  setPushMarketShock,
} from "naturaldisaster/bindings";
import { Badge, KeyValue, MiniButton, Section, ToggleRow } from "naturaldisaster/Controls";
import { DisasterSnapshot } from "naturaldisaster/types";
import { formatInteger } from "naturaldisaster/format";
import styles from "naturaldisaster/styles.css";

/**
 * 设置页：七项行为开关 + prefab 探测结论 + 桥接状态。
 *
 * 所有开关写的都是 `Setting.Current` 的**同一份字段**（与游戏设置页共用一个对象），
 * 因此结构上不可能出现"面板值与设置页不一致"。
 */
export const SettingsTab = ({ snapshot }: { snapshot: DisasterSnapshot }) => {
  const settings = snapshot.settings;
  if (!settings) {
    return null;
  }

  return (
    <>
      <Section title="开关">
        <ToggleRow
          label="启用自然灾害"
          hint="总开关。关闭后所有灾害（含手动触发）都不会发生。"
          value={settings.enabled}
          onLabel="开启"
          offLabel="关闭"
          onChange={(next) => setEnabled(next)}
        />

        <ToggleRow
          label="允许摧毁建筑"
          hint="打开后灾害会真的摧毁建筑（走游戏自己的摧毁事件管线，废墟/电网/水网簿记全部由游戏处理）。关闭后模拟灾害不再摧毁任何建筑；真实灾害仍按游戏自身逻辑演进。"
          value={settings.allowDestruction}
          onLabel="允许"
          offLabel="禁止"
          onChange={(next) => setAllowDestruction(next)}
        />

        <ToggleRow
          label="允许真实气象灾害"
          hint="允许触发游戏自带的气象现象 prefab（龙卷风 / 冰雹暴 / 雷暴雷击）。关闭后只保留火灾与模拟地质灾害。"
          value={settings.allowRealWeather}
          onLabel="允许"
          offLabel="禁止"
          onChange={(next) => setAllowRealWeather(next)}
        />

        <ToggleRow
          label="把灾害推送给金融市场"
          hint="灾害发生后向主模组下发一次市场冲击：优先用自定义事件按「灾害 × 严重度 × 受灾行业」精确打击；探测不到该入口时自动退化到主模组的事件目录。"
          value={settings.pushMarketShock}
          onLabel="推送"
          offLabel="不推送"
          onChange={(next) => setPushMarketShock(next)}
        />

        <ToggleRow
          label="即使地图禁用灾害也允许手动触发"
          hint="默认尊重地图创建时的「自然灾害」设置。打开后玩家仍可手动触发，面板会显示「覆盖地图设置」提示。随机模式始终尊重地图设置。"
          value={settings.overrideMapSetting}
          onLabel="允许覆盖"
          offLabel="尊重地图"
          onChange={(next) => setOverrideMapSetting(next)}
        />
      </Section>

      <Section
        title="游戏内灾害探测"
        extra={
          snapshot.prefabScannedTotal > 0
            ? "候选 " +
              formatInteger(snapshot.prefabScannedTotal) +
              " · 归类 " +
              formatInteger(snapshot.prefabMatchedTotal)
            : "尚未探测"
        }
      >
        <div className={styles.kindMeta}>
          {snapshot.prefabScanText
            ? snapshot.prefabScanText
            : "进入城市后会自动扫描游戏内的灾害 prefab。"}
        </div>
        <div className={styles.kindActions}>
          <MiniButton label="重新探测 prefab" onClick={() => rescanPrefabs()} />
          <MiniButton label="恢复默认设置" muted onClick={() => resetSettings()} />
        </div>
        <div className={styles.rowHint}>
          说明：灾害 prefab 属于美术资产（在资源包里），所以只能运行时枚举。
          换版本或装 DLC 后点「重新探测」即可看到新增/缺失的灾害；未探测到的真实灾害会显示原因并隐藏触发按钮。
        </div>
      </Section>

      <Section title="金融市场桥接">
        <KeyValue
          name="主模组"
          value={
            snapshot.bridgeReady
              ? "已连接（天际线金融交易所）"
              : "未连接（未安装或尚未加载；不影响灾害本身）"
          }
        />
        <KeyValue
          name="自定义事件入口"
          value={
            snapshot.bridgeCustomApiReady
              ? "可用：按严重度精确下发（板块 Industry / Commerce / Services / Finance）"
              : "不可用：市场冲击会退化为目录事件（幅度由目录固定）"
          }
        />
        <KeyValue
          name="行业板块维度"
          value={snapshot.bridgeSectorReady ? "可用" : "不可用（退化为全市场）"}
        />
        <KeyValue
          name="目录镜像"
          value={
            snapshot.bridgeCatalogFromBridge
              ? "来自主模组真实目录（revision " +
                formatInteger(snapshot.bridgeCatalogRevision) +
                "）"
              : "使用内置镜像（主模组未连接）"
          }
        />
        <KeyValue
          name="目录降级用标的"
          value={
            snapshot.bridgeAssetTargetId
              ? snapshot.bridgeAssetTargetId +
                (snapshot.bridgeAssetSymbol ? "（" + snapshot.bridgeAssetSymbol + "）" : "")
              : "—（自定义入口可用时不需要）"
          }
        />
        <div className={styles.rowHint}>
          降级链：① 主模组提供自定义事件入口 ⇒ 一条精确冲击（灾害 × 严重度 × 受灾板块）；
          ② 否则 ⇒ 按严重度挑 1~2 个目录事件，幅度/时长取自目录本身；
          ③ 都没有 ⇒ 本次不下发市场冲击。探测到入口但返回 false 时视为「本次冲击无效」，
          不会退化成别的行为（避免同一场灾害被计两次冲击）。
        </div>
      </Section>

      <Section title="统计">
        <KeyValue name="累计触发" value={formatInteger(snapshot.triggersTotal) + " 次"} />
        <KeyValue
          name="累计摧毁（回填观测）"
          value={formatInteger(snapshot.destroyedTotal) + " 处"}
        />
        <KeyValue name="累计市场冲击" value={formatInteger(snapshot.marketShocksTotal) + " 次"} />
        <KeyValue
          name="地图设置"
          value={
            snapshot.mapAllowsDisasters
              ? "本地图允许自然灾害"
              : "本地图创建时关闭了自然灾害"
          }
        />
        <div className={styles.kindActions}>
          <Badge
            text={snapshot.effectiveAllowed ? "当前可触发" : "当前不可触发"}
            tone={snapshot.effectiveAllowed ? "good" : "bad"}
          />
          {snapshot.overridingMapSetting ? (
            <Badge text="正在覆盖地图设置" tone="warn" />
          ) : null}
        </div>
      </Section>
    </>
  );
};
