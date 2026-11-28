using System;
using System.Collections.Generic;

namespace ExchangeExtension.Domain
{
    /// <summary>
    /// 子项目的领域状态：**纯数据 + [Serializable]，不依赖 Unity 与游戏程序集**。
    ///
    /// 放在 Domain 下有两个好处：
    ///   1. 可以直接被 tests\run-domain-tests.cmd 编译并单测（不加载游戏即可验证逻辑）；
    ///   2. 落盘时交给 Newtonsoft.Json（见 ExtensionPersistence），
    ///      避开 JsonUtility 不序列化 List&lt;T&gt; 的坑。
    ///
    /// 需求落地时，把这里的字段替换成真正的状态即可。
    /// </summary>
    [Serializable]
    public sealed class ExtensionState
    {
        /// <summary>状态版本号，供界面判断是否需要刷新。</summary>
        public int Revision;

        /// <summary>最近一次处理的游戏日。</summary>
        public int DayIndex;

        /// <summary>最近一次处理的行情 tick。</summary>
        public int TickIndex;

        /// <summary>城市名（存档按城市分文件）。</summary>
        public string CityName;

        /// <summary>监管面板是否处于**小窗口**模式（契约 §十六 v2.1）：进存档，重进保持。</summary>
        public bool PanelCompactMode;

        /// <summary>示例：被平滑处理后的累积值。</summary>
        public double Value;

        /// <summary>示例：本 tick 的输入增量。</summary>
        public double LastDelta;

        /// <summary>示例：累计处理次数。</summary>
        public int SampleCount;

        /// <summary>
        /// 金融监管子系统的全部状态（监管参数 / 政策 / 通胀 / 上市）。
        /// 与上面的骨架字段放在同一个对象里落盘，保证 ExportState / ImportState 一次往返完整。
        /// </summary>
        public RegulationState Regulation;

        public ExtensionState()
        {
            CityName = "New City";
            Regulation = new RegulationState();
        }

        public ExtensionState Clone()
        {
            ExtensionState copy = (ExtensionState)MemberwiseClone();
            copy.Regulation = Regulation == null ? new RegulationState() : Regulation.Clone();
            return copy;
        }
    }

    /// <summary>
    /// 推送给界面的快照。与 <see cref="ExtensionState"/> 分开，
    /// 这样界面只依赖一个稳定的只读视图，内部状态可以随意重构。
    /// </summary>
    [Serializable]
    public sealed class ExtensionSnapshot
    {
        public int Revision;
        public string CityName;

        /// <summary>监管面板是否处于**小窗口**模式（契约 §十六 v2.1）：进存档，重进保持。</summary>
        public bool PanelCompact;
        public double Value;
        public double LastDelta;
        public int SampleCount;
        public bool Enabled;
        public bool BridgeReady;
        public double SourceIndexValue;
        public double SourceIndexChangePercent;
        public string StatusMessage;

        // =====================================================================
        // 以下为 REGULATION-CONTRACT.md §2 冻结契约的字段（**逐字**，全小写）。
        // 与上面的骨架字段共用一个 `ExchangeExtension/snapshot` 绑定，
        // 由 ExtensionSnapshotWriter 一并写出。
        // =====================================================================

        public InflationView inflation;
        public RegulatorView regulator;
        public List<PolicyView> policies;
        public ListingsView listings;
        public LawView law;

        /// <summary>风险警示与退市（只读镜像自主模组；本子项目不落盘）。</summary>
        public RiskWarningView risk;

        /// <summary>
        /// 股价异动（已异动名单，顶层键 `abnormal`；只读镜像自主模组快照的 `Abnormal` 面板）。
        /// 形状完全按 docs\ABNORMAL-TAB-CONTRACT.md —— 界面早就照它写好了，缺的只是数据。
        /// </summary>
        public AbnormalView abnormal;

        /// <summary>
        /// 异动预告（顶层键 `abnormalForecast`）：再涨/再跌多少个百分点触发异动。
        /// 数据来自主模组快照 `assets[]` 的 5 个**已有**预告字段，不新增主模组键。
        /// </summary>
        public AbnormalForecastView abnormalForecast;

        public ExtensionSnapshot()
        {
            CityName = string.Empty;
            StatusMessage = string.Empty;
            inflation = new InflationView();
            regulator = new RegulatorView();
            policies = new List<PolicyView>();
            listings = new ListingsView();
            law = new LawView();
            risk = new RiskWarningView();
            abnormal = new AbnormalView();
            abnormalForecast = new AbnormalForecastView();
        }
    }
}
