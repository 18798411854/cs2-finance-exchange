using Colossal.Logging;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Modding;
using Game.SceneFlow;
using ExchangeBuilding.Domain;

namespace ExchangeBuilding
{
    /// <summary>
    /// 只读探针入口。
    ///
    /// **这不是产品模组**：它只做一件事 —— 在游戏里把"运行时复制一座建筑 prefab 并注册"
    /// 这条路走一遍，把结果写进日志，供可行性验证使用。
    ///
    /// 安全边界（硬约束）：
    ///   * **只探测、不放置** —— 绝不创建任何建筑实体，因而不往存档里写建筑；
    ///   * 不修改任何已有 prefab、不碰玩家的城市；
    ///   * 只新增 **1 个** prefab（会话内存在，不放置就没有建筑引用它）。
    /// </summary>
    public sealed class Mod : IMod
    {
        public static readonly ILog log = LogManager
            .GetLogger("ExchangeBuilding.Mod")
            .SetShowsErrorsInUI(false);

        private Setting m_Setting;

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info("Loading Exchange Building PROBE (read-only, nothing is placed)");

            ModDiagnostics.Sink = message => log.Info(message);

            m_Setting = new Setting(this);
            m_Setting.RegisterInOptionsUI();

            GameManager.instance.localizationManager.AddSource("zh-HANS", new LocaleZH(m_Setting));
            GameManager.instance.localizationManager.AddSource("zh-Hant", new LocaleZH(m_Setting));
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(m_Setting));

            AssetDatabase.global.LoadSettings("ExchangeBuilding", m_Setting, new Setting(this));
            Setting.Current = m_Setting;

            // 产品主流程（建 prefab、每城一个、等级与两条效果）。
            updateSystem.UpdateAt<ExchangeBuildingRuntimeSystem>(SystemUpdatePhase.GameSimulation);
            // 面板用的只读快照 + rescan 触发器（界面由别处实现）。
            updateSystem.UpdateAt<BuildingUISystem>(SystemUpdatePhase.UIUpdate);
            // 只读探针（默认关闭，仅在拼装/诊断时按设置启用）。
            updateSystem.UpdateAt<BuildingPrefabProbeSystem>(SystemUpdatePhase.GameSimulation);
        }

        public void OnDispose()
        {
            log.Info("Disposing Exchange Building PROBE");

            if (m_Setting != null)
            {
                m_Setting.UnregisterInOptionsUI();
                m_Setting = null;
                Setting.Current = null;
            }
        }
    }
}
