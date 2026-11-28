using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **期货独立大盘指数**（v0.6.0）的纯计算口径 —— 与股票指数（天际线综合指数）
    /// 共用**除数修正法**的数学，但成分、权重、基点状态完全独立。
    ///
    /// 为什么单独成文件：
    /// * 期货没有"总股本"，股票指数的市值/深度加权口径**不能**套用（会把两种资产混成一条线，
    ///   玩家看到的是"期货涨了、大盘跟着动"的伪相关）；
    /// * 这里只放**纯函数**（无状态、不读引擎字段），因此既能被 <see cref="MarketEngine"/>
    ///   直接调用，也能被单元测试用合成的标的列表逐条验证（持仓量加权、基点、除数修正、哨兵）。
    ///
    /// ## 编制公式（与股票指数同源）
    ///
    ///     Index(t) = 基点 × Σ(wᵢ × pᵢ(t) / pᵢ₀) / (Σwᵢ × D)
    ///
    /// * `wᵢ` = **持仓量**（openInterest）；持仓量 ≤ 0 时退化为 **1（等权）**；
    /// * `pᵢ₀` = 该合约的基期价（<see cref="MarketAsset.BasePrice"/>；缺失时退回现价）；
    /// * `D` = **除数**：首次计算取 `Σ(w·p/p₀) / Σw`，使点位**恰好 = 基点 1000**；
    ///   之后只在"成分集合变化"或"合约换月"时按除数修正法调整（<see cref="AdjustDivisor"/>），
    ///   保证这两类**人为事件**不会让点位跳变。
    ///
    /// ## 常见误解（写在这里防止以后改错）
    ///
    /// * 期货的价格相对数**不是**"相对上一拍"：它是相对**基期价**的固定分母，
    ///   因此同一组价格重复计算得到**同一个点位**（幂等）—— 这一点决定了
    ///   "每拍重算不会自己漂移"，也决定了"股票价格变动不可能影响它"（公式里没有股票）。
    /// * 停牌（<see cref="MarketAsset.Suspended"/>）与已退市（<see cref="MarketAsset.Delisted"/>）
    ///   的合约**不是成分**；剔除时由除数修正吸收，点位不跳变。
    /// * 无任何成分时点位取**哨兵 0**（真实点位恒 &gt; 0），并且**不往历史里追加 0**
    ///   （否则走势线会被哨兵点污染）。
    /// </summary>
    public static class FuturesIndexRules
    {
        /// <summary>期货指数基点（与股票指数同为 1000 点，但常量独立，改一处不会动另一处）。</summary>
        public const double kBaseValue = 1000d;

        /// <summary>走势历史保留的采样点数（需求裁定：120 点上限；股票指数仍是它自己的 90）。</summary>
        public const int kHistoryLength = 120;

        /// <summary>逐日收盘序列保留的交易日数（日结写入，供日 K / 异动口径）。</summary>
        public const int kDailyCloseLength = 120;

        /// <summary>
        /// **无期货成分时的哨兵点位**（0）。真实点位恒 &gt; 0，因此 0 无歧义地表示
        /// "当前没有任何期货成分"（市场上没有期货 / 全部停牌 / 全部退市）。
        /// </summary>
        public const double kSentinelValue = 0d;

        /// <summary>数值容差：小于它的除数/权重和都视为退化，走安全分支。</summary>
        public const double kEpsilon = 0.0000001d;

        /// <summary>
        /// **是否为期货指数量成分**：`Kind == Futures` ∧ `!Delisted` ∧ `!Suspended`。
        ///
        /// 与股票指数的 <see cref="MarketEngine.IsIndexConstituent"/> **不是**同一口径：
        /// 股票要求 `Shares &gt; 0`（排除并购空壳），期货没有股本；期货额外排除**停牌**
        /// （停牌合约没有有效报价，继续计入会让指数被一个不动的价格"冻住"）。
        /// </summary>
        public static bool IsConstituent(MarketAsset asset)
        {
            if (asset == null || asset.Kind != AssetKind.Futures)
            {
                return false;
            }

            if (asset.Delisted)
            {
                return false;
            }

            return !asset.Suspended;
        }

        /// <summary>
        /// 成分权重 = **持仓量**（openInterest）。
        ///
        /// 持仓量 ≤ 0 / NaN / 无穷 ⇒ **退化为等权**（权重 1）：
        /// 新合约上市第一天、或旧档里没有持仓量时，它仍然应该对指数有"一票"影响力，
        /// 而不是被 0 权重彻底抹掉。全部成分都为 0 时，等价于**纯等权指数**。
        /// </summary>
        public static double Weight(MarketAsset asset)
        {
            if (asset == null)
            {
                return 1d;
            }

            double openInterest = asset.OpenInterest;
            if (!IsFinite(openInterest) || openInterest <= kEpsilon)
            {
                return 1d;
            }

            return openInterest;
        }

        /// <summary>该合约的基期价（基期价比现价更可信；两者都缺失 ⇒ 0 ⇒ 不贡献加权比值）。</summary>
        public static double BasePriceOf(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double basePrice = asset.BasePrice;
            if (basePrice > kEpsilon && IsFinite(basePrice))
            {
                return basePrice;
            }

            return asset.Price > kEpsilon && IsFinite(asset.Price) ? asset.Price : 0d;
        }

        /// <summary>单个成分的加权价格相对数 `wᵢ × pᵢ / pᵢ₀`。</summary>
        public static double WeightedRatio(MarketAsset asset)
        {
            return WeightedRatioAt(asset, asset == null ? 0d : asset.Price);
        }

        /// <summary>
        /// 用**指定价格**而不是现价算加权相对数 —— 契约换月（roll）的除数修正需要它：
        /// 换月时价格被改写成新合约的价格，要还原"如果没有换月，这一拍本应是哪个比值"。
        /// </summary>
        public static double WeightedRatioAt(MarketAsset asset, double price)
        {
            if (asset == null)
            {
                return 0d;
            }

            double basePrice = BasePriceOf(asset);
            if (basePrice <= kEpsilon || !IsFinite(price) || price <= 0d)
            {
                return 0d;
            }

            return Weight(asset) * (price / basePrice);
        }

        /// <summary>
        /// 汇总一组标的的 `Σ(wᵢ × pᵢ/pᵢ₀)` 与 `Σwᵢ`。
        ///
        /// * `constituentsOnly = true` ⇒ 只算**当前成分**（排除停牌/退市）——落点位用；
        /// * `constituentsOnly = false` ⇒ 算**全部未退市期货**（含停牌）——剔除成分时算
        ///   "剔除前"的比值用（与股票指数的 <c>AdjustIndexDivisorForRemovedConstituents</c>
        ///   同一套"全集合 vs 现集合"推导）；
        /// * `priceOverride` 非空 ⇒ 该 assetId 用覆盖价格（换月修正用）。
        /// </summary>
        public static void Sum(
            IList<MarketAsset> assets,
            IDictionary<string, double> priceOverride,
            bool constituentsOnly,
            out double weighted,
            out double weightSum)
        {
            weighted = 0d;
            weightSum = 0d;
            if (assets == null)
            {
                return;
            }

            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null || asset.Kind != AssetKind.Futures)
                {
                    continue;
                }

                if (constituentsOnly)
                {
                    if (!IsConstituent(asset))
                    {
                        continue;
                    }
                }
                else if (asset.Delisted)
                {
                    continue;
                }

                double price = asset.Price;
                if (priceOverride != null && asset.Id != null)
                {
                    double overridden;
                    if (priceOverride.TryGetValue(asset.Id, out overridden))
                    {
                        price = overridden;
                    }
                }

                weighted += WeightedRatioAt(asset, price);
                weightSum += Weight(asset);
            }
        }

        /// <summary>
        /// 汇总**指定 id 集合**的 `Σ(w·p/p₀)` 与 `Σw`（不看停牌状态）。
        ///
        /// 为什么需要它：成分集合变动时的除数修正，必须是"**上一拍的成分集合** vs 这一拍的成分集合"
        /// 的比值，而不是"全部期货 vs 这一拍"：
        /// * 停牌剔除 ⇒ 上一拍含它，这一拍不含 ⇒ 除数放大，点位不跳；
        /// * **复牌（重新纳入）⇒ 上一拍不含它，这一拍含** ⇒ 除数必须反向缩小，点位同样不跳。
        /// 若用"全部期货（含停牌）"当上一拍，复牌时会把上次放大的除数**再放大一次**，
        /// 实测点位会从 1320 直接跳到 1584（+20%）✗ —— 这正是本方法存在的理由。
        /// </summary>
        public static void SumForIds(
            IList<MarketAsset> assets,
            IList<string> ids,
            IDictionary<string, double> priceOverride,
            out double weighted,
            out double weightSum)
        {
            weighted = 0d;
            weightSum = 0d;
            if (assets == null || ids == null || ids.Count == 0)
            {
                return;
            }

            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null || asset.Kind != AssetKind.Futures || asset.Delisted)
                {
                    continue;
                }

                if (!ContainsId(ids, asset.Id))
                {
                    continue;
                }

                double price = asset.Price;
                if (priceOverride != null && asset.Id != null)
                {
                    double overridden;
                    if (priceOverride.TryGetValue(asset.Id, out overridden))
                    {
                        price = overridden;
                    }
                }

                weighted += WeightedRatioAt(asset, price);
                weightSum += Weight(asset);
            }
        }

        private static bool ContainsId(IList<string> ids, string id)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], id, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>加权平均价格相对数 `Σ(w·p/p₀) / Σw`（退化时返回 0）。</summary>
        public static double Ratio(double weighted, double weightSum)
        {
            if (weightSum <= kEpsilon || weighted <= 0d)
            {
                return 0d;
            }

            double ratio = weighted / weightSum;
            return IsFinite(ratio) && ratio > 0d ? ratio : 0d;
        }

        /// <summary>
        /// 点位 = `基点 × R / D`（R 为加权平均相对数）。退化（无成分 / 非法值）⇒ **哨兵 0**。
        /// </summary>
        public static double Value(double weighted, double weightSum, double divisor)
        {
            double ratio = Ratio(weighted, weightSum);
            if (ratio <= 0d)
            {
                return kSentinelValue;
            }

            double safeDivisor = divisor > kEpsilon && IsFinite(divisor) ? divisor : 1d;
            double value = kBaseValue * ratio / safeDivisor;
            return IsFinite(value) && value > 0d ? value : kSentinelValue;
        }

        /// <summary>
        /// **首次建立基点**用的除数：解 `D = R`，使点位**恰好等于 1000**（断言④）。
        /// 退化 ⇒ 1（此时点位公式本身会返回哨兵，不会写出非法值）。
        /// </summary>
        public static double DivisorForBasePoint(double weighted, double weightSum)
        {
            double ratio = Ratio(weighted, weightSum);
            if (ratio <= 0d)
            {
                return 1d;
            }

            return ratio;
        }

        /// <summary>
        /// **除数修正**（成分增减 / 合约换月通用）：把"人为事件造成的比值变化"整体折进除数。
        ///
        /// 推导：点位 = 基点 × R / D。令 `D' = D × R_after / R_before`，则
        ///   基点 × R_after / D' = 基点 × R_before / D = 事件前的点位 ✓
        /// 也就是"事件本身不让点位跳变"，事件之后的新价格才是继续编制的基准。
        ///
        /// 任何一步退化（比值 ≤ 0、除数非法）都**原样返回旧除数** —— 宁可不修，
        /// 也不写出非法除数把指数永久弄坏。
        /// </summary>
        public static double AdjustDivisor(double divisor, double ratioAfter, double ratioBefore)
        {
            double safeDivisor = divisor > kEpsilon && IsFinite(divisor) ? divisor : 1d;
            if (ratioAfter <= kEpsilon || ratioBefore <= kEpsilon)
            {
                return safeDivisor;
            }

            double next = safeDivisor * (ratioAfter / ratioBefore);
            if (!IsFinite(next) || next <= kEpsilon)
            {
                return safeDivisor;
            }

            return next;
        }

        /// <summary>点位是否处于**哨兵态**（无成分 / 非法）。</summary>
        public static bool IsSentinel(double value)
        {
            return !(value > kEpsilon);
        }

        /// <summary>有限性判定（NaN / ±∞ 一律 false）。</summary>
        public static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }

    /// <summary>
    /// **期货指数的全部独立状态 + 每拍推进**（v0.6.0）。
    ///
    /// 为什么把状态放在这里而不是 <see cref="MarketEngine"/> 里：
    /// * 期货指数与股票指数**没有任何共享状态**（值 / 昨收 / 除数 / 历史 / 日收盘 / 成分基线
    ///   全是自己的一份）—— 放在一个独立对象里，从类型上就杜绝了"改一边动另一边"；
    /// * 引擎只需要持有一个字段并在固定位置调 <see cref="Tick"/>，接线面极小；
    /// * 单元测试可以**不启动引擎**直接驱动它（合成合约列表），把口径 bug 与引擎状态隔离。
    ///
    /// 生命周期：
    /// 1. 构造后第一次 <see cref="Tick"/> **建立基点**（点位恰好 1000，除数 = 当时的加权比值）；
    /// 2. 之后每拍按 `基点 × R / D` 推进；
    /// 3. 成分集合变化 / 合约换月 ⇒ **只改除数**，点位连续（除数修正法）；
    /// 4. 无成分 ⇒ 哨兵 0 且**不追加历史**；恢复成分时重新建立基点（回到 1000）。
    /// </summary>
    public sealed class FuturesIndexTracker
    {
        private double m_Value = FuturesIndexRules.kBaseValue;
        private double m_PreviousClose = FuturesIndexRules.kBaseValue;
        private double m_SessionOpen = FuturesIndexRules.kBaseValue;
        private double m_SessionHigh = FuturesIndexRules.kBaseValue;
        private double m_SessionLow = FuturesIndexRules.kBaseValue;
        private int m_Constituents;
        private int m_Advancers;
        private int m_Decliners;
        private int m_Unchanged;
        private double m_Turnover;
        private double m_Divisor = 1d;
        private double m_DailyClose;
        private bool m_Established;

        private readonly List<double> m_History = new List<double>();
        private readonly List<double> m_DailyCloses = new List<double>();
        private readonly List<string> m_ConstituentIds = new List<string>();
        private readonly Dictionary<string, double> m_RollPrices = new Dictionary<string, double>();

        /// <summary>当前点位（哨兵态为 0）。</summary>
        public double Value
        {
            get { return m_Value; }
        }

        /// <summary>昨收点位（哨兵态为 0）。</summary>
        public double PreviousClose
        {
            get { return m_PreviousClose; }
        }

        /// <summary>独立除数（与股票指数的除数没有任何关系）。</summary>
        public double Divisor
        {
            get { return m_Divisor; }
        }

        /// <summary>基点是否已建立（false ⇒ 下一次 Tick 会重新建立到 1000）。</summary>
        public bool Established
        {
            get { return m_Established; }
        }

        /// <summary>最近一个已结算交易日的收盘点位（0 = 暂无）。</summary>
        public double DailyClose
        {
            get { return m_DailyClose; }
        }

        /// <summary>历史副本（由旧到新）。</summary>
        public List<double> CopyHistory()
        {
            return new List<double>(m_History);
        }

        /// <summary>逐日收盘副本（由旧到新）。</summary>
        public List<double> CopyDailyCloses()
        {
            return new List<double>(m_DailyCloses);
        }

        /// <summary>
        /// 记录一次**合约换月（roll）**：必须在价格被改写**之前**调用，
        /// 否则修正用的是新价格，等于没修（换月当日点位会凭空跳）。
        /// </summary>
        public void NoteContractRoll(string assetId, double priceBeforeRoll)
        {
            if (assetId == null || !(priceBeforeRoll > FuturesIndexRules.kEpsilon))
            {
                return;
            }

            m_RollPrices[assetId] = priceBeforeRoll;
        }

        /// <summary>
        /// 读档前的准备：清空"上一拍成分"基线。
        ///
        /// 存档里的除数**已经**包含过历次成分变动的修正，读档后第一次重算若把它当成
        /// "成分刚变了"再修一次，指数会在读档瞬间被二次修正 ⇒ 点位跳变。
        /// 因此先清空基线，让第一次重算只落点位、不动除数（与股票指数完全同一口径）。
        /// </summary>
        public void ClearConstituentBaseline()
        {
            m_ConstituentIds.Clear();
        }

        /// <summary>用存档值恢复全部状态（旧档缺失 ⇒ 传 0 / null，视为"从未建立"）。</summary>
        public void Restore(
            double value,
            double previousClose,
            double divisor,
            IList<double> history,
            double dailyClose,
            IList<double> dailyCloses)
        {
            m_History.Clear();
            if (history != null)
            {
                for (int i = 0; i < history.Count; i++)
                {
                    if (FuturesIndexRules.IsFinite(history[i]))
                    {
                        m_History.Add(history[i]);
                    }
                }

                TrimHistory(m_History, FuturesIndexRules.kHistoryLength);
            }

            m_DailyCloses.Clear();
            if (dailyCloses != null)
            {
                for (int i = 0; i < dailyCloses.Count; i++)
                {
                    if (FuturesIndexRules.IsFinite(dailyCloses[i]))
                    {
                        m_DailyCloses.Add(dailyCloses[i]);
                    }
                }

                TrimHistory(m_DailyCloses, FuturesIndexRules.kDailyCloseLength);
            }

            m_Established = value > FuturesIndexRules.kEpsilon && FuturesIndexRules.IsFinite(value);
            m_Value = m_Established ? value : FuturesIndexRules.kBaseValue;
            m_PreviousClose = previousClose > FuturesIndexRules.kEpsilon && FuturesIndexRules.IsFinite(previousClose)
                ? previousClose
                : m_Value;
            m_SessionOpen = m_Value;
            m_SessionHigh = m_Value;
            m_SessionLow = m_Value;
            m_Divisor = divisor > FuturesIndexRules.kEpsilon && FuturesIndexRules.IsFinite(divisor) ? divisor : 1d;
            m_DailyClose = dailyClose > FuturesIndexRules.kEpsilon && FuturesIndexRules.IsFinite(dailyClose)
                ? dailyClose
                : 0d;
            m_ConstituentIds.Clear();
            m_RollPrices.Clear();
        }

        /// <summary>把历史原样写回（读档重算后撤销"多出来的一个采样点"）。</summary>
        public void ReplaceHistory(IList<double> history)
        {
            m_History.Clear();
            if (history == null)
            {
                return;
            }

            for (int i = 0; i < history.Count; i++)
            {
                m_History.Add(history[i]);
            }

            TrimHistory(m_History, FuturesIndexRules.kHistoryLength);
        }

        /// <summary>
        /// **推进一拍**。
        ///
        /// `newDay = true` 时先把当前点位记成昨收 / 日收盘（= 上一交易日收盘点），
        /// 再按新价格落点位 —— 因此读档重算必须传 `false`，绝不能改写刚恢复的昨收。
        /// </summary>
        public void Tick(IList<MarketAsset> assets, bool newDay)
        {
            // ① 合约换月：先把人工价差折进除数（必须在本拍落点位之前）。
            if (m_RollPrices.Count > 0)
            {
                ApplyRollAdjustment(assets);
                m_RollPrices.Clear();
            }

            double weighted;
            double weightSum;
            FuturesIndexRules.Sum(assets, null, true, out weighted, out weightSum);

            // ② 无成分 ⇒ 哨兵 0（不追加历史、不清空历史：恢复后走势线还能接上）。
            if (FuturesIndexRules.Ratio(weighted, weightSum) <= 0d)
            {
                m_Value = FuturesIndexRules.kSentinelValue;
                m_PreviousClose = 0d;
                m_SessionOpen = 0d;
                m_SessionHigh = 0d;
                m_SessionLow = 0d;
                m_DailyClose = 0d;
                m_Established = false;
                m_Constituents = 0;
                m_Advancers = 0;
                m_Decliners = 0;
                m_Unchanged = 0;
                m_Turnover = 0d;
                m_ConstituentIds.Clear();
                return;
            }

            // ③ 首次（或从哨兵态恢复）⇒ 按当前价格**建立基点**，点位恰好 1000。
            if (!m_Established)
            {
                m_Divisor = FuturesIndexRules.DivisorForBasePoint(weighted, weightSum);
                m_Value = FuturesIndexRules.kBaseValue;
                m_PreviousClose = FuturesIndexRules.kBaseValue;
                m_SessionOpen = FuturesIndexRules.kBaseValue;
                m_SessionHigh = FuturesIndexRules.kBaseValue;
                m_SessionLow = FuturesIndexRules.kBaseValue;
                m_DailyClose = FuturesIndexRules.kBaseValue;
                m_Established = true;
            }
            else
            {
                // ④ 成分集合变了（停牌 / 复牌 / 新增 / 退市）⇒ 先修除数再落点位。
                //    「上一拍」口径 = 上一拍实际计入的成分 id 列表（**不是**全部期货）：
                //    只有这样"剔除"和"复牌"两个方向才都是连续的。
                if (ConstituentSetChanged(assets))
                {
                    double weightedBefore;
                    double weightSumBefore;
                    FuturesIndexRules.SumForIds(assets, m_ConstituentIds, null, out weightedBefore, out weightSumBefore);
                    m_Divisor = FuturesIndexRules.AdjustDivisor(
                        m_Divisor,
                        FuturesIndexRules.Ratio(weighted, weightSum),
                        FuturesIndexRules.Ratio(weightedBefore, weightSumBefore));
                }

                // ⑤ 换日：先记昨收 / 日收盘，再用新价格落点位。
                if (newDay)
                {
                    m_PreviousClose = m_Value;
                    m_SessionOpen = m_Value;
                    m_SessionHigh = m_Value;
                    m_SessionLow = m_Value;
                    m_DailyClose = m_Value;
                    AppendDailyClose(m_Value);
                }

                m_Value = FuturesIndexRules.Value(weighted, weightSum, m_Divisor);
            }

            if (m_Value > m_SessionHigh)
            {
                m_SessionHigh = m_Value;
            }

            if (m_SessionLow <= 0d || m_Value < m_SessionLow)
            {
                m_SessionLow = m_Value;
            }

            m_History.Add(m_Value);
            TrimHistory(m_History, FuturesIndexRules.kHistoryLength);

            UpdateBreadth(assets);
            RememberConstituents(assets);
        }

        /// <summary>构建快照视图（每次返回独立副本，避免界面读到写一半的状态）。</summary>
        public MarketIndexView BuildView()
        {
            MarketIndexView view = new MarketIndexView();
            view.Name = "期货指数";
            view.Code = "FUT";
            view.BaseValue = FuturesIndexRules.kBaseValue;
            view.Value = m_Value;
            view.PreviousClose = m_PreviousClose;
            view.Change = m_Value - m_PreviousClose;
            view.ChangePercent = m_PreviousClose > FuturesIndexRules.kEpsilon
                ? view.Change / m_PreviousClose * 100d
                : 0d;
            view.SessionOpen = m_SessionOpen;
            view.SessionHigh = m_SessionHigh;
            view.SessionLow = m_SessionLow;
            view.ConstituentCount = m_Constituents;
            view.Advancers = m_Advancers;
            view.Decliners = m_Decliners;
            view.Unchanged = m_Unchanged;
            view.Turnover = m_Turnover;
            view.DailyClose = m_DailyClose;
            view.History = new List<double>(m_History);
            return view;
        }

        private void ApplyRollAdjustment(IList<MarketAsset> assets)
        {
            if (!m_Established || m_Divisor <= FuturesIndexRules.kEpsilon)
            {
                return;
            }

            double weightedActual;
            double weightSumActual;
            double weightedBefore;
            double weightSumBefore;
            FuturesIndexRules.Sum(assets, null, true, out weightedActual, out weightSumActual);
            FuturesIndexRules.Sum(assets, m_RollPrices, true, out weightedBefore, out weightSumBefore);
            m_Divisor = FuturesIndexRules.AdjustDivisor(
                m_Divisor,
                FuturesIndexRules.Ratio(weightedActual, weightSumActual),
                FuturesIndexRules.Ratio(weightedBefore, weightSumBefore));
        }

        private bool ConstituentSetChanged(IList<MarketAsset> assets)
        {
            if (m_ConstituentIds.Count == 0)
            {
                return false;   // 首个样本（构造 / 读档后）：没有"上一拍"可比，绝不凭空修正
            }

            int seen = 0;
            if (assets != null)
            {
                for (int i = 0; i < assets.Count; i++)
                {
                    MarketAsset asset = assets[i];
                    if (!FuturesIndexRules.IsConstituent(asset))
                    {
                        continue;
                    }

                    if (seen >= m_ConstituentIds.Count)
                    {
                        return true;
                    }

                    if (!string.Equals(asset.Id, m_ConstituentIds[seen], StringComparison.Ordinal))
                    {
                        return true;
                    }

                    seen += 1;
                }
            }

            return seen != m_ConstituentIds.Count;
        }

        private void RememberConstituents(IList<MarketAsset> assets)
        {
            m_ConstituentIds.Clear();
            if (assets == null)
            {
                return;
            }

            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (FuturesIndexRules.IsConstituent(asset))
                {
                    m_ConstituentIds.Add(asset.Id ?? string.Empty);
                }
            }
        }

        private void UpdateBreadth(IList<MarketAsset> assets)
        {
            int constituents = 0;
            int advancers = 0;
            int decliners = 0;
            int unchanged = 0;
            double turnover = 0d;
            if (assets != null)
            {
                for (int i = 0; i < assets.Count; i++)
                {
                    MarketAsset asset = assets[i];
                    if (!FuturesIndexRules.IsConstituent(asset))
                    {
                        continue;
                    }

                    constituents += 1;
                    double multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;
                    turnover += Math.Abs(asset.Volume) * asset.Price * multiplier;
                    if (asset.Change > 0.0001d)
                    {
                        advancers += 1;
                    }
                    else if (asset.Change < -0.0001d)
                    {
                        decliners += 1;
                    }
                    else
                    {
                        unchanged += 1;
                    }
                }
            }

            m_Constituents = constituents;
            m_Advancers = advancers;
            m_Decliners = decliners;
            m_Unchanged = unchanged;
            m_Turnover = turnover;
        }

        private void AppendDailyClose(double value)
        {
            if (!(value > FuturesIndexRules.kEpsilon))
            {
                return;
            }

            m_DailyCloses.Add(value);
            TrimHistory(m_DailyCloses, FuturesIndexRules.kDailyCloseLength);
        }

        private static void TrimHistory(List<double> series, int maxLength)
        {
            while (series.Count > maxLength)
            {
                series.RemoveAt(0);
            }
        }
    }
}
