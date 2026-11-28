using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
using NaturalDisaster.Domain;

namespace NaturalDisaster
{
    /// <summary>
    /// 模组入口。加载顺序：设置 → 语言包 → 领域层初始化 → 注册系统。
    ///
    /// 本模组**独立可用**：不声明对主模组的依赖（mod.json 里没有 dependencies）。
    /// 与主模组的市场联动纯走反射桥接，主模组缺失时只降级成"未连接"，不会崩溃。
    /// </summary>
    public sealed class Mod : IMod
    {
        public static readonly ILog log = LogManager
            .GetLogger("NaturalDisaster.Mod")
            .SetShowsErrorsInUI(false);

        private Setting m_Setting;

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info("Loading Natural Disaster");

            // 领域层通过可插拔的日志出口输出诊断。
            ModDiagnostics.Sink = message => log.Info(message);

            m_Setting = new Setting(this);
            m_Setting.RegisterInOptionsUI();

            GameManager.instance.localizationManager.AddSource("zh-HANS", new LocaleZH(m_Setting));
            GameManager.instance.localizationManager.AddSource("zh-Hant", new LocaleZH(m_Setting));
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(m_Setting));

            AssetDatabase.global.LoadSettings("NaturalDisaster", m_Setting, new Setting(this));
            Setting.Current = m_Setting;

            // 领域层先给一个空状态；真正的存档在运行时系统识别出城市后载入。
            DisasterStore.Reset("New City");

            updateSystem.UpdateAt<DisasterRuntimeSystem>(SystemUpdatePhase.GameSimulation);
            updateSystem.UpdateAt<DisasterUISystem>(SystemUpdatePhase.UIUpdate);
        }

        public void OnDispose()
        {
            log.Info("Disposing Natural Disaster");

            if (m_Setting != null)
            {
                m_Setting.UnregisterInOptionsUI();
                m_Setting = null;
                Setting.Current = null;
            }
        }
    }
}
