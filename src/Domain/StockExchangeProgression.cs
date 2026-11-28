using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 一次行情 tick 所使用的运行选项。由游戏层从模组设置中读取后传入，
    /// 使领域层保持不依赖 Unity / 游戏程序集，便于单元测试。
    /// </summary>
    public sealed class ExchangeOptions
    {
        /// <summary>玩家交易手续费设置。</summary>
        public TradeFeeOptions Fees = TradeFeeOptions.None;

        /// <summary>允许使用的最大杠杆。</summary>
        public double MaxLeverage = 20d;

        /// <summary>是否收取证券交易所维护费。</summary>
        public bool EnableUpkeep = true;

        /// <summary>是否发放金融办公楼税率加成。</summary>
        public bool EnableTaxBonus = true;

        /// <summary>税率加成强度（%）。CS1 的半径效果在 CS2 中以全城办公税基近似。</summary>
        public double TaxBonusScalePercent = 100d;

        /// <summary>
        /// 市民每笔交易的手续费率（%）。
        /// 由「全民金融」附加模组通过反射读取 ExchangeStore.CitizenFeePercent 使用。
        /// </summary>
        public double CitizenFeePercent = 0.05d;

        /// <summary>
        /// **市民 / 机构真实资金池是否启用**（改造 A）。
        ///
        /// 默认 **false**：未启用时行情引擎完全不碰现金、不结算收入、不拦买入 ⇒
        /// 加钱之前的旧行为逐位不变（断言⑭的"无资金"口径）。
        ///
        /// 运行时（<c>Setting.BuildOptions()</c> / <c>FinanceExchangeRuntimeSystem</c>）把它置真 ——
        /// 这是**系统模拟**，界面上没有、也不应该有开关按钮。
        /// </summary>
        public bool CitizenCashEnabled = false;
    }

    /// <summary>
    /// 玩家交易手续费设置。手续费按成交名义金额的一定比例收取，
    /// 并可设置每笔最低收费。这是相对《城市：天际线》原版股票系统新增的优化项
    /// （原版买卖股票不收取任何手续费）。
    /// </summary>
    public sealed class TradeFeeOptions
    {
        /// <summary>手续费率，单位 %。例如 0.1 表示万分之十（成交额的 0.1%）。</summary>
        public double RatePercent;

        /// <summary>每笔订单的最低手续费（游戏货币）。</summary>
        public double MinimumFee;

        public TradeFeeOptions()
        {
        }

        public TradeFeeOptions(double ratePercent, double minimumFee)
        {
            RatePercent = ratePercent < 0d ? 0d : ratePercent;
            MinimumFee = minimumFee < 0d ? 0d : minimumFee;
        }

        /// <summary>不收取任何手续费的设置。</summary>
        public static TradeFeeOptions None
        {
            get { return new TradeFeeOptions(0d, 0d); }
        }

        public bool IsFree
        {
            get { return RatePercent <= 0d && MinimumFee <= 0d; }
        }

        /// <summary>按成交名义金额计算手续费。</summary>
        public double Calculate(double notional)
        {
            if (IsFree)
            {
                return 0d;
            }

            double fee = Math.Abs(notional) * RatePercent / 100d;
            if (fee < MinimumFee)
            {
                fee = MinimumFee;
            }

            return fee < 0d ? 0d : fee;
        }

        /// <summary>
        /// 把设置里的玩家手续费字段翻译成**实际生效**的手续费：**固定免费（0）**。
        ///
        /// 产品口径（玩家明确要求，v0.5.5 复确认）：玩家自己的买卖**不收取任何手续费**，
        /// 等同 CS1 原版体验。这里就是"玩家手续费固定为 0"的**单一来源**：
        /// `Setting.BuildOptions()` 必须调它，单测也直接测它
        /// （含"设置文件里写着 0.02 也仍然收 0"）。
        ///
        /// 两个参数**刻意保留但一律忽略**：老设置文件 / 老存档里可能残留非 0 的
        /// `TradingFeePercent` / `MinimumFee`，一旦参与计算就会在玩家读档时开始扣钱，
        /// 属于静默的行为回归。保留签名是为了让调用方"看起来在读设置"，
        /// 而政策只有一处可改（真要恢复收费，只需改本方法返回值的构造）。
        /// </summary>
        public static TradeFeeOptions ForPlayerSettings(double configuredRatePercent, double configuredMinimumFee)
        {
            return None;
        }
    }

    /// <summary>
    /// 《城市：天际线》Financial Districts 证券交易所的进度模型。
    ///
    /// 数值表完全取自 CS1 证券交易所独特建筑：
    /// 等级 1 放置即获得；升级到 2/3/4/5 级分别需要累计投资收益
    /// 50,000 / 250,000 / 750,000 / 1,500,000，并支付
    /// 15,000 / 30,000 / 60,000 / 120,000 的升级费用。
    /// 每周维护费 960 / 1,280 / 1,600 / 1,920 / 2,240，
    /// 对金融办公楼的税率加成为 2% / 3% / 4% / 5% / 6%。
    ///
    /// 与 CS1 一致：只有盈利计入升级所需的“投资收益”，亏损不会倒扣。
    /// 等级一旦提升不会下降。
    /// </summary>
    public sealed class StockExchangeProgression
    {
        public const int MaxLevel = 5;

        /// <summary>达到第 N 级所需的累计投资收益，索引 0 对应 1 级。</summary>
        private static readonly double[] s_GainsRequired =
        {
            0d, 50000d, 250000d, 750000d, 1500000d
        };

        /// <summary>从第 N 级升级到第 N+1 级需要支付的费用，索引 0 为放置成本。</summary>
        private static readonly double[] s_UpgradeCost =
        {
            60000d, 15000d, 30000d, 60000d, 120000d
        };

        private static readonly double[] s_WeeklyUpkeep =
        {
            960d, 1280d, 1600d, 1920d, 2240d
        };

        private static readonly double[] s_TaxBonusPercent =
        {
            2d, 3d, 4d, 5d, 6d
        };

        /// <summary>升级到下一级时解锁的服务建筑（CS1 原文）。</summary>
        private static readonly string[] s_ServiceUnlock =
        {
            "小型银行", "大型银行", "摩天银行", ""
        };

        /// <summary>升级到下一级时解锁的独特建筑（CS1 原文）。</summary>
        private static readonly string[] s_UniqueUnlock =
        {
            "青铜牛 / 青铜熊猫", "高架广场", "地下花园广场", "国际贸易大厦"
        };

        private int m_Level;
        private double m_InvestmentGains;
        private double m_TotalUpkeepPaid;
        private double m_TotalTaxBonus;

        public StockExchangeProgression()
        {
            m_Level = 1;
        }

        public int Level
        {
            get { return m_Level; }
        }

        public double InvestmentGains
        {
            get { return m_InvestmentGains; }
        }

        public double TotalUpkeepPaid
        {
            get { return m_TotalUpkeepPaid; }
        }

        public double TotalTaxBonus
        {
            get { return m_TotalTaxBonus; }
        }

        public bool IsMaxLevel
        {
            get { return m_Level >= MaxLevel; }
        }

        /// <summary>升级到下一级所需的累计投资收益；满级返回 0。</summary>
        public double GainsRequiredForNext
        {
            get { return IsMaxLevel ? 0d : s_GainsRequired[m_Level]; }
        }

        /// <summary>升级到下一级需要支付的费用；满级返回 0。</summary>
        public double UpgradeCost
        {
            get { return IsMaxLevel ? 0d : s_UpgradeCost[m_Level]; }
        }

        /// <summary>当前等级的每周维护费（CS1 原值）。</summary>
        public double WeeklyUpkeep
        {
            get { return s_WeeklyUpkeep[ClampLevel(m_Level) - 1]; }
        }

        /// <summary>折算到每个游戏日的维护费。</summary>
        public double DailyUpkeep
        {
            get { return WeeklyUpkeep / 7d; }
        }

        /// <summary>当前等级对金融办公楼的税率加成（百分比）。</summary>
        public double TaxBonusPercent
        {
            get { return s_TaxBonusPercent[ClampLevel(m_Level) - 1]; }
        }

        public string NextServiceUnlock
        {
            get { return IsMaxLevel ? string.Empty : s_ServiceUnlock[m_Level - 1]; }
        }

        public string NextUniqueUnlock
        {
            get { return IsMaxLevel ? string.Empty : s_UniqueUnlock[m_Level - 1]; }
        }

        /// <summary>
        /// 记录一笔已实现的投资收益。与 CS1 一致，亏损不计入，
        /// 因此只有正收益会推进交易所升级进度。
        /// </summary>
        public void AddInvestmentGains(double realizedPnl)
        {
            if (realizedPnl > 0d)
            {
                m_InvestmentGains += realizedPnl;
            }
        }

        public void AddUpkeepPaid(double amount)
        {
            if (amount > 0d)
            {
                m_TotalUpkeepPaid += amount;
            }
        }

        public void AddTaxBonus(double amount)
        {
            if (amount > 0d)
            {
                m_TotalTaxBonus += amount;
            }
        }

        /// <summary>检查是否可以升级。</summary>
        public bool CanUpgrade(double freeCash)
        {
            return !IsMaxLevel
                && m_InvestmentGains + 0.0001d >= GainsRequiredForNext
                && freeCash + 0.0001d >= UpgradeCost;
        }

        /// <summary>
        /// 支付升级费用并提升一级。调用方负责从玩家货币中扣除返回的费用。
        /// </summary>
        public bool TryUpgrade(double freeCash, out double cost, out string error)
        {
            cost = 0d;
            error = string.Empty;

            if (IsMaxLevel)
            {
                error = "证券交易所已达到最高等级";
                return false;
            }

            if (m_InvestmentGains + 0.0001d < GainsRequiredForNext)
            {
                error = "累计投资收益不足，无法升级";
                return false;
            }

            cost = UpgradeCost;
            if (freeCash + 0.0001d < cost)
            {
                error = "资金不足，无法支付升级费用";
                cost = 0d;
                return false;
            }

            m_Level += 1;
            return true;
        }

        public void Import(int level, double investmentGains, double totalUpkeepPaid, double totalTaxBonus)
        {
            m_Level = level < 1 ? 1 : (level > MaxLevel ? MaxLevel : level);
            m_InvestmentGains = investmentGains < 0d ? 0d : investmentGains;
            m_TotalUpkeepPaid = totalUpkeepPaid < 0d ? 0d : totalUpkeepPaid;
            m_TotalTaxBonus = totalTaxBonus < 0d ? 0d : totalTaxBonus;
        }

        public void Reset()
        {
            m_Level = 1;
            m_InvestmentGains = 0d;
            m_TotalUpkeepPaid = 0d;
            m_TotalTaxBonus = 0d;
        }

        /// <summary>构建界面所需的等级视图。</summary>
        public ExchangeProgressView BuildView(double freeCash)
        {
            ExchangeProgressView view = new ExchangeProgressView();
            view.Level = m_Level;
            view.Label = "证券交易所 · " + m_Level.ToString() + " 级";
            view.InvestmentGains = m_InvestmentGains;
            view.MaxLevel = IsMaxLevel;
            view.GainsRequiredForNext = GainsRequiredForNext;
            view.UpgradeCost = UpgradeCost;
            view.Upkeep = WeeklyUpkeep;
            view.TaxBonusPercent = TaxBonusPercent;
            view.ServiceUnlock = NextServiceUnlock;
            view.UniqueUnlock = NextUniqueUnlock;
            view.TotalUpkeepPaid = m_TotalUpkeepPaid;
            view.TotalTaxBonus = m_TotalTaxBonus;

            if (IsMaxLevel)
            {
                view.GainsProgress = 1d;
                view.CanUpgrade = false;
            }
            else
            {
                double required = GainsRequiredForNext;
                view.GainsProgress = required <= 0.0001d
                    ? 1d
                    : Clamp(m_InvestmentGains / required, 0d, 1d);
                view.CanUpgrade = CanUpgrade(freeCash);
            }

            return view;
        }

        private static int ClampLevel(int level)
        {
            if (level < 1)
            {
                return 1;
            }

            return level > MaxLevel ? MaxLevel : level;
        }

        private static double Clamp(double value, double minimum, double maximum)
        {
            // NaN 必须显式处理：`NaN < min` / `NaN > max` 都是 false，否则 NaN 会原样穿过夹取
            // （与 MarketEngine.Clamp 同一处事故，见那里的注释）。
            if (double.IsNaN(value))
            {
                return minimum <= 0d && maximum >= 0d ? 0d : minimum;
            }

            if (value < minimum)
            {
                return minimum;
            }

            return value > maximum ? maximum : value;
        }
    }

    /// <summary>
    /// 股票解锁条件的文案与判定规则。条件与《城市：天际线》
    /// Financial Districts 中各支股票的要求一一对应。
    ///
    /// 说明：CS1 对林业、石油、矿石产业的要求是“至少 200 格产业建筑”，
    /// 而 CS2 没有等价的“格数”统计，因此改用产业建筑数量作为等价条件。
    /// </summary>
    public static class UnlockRules
    {
        /// <summary>CS1 林业/石油/矿石产业的建筑数量等价门槛。</summary>
        public const double IndustryBuildingThreshold = 12d;

        public static string Describe(UnlockKind kind, double threshold)
        {
            switch (kind)
            {
                case UnlockKind.AirPassengers:
                    return "机场每周客运量 ≥ " + Format(threshold);
                case UnlockKind.CruisePassengers:
                    return "邮轮每周客运量 ≥ " + Format(threshold);
                case UnlockKind.ExchangeLevel:
                    return "证券交易所达到 " + Format(threshold) + " 级";
                case UnlockKind.DeathcareBuildings:
                    return "城市拥有 ≥ " + Format(threshold) + " 座殡葬设施";
                case UnlockKind.FarmingIndustry:
                    return "农业产业建筑 ≥ " + Format(threshold);
                case UnlockKind.ForestryIndustry:
                    return "林业产业建筑 ≥ " + Format(threshold);
                case UnlockKind.OilIndustry:
                    return "石油产业建筑 ≥ " + Format(threshold);
                case UnlockKind.OreIndustry:
                    return "矿石产业建筑 ≥ " + Format(threshold);
                default:
                    return "已开放交易";
            }
        }

        /// <summary>读取某项解锁条件在当前城市的进度值。</summary>
        public static double CurrentValue(UnlockKind kind, CityMetrics metrics, int exchangeLevel)
        {
            if (metrics == null)
            {
                return 0d;
            }

            switch (kind)
            {
                case UnlockKind.AirPassengers:
                    return metrics.AirPassengers;
                case UnlockKind.CruisePassengers:
                    return metrics.CruisePassengers;
                case UnlockKind.ExchangeLevel:
                    return exchangeLevel;
                case UnlockKind.DeathcareBuildings:
                    return metrics.DeathcareBuildingCount;
                case UnlockKind.FarmingIndustry:
                    return metrics.FarmingIndustryCount;
                case UnlockKind.ForestryIndustry:
                    return metrics.ForestryIndustryCount;
                case UnlockKind.OilIndustry:
                    return metrics.OilIndustryCount;
                case UnlockKind.OreIndustry:
                    return metrics.OreIndustryCount;
                default:
                    return 0d;
            }
        }

        public static string Format(double value)
        {
            if (Math.Abs(value - Math.Round(value)) < 0.0001d)
            {
                return ((long)Math.Round(value)).ToString();
            }

            return value.ToString("0.##");
        }
    }
}
