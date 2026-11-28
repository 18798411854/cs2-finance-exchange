using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using ExchangeExtension.Domain;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace ExchangeExtension
{
    /// <summary>
    /// 子项目入口。加载顺序：设置 → 语言包 → 领域层初始化 → 注册系统。
    /// </summary>
    public sealed class Mod : IMod
    {
        public static readonly ILog log = LogManager
            .GetLogger("ExchangeExtension.Mod")
            .SetShowsErrorsInUI(false);

        private Setting m_Setting;

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info("Loading Exchange Extension");

            // 领域层通过可插拔的日志出口输出诊断，便于核对游戏侧统计项的量纲。
            ModDiagnostics.Sink = message => log.Info(message);

            m_Setting = new Setting(this);
            m_Setting.RegisterInOptionsUI();

            GameManager.instance.localizationManager.AddSource("zh-HANS", new LocaleZH(m_Setting));
            GameManager.instance.localizationManager.AddSource("zh-Hant", new LocaleZH(m_Setting));
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(m_Setting));

            AssetDatabase.global.LoadSettings("ExchangeExtension", m_Setting, new Setting(this));
            Setting.Current = m_Setting;

            ExtensionStore.Reset("New City");

            updateSystem.UpdateAt<ExtensionRuntimeSystem>(SystemUpdatePhase.GameSimulation);
            updateSystem.UpdateAt<ExtensionUISystem>(SystemUpdatePhase.UIUpdate);
        }

        public void OnDispose()
        {
            log.Info("Disposing Exchange Extension");

            if (m_Setting != null)
            {
                m_Setting.UnregisterInOptionsUI();
                m_Setting = null;
                Setting.Current = null;
            }
        }
    }
}
