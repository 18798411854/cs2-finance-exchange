using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using FinanceExchange.Domain;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace FinanceExchange
{
    public sealed class Mod : IMod
    {
        public static readonly ILog log = LogManager
            .GetLogger("FinanceExchange.Mod")
            .SetShowsErrorsInUI(false);

        private Setting m_Setting;
        private FinanceExchange.NaturalDisaster.Setting m_DisasterSetting;
        private FinanceExchange.ExchangeExtension.Setting m_ExtensionSetting;

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info("Loading Skyline Finance Exchange");

            // 领域层通过可插拔的日志出口输出诊断信息，便于核对 CS2 统计项量纲。
            ModDiagnostics.Sink = message => log.Info(message);

            m_Setting = new Setting(this);
            m_Setting.RegisterInOptionsUI();

            GameManager.instance.localizationManager.AddSource("zh-HANS", new LocaleZH(m_Setting));
            GameManager.instance.localizationManager.AddSource("zh-Hant", new LocaleZH(m_Setting));
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(m_Setting));

            AssetDatabase.global.LoadSettings("FinanceExchange", m_Setting, new Setting(this));
            Setting.Current = m_Setting;
            ExchangeStore.Initialize("New City", 0d);

            // Contract 26 v1.0 (merge P2b/P3e): 子模组的「设置页 + 语言包 + 领域层初值」
            // 原本写在各自的 Mod.OnLoad 里，合并后没人接手 —— 不补这一段，
            // 子模组的 Setting.Current 恒为 null（Options 里看不到设置页、设置也不持久化）。
            m_DisasterSetting = new FinanceExchange.NaturalDisaster.Setting(this);
            m_DisasterSetting.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("zh-HANS", new FinanceExchange.NaturalDisaster.LocaleZH(m_DisasterSetting));
            GameManager.instance.localizationManager.AddSource("zh-Hant", new FinanceExchange.NaturalDisaster.LocaleZH(m_DisasterSetting));
            GameManager.instance.localizationManager.AddSource("en-US", new FinanceExchange.NaturalDisaster.LocaleEN(m_DisasterSetting));
            AssetDatabase.global.LoadSettings("NaturalDisaster", m_DisasterSetting, new FinanceExchange.NaturalDisaster.Setting(this));
            // 注意顺序：Setting 的构造函数会把 Current 指向新实例，
            // 因此必须在 LoadSettings(..., new Setting(this)) 之后再把 Current 指回已加载的那一份。
            FinanceExchange.NaturalDisaster.Setting.Current = m_DisasterSetting;
            // 与独立版一致：领域层先给一个空状态；真正的存档由运行时系统识别出城市后载入。
            FinanceExchange.NaturalDisaster.Domain.DisasterStore.Reset("New City");

            m_ExtensionSetting = new FinanceExchange.ExchangeExtension.Setting(this);
            m_ExtensionSetting.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("zh-HANS", new FinanceExchange.ExchangeExtension.LocaleZH(m_ExtensionSetting));
            GameManager.instance.localizationManager.AddSource("zh-Hant", new FinanceExchange.ExchangeExtension.LocaleZH(m_ExtensionSetting));
            GameManager.instance.localizationManager.AddSource("en-US", new FinanceExchange.ExchangeExtension.LocaleEN(m_ExtensionSetting));
            AssetDatabase.global.LoadSettings("ExchangeExtension", m_ExtensionSetting, new FinanceExchange.ExchangeExtension.Setting(this));
            FinanceExchange.ExchangeExtension.Setting.Current = m_ExtensionSetting;
            // 与独立版一致：领域层给一个空状态；首次进入城市时运行时系统会自己 Reset。
            FinanceExchange.ExchangeExtension.Domain.ExtensionStore.Reset("New City");

            updateSystem.UpdateAt<FinanceExchangeRuntimeSystem>(SystemUpdatePhase.GameSimulation);
            updateSystem.UpdateAt<FinanceExchangeUISystem>(SystemUpdatePhase.UIUpdate);

            // Contract 25 v1.0 (merge P1b): CitizenFinance systems now live in this assembly.
            updateSystem.UpdateAt<FinanceExchange.CitizenFinance.CitizenFinanceRuntimeSystem>(SystemUpdatePhase.GameSimulation);
            updateSystem.UpdateAt<FinanceExchange.CitizenFinance.CitizenFinanceUISystem>(SystemUpdatePhase.UIUpdate);

            // Contract 26 v1.0 (merge P2b): NaturalDisaster systems now live in this assembly.
            updateSystem.UpdateAt<FinanceExchange.NaturalDisaster.DisasterRuntimeSystem>(SystemUpdatePhase.GameSimulation);
            updateSystem.UpdateAt<FinanceExchange.NaturalDisaster.DisasterUISystem>(SystemUpdatePhase.UIUpdate);

            // ⚠️ 这里**不能**再注册 FinanceExchange.ExchangeExtension.* 的那两个系统。
            //
            // 事故（玩家截图：「风险警示与退市」区只显示"需要主模组（FinanceExchange）"）：
            //   · FinanceExchange.Mod.csproj 是 <Compile Include="src\**\*.cs" />，其中
            //     src\ExchangeExtension\** 是 10-25 的一份**旧副本**（没有 risk 桥接、没有 risk 节点）；
            //   · 独立模组 ExchangeExtension 自己也注册 ExtensionRuntimeSystem / ExtensionUISystem；
            //   · 两套系统绑定同一个 binding（group "ExchangeExtension" / name "snapshot"），
            //     旧副本赢 ⇒ 界面收到的是**没有 risk 节点**的旧 payload ⇒ 前端
            //     `snapshot.risk?.bridgeReady === true` 判成 false ⇒ 显示"需要主模组"。
            //   证据：UI.log 里 24 条 `[ExchangeExtension] snapshot revision=… keys=…` 的键集唯一、
            //   没有 risk，且键序与 src\ExchangeExtension\UI\ExtensionSnapshotWriter.cs 逐字一致。
            //
            // 恢复条件：只有当独立 ExchangeExtension 模组**不再发布**（其 UI 面板合并进主模组）时，
            // 才可以把这两行加回来 —— 但那时必须先让 src\ExchangeExtension\** 与
            // subprojects\ExchangeExtension\src\** 完全同步（单一口径），否则同样的影子副本问题会重演。
            // updateSystem.UpdateAt<FinanceExchange.ExchangeExtension.ExtensionRuntimeSystem>(SystemUpdatePhase.GameSimulation);
            // updateSystem.UpdateAt<FinanceExchange.ExchangeExtension.ExtensionUISystem>(SystemUpdatePhase.UIUpdate);
        }

        public void OnDispose()
        {
            log.Info("Disposing Skyline Finance Exchange");

            if (m_ExtensionSetting != null)
            {
                m_ExtensionSetting.UnregisterInOptionsUI();
                m_ExtensionSetting = null;
                FinanceExchange.ExchangeExtension.Setting.Current = null;
            }

            if (m_DisasterSetting != null)
            {
                m_DisasterSetting.UnregisterInOptionsUI();
                m_DisasterSetting = null;
                FinanceExchange.NaturalDisaster.Setting.Current = null;
            }

            if (m_Setting != null)
            {
                m_Setting.UnregisterInOptionsUI();
                m_Setting = null;
                Setting.Current = null;
            }
        }
    }
}
