using System;
using System.Collections.Generic;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// 政策的松紧方向。界面据此给政策上色。
    /// 字符串常量与契约 §2 的 `direction` 逐字一致（loose / tight / neutral）。
    /// </summary>
    public static class PolicyDirection
    {
        public const string Loose = "loose";
        public const string Tight = "tight";
        public const string Neutral = "neutral";

        /// <summary>把任意输入规范化成三者之一，未知输入按 neutral 处理。</summary>
        public static string Normalize(string direction)
        {
            if (string.Equals(direction, Loose, StringComparison.Ordinal))
            {
                return Loose;
            }

            if (string.Equals(direction, Tight, StringComparison.Ordinal))
            {
                return Tight;
            }

            return Neutral;
        }
    }

    /// <summary>
    /// 一项政策对**监管参数**与**市场/通胀**的作用。
    ///
    /// 全部字段都是**乘数或增量**，缺省值必须是"无效果"：
    ///   * 乘数类：1.0 表示不变；
    ///   * 增量类：0.0 表示不变。
    /// 领域层按此约定逐项叠加，因此新增政策不需要改引擎。
    /// </summary>
    [Serializable]
    public sealed class PolicyEffect
    {
        /// <summary>涨跌停幅度乘数。</summary>
        public double PriceLimitMultiplier;

        /// <summary>印花税乘数（与 <see cref="StampDutyDelta"/> 同时给出时先乘后加）。</summary>
        public double StampDutyMultiplier;

        /// <summary>印花税绝对增量（百分点）。</summary>
        public double StampDutyDelta;

        /// <summary>杠杆上限乘数。</summary>
        public double LeverageCapMultiplier;

        /// <summary>杠杆上限绝对增量。</summary>
        public double LeverageCapDelta;

        /// <summary>熔断阈值乘数（&gt;1 更容易熔断）。</summary>
        public double CircuitBreakerMultiplier;

        /// <summary>是否暂停 IPO（true 表示关闸，false 表示开闸；null 语义用 UpsetIpo 表达）。</summary>
        public bool PauseIpo;

        /// <summary>是否恢复 IPO；与 <see cref="PauseIpo"/> 同时为 true 时以"后发布者优先"。</summary>
        public bool ResumeIpo;

        /// <summary>指数托底强度（0..1，供行情引擎与界面展示）。</summary>
        public double IndexSupport;

        /// <summary>附加波动率（正数表示波动放大）。</summary>
        public double VolatilityDelta;

        /// <summary>每个 tick 固定的资金回笼（平准基金回吐等）。</summary>
        public double DrainPerTick;

        /// <summary>大额申报限制（0..1，1 表示不限制）。</summary>
        public double LargeOrderLimit;

        /// <summary>异常交易警示倍率（&gt;1 表示更容易触发警示）。</summary>
        public double AlertMultiplier;

        public PolicyEffect()
        {
            PriceLimitMultiplier = 1d;
            StampDutyMultiplier = 1d;
            LeverageCapMultiplier = 1d;
            CircuitBreakerMultiplier = 1d;
            LargeOrderLimit = 1d;
            AlertMultiplier = 1d;
        }

        public PolicyEffect Clone()
        {
            return (PolicyEffect)MemberwiseClone();
        }
    }

    /// <summary>
    /// 政策目录里的一项（**静态定义**，不含运行时状态）。
    /// 契约 §4 的 12 项政策由 <see cref="PolicyCatalog"/> 提供。
    /// </summary>
    [Serializable]
    public sealed class PolicyDefinition
    {
        public string Id;
        public string NameZh;
        public string NameEn;
        public string SummaryZh;
        public string SummaryEn;
        public string Direction;
        public int DurationDays;
        public int CooldownDays;
        public PolicyEffect Effect;

        public PolicyDefinition()
        {
            Id = string.Empty;
            NameZh = string.Empty;
            NameEn = string.Empty;
            SummaryZh = string.Empty;
            SummaryEn = string.Empty;
            Direction = PolicyDirection.Neutral;
            Effect = new PolicyEffect();
        }

        /// <summary>按语言取显示名（未知语言回退中文）。</summary>
        public string Name(string language)
        {
            return string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? NameEn : NameZh;
        }

        /// <summary>按语言取摘要。</summary>
        public string Summary(string language)
        {
            return string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? SummaryEn : SummaryZh;
        }

        public PolicyDefinition Clone()
        {
            PolicyDefinition copy = (PolicyDefinition)MemberwiseClone();
            copy.Effect = Effect == null ? new PolicyEffect() : Effect.Clone();
            return copy;
        }
    }

    /// <summary>一项**正在生效**的政策（运行时状态）。</summary>
    [Serializable]
    public sealed class ActivePolicy
    {
        public string Id;
        public int IssuedDay;

        /// <summary>剩余天数；每过一个游戏日减 1，减到 0 即失效并回滚效果。</summary>
        public int RemainingDays;

        /// <summary>本政策发布时的完整持续天数（界面显示进度用）。</summary>
        public int TotalDays;

        /// <summary>发布后到该游戏日为止不再自动重复发布（冷却）。</summary>
        public int CooldownUntilDay;

        /// <summary>发布来源："manual"（玩家）或 "auto"（监管自动）。</summary>
        public string Source;

        public ActivePolicy()
        {
            Id = string.Empty;
            Source = "manual";
        }

        public ActivePolicy Clone()
        {
            return (ActivePolicy)MemberwiseClone();
        }
    }

    /// <summary>一项政策的冷却结束日（政策到期后仍然保留，因此必须独立于生效清单）。</summary>
    [Serializable]
    public sealed class PolicyCooldown
    {
        public string Id;
        public int UntilDay;

        public PolicyCooldown()
        {
            Id = string.Empty;
        }

        public PolicyCooldown Clone()
        {
            return (PolicyCooldown)MemberwiseClone();
        }
    }

    /// <summary>一条停牌记录（含原因与游戏日）。</summary>
    [Serializable]
    public sealed class SuspendedAssetEntry
    {
        public string AssetId;
        public string Symbol;
        public string Reason;
        public int DayIndex;

        public SuspendedAssetEntry()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Reason = string.Empty;
        }

        public SuspendedAssetEntry Clone()
        {
            return (SuspendedAssetEntry)MemberwiseClone();
        }
    }

    /// <summary>
    /// 全部监管运行状态。**纯数据 + [Serializable]**，因此可以被
    /// Newtonsoft.Json 完整落盘（List&lt;T&gt; 不会被静默跳过）。
    /// </summary>
    [Serializable]
    public sealed class RegulationState
    {
        /// <summary>默认涨跌停幅度（%，主板 ±10）。</summary>
        public const double kDefaultPriceLimitPercent = 10d;

        /// <summary>默认印花税率（%，双向收取）。</summary>
        public const double kDefaultStampDutyPercent = 0.05d;

        /// <summary>默认杠杆上限。</summary>
        public const double kDefaultLeverageCap = 20d;

        /// <summary>默认熔断阈值（大盘指数当日跌幅的绝对值，%）。</summary>
        public const double kDefaultCircuitBreakerThreshold = 5d;

        /// <summary>熔断持续的游戏日数（用游戏日模拟分钟档）。</summary>
        public const int kCircuitBreakerDays = 1;

        /// <summary>涨跌停幅度（%）。</summary>
        public double PriceLimitPercent;

        /// <summary>印花税（%）。</summary>
        public double StampDutyPercent;

        /// <summary>杠杆上限。</summary>
        public double LeverageCap;

        /// <summary>熔断阈值（跌幅 %）。</summary>
        public double CircuitBreakerThreshold;

        /// <summary>是否处于熔断状态。</summary>
        public bool CircuitBroken;

        /// <summary>熔断解除的游戏日；未熔断为 -1。</summary>
        public int CircuitBrokenUntilDay;

        /// <summary>手动停牌清单。</summary>
        public List<SuspendedAssetEntry> SuspendedAssets;

        /// <summary>监管决定的停牌清单（与手动分开，避免重复）。</summary>
        public List<SuspendedAssetEntry> AutoSuspendedAssets;

        /// <summary>正在生效的政策。</summary>
        public List<ActivePolicy> ActivePolicies;

        /// <summary>
        /// 政策冷却表（**独立于生效清单**）。
        /// 政策到期后条目会从 <see cref="ActivePolicies"/> 移除，
        /// 但冷却必须继续生效，否则玩家可以立刻重复发布同一项政策。
        /// </summary>
        public List<PolicyCooldown> PolicyCooldowns;

        /// <summary>累计税收回笼（从主模组 RegulatorCollectedTotal 采样）。</summary>
        public double CollectedTotal;

        /// <summary>上一次采样到的 RegulatorCollectedTotal（用于取增量）。</summary>
        public double CollectedSampled;

        /// <summary>异常交易警示次数。</summary>
        public int AlertCount;

        /// <summary>政策带来的一次性/持续回笼（平准基金回吐等）。</summary>
        public double PolicyDrain;

        // ===== 通胀度量（口径见 REGULATION-CONTRACT §5）=====

        /// <summary>累计流入（本模组付给玩家的钱，只累加正向增量）。</summary>
        public double Injected;

        /// <summary>累计回笼（税收 + 政策回吐）。</summary>
        public double Drained;

        /// <summary>通胀指数，100 = 基准。</summary>
        public double Index;

        /// <summary>0..100 的压力条。</summary>
        public double Pressure;

        /// <summary>城市月度预算收入（分母），保底 1。</summary>
        public double Base;

        /// <summary>已本地化的等级文案。</summary>
        public string Level;

        /// <summary>三个流入来源的上一次采样值（用于取正向增量）。</summary>
        public double LastRealizedPnl;
        public double LastTaxBonus;
        public double LastServiceFees;

        /// <summary>是否已收到过第一次采样（第一次只记基线，不产生流入）。</summary>
        public bool FlowInitialized;

        /// <summary>行情累计盈亏（主模组 ExchangeAccount.RealizedPnl 原值，可能为负）。</summary>
        public double RealizedPnlRaw;

        /// <summary>税率加成累计（主模组 ExchangeProgressView.TotalTaxBonus）。</summary>
        public double TaxBonusRaw;

        /// <summary>市民服务费累计（主模组 ExchangeSnapshot.CitizenServiceFees）。</summary>
        public double ServiceFeesRaw;

        // ===== 上市系统 =====

        /// <summary>IPO 规模门槛（员工容量）。</summary>
        public int ListingThreshold;

        /// <summary>是否接受新股申请（政策可暂停 IPO）。此值为政策作用后的**有效值**。</summary>
        public bool IpoOpen;

        /// <summary>玩家侧的 IPO 开关（不受政策影响），政策只作用于 <see cref="IpoOpen"/>。</summary>
        public bool IpoOpenBase;

        /// <summary>公司候选登记表（companyId 稳定）。</summary>
        public List<CompanyCandidate> Candidates;

        /// <summary>已上市清单。</summary>
        public List<ListedCompany> Listed;

        /// <summary>下一个可用的本地交易代码序号。</summary>
        public int NextSymbolIndex;

        /// <summary>「一键审批」是否正在进行（界面据此显示进度）。</summary>
        public bool BulkActive;

        /// <summary>最近一次「一键审批」已批准的家数（分批累加）。</summary>
        public int LastBulkApproved;

        /// <summary>最近一次「一键审批」跳过的家数（未达门槛 / 已上市 / 已驳回）。</summary>
        public int LastBulkSkipped;

        /// <summary>
        /// 金融法规与投机倒把执法的状态（FINANCIAL_LAW-CONTRACT）。
        ///
        /// 挂在 <see cref="RegulationState"/> 下面，是为了**复用既有的存档链路**：
        /// ExportState/ImportState 与 Newtonsoft 落盘都已经覆盖到这里，
        /// 不需要为法规再加一条持久化路径。
        /// </summary>
        public FinancialLawState Law;

        public RegulationState()
        {
            ResetToDefaults();
        }

        /// <summary>把监管参数恢复为契约默认值（不清空政策/停牌/上市）。</summary>
        public void ResetParametersToDefaults()        {
            PriceLimitPercent = kDefaultPriceLimitPercent;
            StampDutyPercent = kDefaultStampDutyPercent;
            LeverageCap = kDefaultLeverageCap;
            CircuitBreakerThreshold = kDefaultCircuitBreakerThreshold;
            CircuitBroken = false;
            CircuitBrokenUntilDay = -1;
        }

        /// <summary>设置玩家侧的 IPO 开关（不影响当前已生效的政策）。</summary>
        public void SetIpoOpen(bool open)
        {
            IpoOpenBase = open;
            IpoOpen = open;
        }

        /// <summary>全新的默认状态。</summary>
        public void ResetToDefaults()
        {
            ResetParametersToDefaults();

            // 「一键审批」的批量进度（界面显示"批准 N 家 / 跳过 M 家"）。
            BulkActive = false;
            LastBulkApproved = 0;
            LastBulkSkipped = 0;

            if (SuspendedAssets == null)
            {
                SuspendedAssets = new List<SuspendedAssetEntry>();
            }
            else
            {
                SuspendedAssets.Clear();
            }

            if (AutoSuspendedAssets == null)
            {
                AutoSuspendedAssets = new List<SuspendedAssetEntry>();
            }
            else
            {
                AutoSuspendedAssets.Clear();
            }

            if (ActivePolicies == null)
            {
                ActivePolicies = new List<ActivePolicy>();
            }
            else
            {
                ActivePolicies.Clear();
            }

            if (PolicyCooldowns == null)
            {
                PolicyCooldowns = new List<PolicyCooldown>();
            }
            else
            {
                PolicyCooldowns.Clear();
            }

            CollectedTotal = 0d;
            CollectedSampled = 0d;
            AlertCount = 0;
            PolicyDrain = 0d;

            Injected = 0d;
            Drained = 0d;
            Index = 100d;
            Pressure = 0d;
            Base = 1d;
            Level = RegulationRules.LevelFor(100d);

            LastRealizedPnl = 0d;
            LastTaxBonus = 0d;
            LastServiceFees = 0d;
            FlowInitialized = false;
            RealizedPnlRaw = 0d;
            TaxBonusRaw = 0d;
            ServiceFeesRaw = 0d;

            ListingThreshold = ListingSystem.kDefaultThreshold;
            IpoOpen = true;
            IpoOpenBase = true;

            if (Candidates == null)
            {
                Candidates = new List<CompanyCandidate>();
            }
            else
            {
                Candidates.Clear();
            }

            if (Listed == null)
            {
                Listed = new List<ListedCompany>();
            }
            else
            {
                Listed.Clear();
            }

            NextSymbolIndex = 1;

            // ===== 金融法规（FINANCIAL_LAW-CONTRACT §4 默认值）=====
            if (Law == null)
            {
                Law = new FinancialLawState();
            }
            else
            {
                Law.ResetToDefaults();
            }
        }

        /// <summary>修好反序列化后可能为 null 的集合，并补齐派生字段。</summary>
        public void EnsureInitialized()
        {
            if (SuspendedAssets == null)
            {
                SuspendedAssets = new List<SuspendedAssetEntry>();
            }

            if (AutoSuspendedAssets == null)
            {
                AutoSuspendedAssets = new List<SuspendedAssetEntry>();
            }

            if (ActivePolicies == null)
            {
                ActivePolicies = new List<ActivePolicy>();
            }

            if (PolicyCooldowns == null)
            {
                PolicyCooldowns = new List<PolicyCooldown>();
            }

            if (Candidates == null)
            {
                Candidates = new List<CompanyCandidate>();
            }

            if (Listed == null)
            {
                Listed = new List<ListedCompany>();
            }

            if (Level == null)
            {
                Level = RegulationRules.LevelFor(Index);
            }

            // 老存档没有这些字段时会是 0… 但 **0 本身是合法值**（= 涨跌停不限制），
            // 界面上的「不限制」预设就是下发 0。所以这里只兜住**负数与 NaN**，
            // 绝不能把 0 归一化回 10 —— 那会让"点击不限制没有反应"（玩家实测过）。
            if (double.IsNaN(PriceLimitPercent) || PriceLimitPercent < 0d)
            {
                PriceLimitPercent = kDefaultPriceLimitPercent;
            }

            if (PriceLimitPercent > RegulationRules.kMaxPriceLimitPercent)
            {
                PriceLimitPercent = RegulationRules.kMaxPriceLimitPercent;
            }

            if (StampDutyPercent < 0d)
            {
                StampDutyPercent = kDefaultStampDutyPercent;
            }

            if (LeverageCap < 1d)
            {
                LeverageCap = kDefaultLeverageCap;
            }

            if (CircuitBreakerThreshold <= 0d)
            {
                CircuitBreakerThreshold = kDefaultCircuitBreakerThreshold;
            }

            if (ListingThreshold <= 0)
            {
                ListingThreshold = ListingSystem.kDefaultThreshold;
            }

            if (NextSymbolIndex <= 0)
            {
                NextSymbolIndex = 1;
            }

            if (Law == null)
            {
                Law = new FinancialLawState();
            }
            else
            {
                Law.EnsureInitialized();
            }
        }

        /// <summary>深拷贝，供 ExportState 做防御性复制。</summary>
        public RegulationState Clone()
        {
            RegulationState copy = (RegulationState)MemberwiseClone();

            copy.SuspendedAssets = CloneEntries(SuspendedAssets);
            copy.AutoSuspendedAssets = CloneEntries(AutoSuspendedAssets);
            copy.ActivePolicies = ClonePolicies(ActivePolicies);
            copy.PolicyCooldowns = CloneCooldowns(PolicyCooldowns);
            copy.Candidates = CloneCandidates(Candidates);
            copy.Listed = CloneListed(Listed);
            copy.Law = Law == null ? new FinancialLawState() : Law.Clone();
            copy.EnsureInitialized();
            return copy;
        }

        private static List<PolicyCooldown> CloneCooldowns(List<PolicyCooldown> source)
        {
            List<PolicyCooldown> copy = new List<PolicyCooldown>();
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    copy.Add(source[i].Clone());
                }
            }

            return copy;
        }

        private static List<SuspendedAssetEntry> CloneEntries(List<SuspendedAssetEntry> source)
        {
            List<SuspendedAssetEntry> copy = new List<SuspendedAssetEntry>();
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    copy.Add(source[i].Clone());
                }
            }

            return copy;
        }

        private static List<ActivePolicy> ClonePolicies(List<ActivePolicy> source)
        {
            List<ActivePolicy> copy = new List<ActivePolicy>();
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    copy.Add(source[i].Clone());
                }
            }

            return copy;
        }

        private static List<CompanyCandidate> CloneCandidates(List<CompanyCandidate> source)
        {
            List<CompanyCandidate> copy = new List<CompanyCandidate>();
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    copy.Add(source[i].Clone());
                }
            }

            return copy;
        }

        private static List<ListedCompany> CloneListed(List<ListedCompany> source)
        {
            List<ListedCompany> copy = new List<ListedCompany>();
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    copy.Add(source[i].Clone());
                }
            }

            return copy;
        }
    }
}
