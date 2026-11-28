using System;
using System.Collections.Generic;
using System.Globalization;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 股本事件方向：<see cref="None"/> = 无事 / <see cref="Offering"/> = 增发（股本增加）/
    /// <see cref="Buyback"/> = 回购注销（股本减少）。
    /// </summary>
    public static class CapitalActionKind
    {
        /// <summary>无事件（状态字段的"从未发生"取值）。</summary>
        public const int None = 0;

        /// <summary>增发（定向 / 公开增发，股本扩大）。</summary>
        public const int Offering = 1;

        /// <summary>回购注销（股本缩小）。</summary>
        public const int Buyback = 2;

        /// <summary>方向的中文名（公告 / 界面文案用）。</summary>
        public static string Name(int kind)
        {
            if (kind == Offering)
            {
                return "增发";
            }

            if (kind == Buyback)
            {
                return "回购注销";
            }

            return "无";
        }
    }

    /// <summary>
    /// **上市公司增发（定向 / 公开增发）与回购注销**的全部阈值、常量与纯判定。
    ///
    /// 参照 A 股真实规则，并按游戏节奏缩放：
    /// <list type="table">
    /// <item><description>
    /// <b>增发</b>：向特定对象（定向增发）或不特定对象（公开增发）发行新股 ⇒ 股本扩大、
    /// 每股收益被摊薄；发行价按市价**折价**（真实定增常见 8 折 ~ 9.5 折）。
    /// 游戏内：增发比例 5%~20%，增发价 = 现价 × 85%~95%，其中 20% 计入"增发限售"（15 个游戏日）。
    /// </description></item>
    /// <item><description>
    /// <b>回购注销</b>：公司用自有资金回购股份并注销 ⇒ 股本缩小、每股价值提升；
    /// A 股回购注销的比例通常 1%~10%（大额回购罕见）。游戏内取 2%~10%，
    /// 并且**不得超过自由流通股本的 30%**（不能把市场上流通的股票一把抽干）。
    /// </description></item>
    /// </list>
    ///
    /// ⚠️ **为什么频率必须缩放**：真实 A 股一年有几百起增发 / 回购，而本模组
    /// **1 个游戏年只有 12 天**（1 天 = 1 个月）。照抄真实频次的话，玩家每天都看到
    /// 五六家公司改股本，"增发/回购"就变成了噪声而不是事件。因此收敛成
    /// 「每 12 游戏日（= 1 游戏年）全市场最多 3 次」。
    ///
    /// ⚠️ 本文件只放**纯规则**（与 <see cref="ListingRules"/> / <see cref="AbnormalMoveRules"/> 同风格，
    /// 可单测）：不读行情、不写状态、不改股本。落地（改 Shares / RestrictedShares / 写公告 /
    /// 打价格冲击）全部在 <c>ExchangeStore.SettleCapitalActions</c>。
    ///
    /// ⚠️ 本模组**没有**"资金需求 / 净资产 / 每股收益"这些财务指标（游戏化的市值口径，
    /// 见 <see cref="MarketAsset.MarketCap"/> 的注释）。因此"高估 / 低估"一律用
    /// <see cref="MarketAsset.BasePrice"/>（基期价 = 标的创建时的价格）做锚：
    /// 现价 &gt; 基期价 × 2 ⇒ 高估（融资意愿强）；现价 &lt; 基期价 × 0.7 ⇒ 低估（护盘意愿强）。
    /// </summary>
    public static class CapitalActionRules
    {
        // ========================= 频率控制（玩家强调"不要过于频繁"）=========================

        /// <summary>
        /// 同一只标的的**任意方向**事件之间的最小间隔（游戏日）= **20**。
        ///
        /// 真实 A 股：定增从董事会预案到发行完成通常 6~12 个月，同一家公司一年做一次增发已算频繁。
        /// 游戏 1 年 12 天 ⇒ 20 天 ≈ 1.7 个游戏年，足够让玩家"记住上一次"，又不会永远轮不到。
        /// </summary>
        public const int MinDaysBetweenActions = 20;

        /// <summary>全市场**每游戏日**最多触发次数 = **1**（增发 + 回购合计）。</summary>
        public const int MaxActionsPerDay = 1;

        /// <summary>全市场**每游戏年**（= 12 游戏日）最多触发次数 = **3**。</summary>
        public const int MaxActionsPerYear = 3;

        /// <summary>
        /// 一个游戏年的天数 = **12**（CS2 日历：1 天 = 1 个月）。
        /// 只用于"每 12 游戏日 ≤ 3 次"的滚动窗口，不改时钟。
        /// </summary>
        public const int GameDaysPerYear = 12;

        /// <summary>公告 / 诊断记录最多保留条数（与 <c>AbnormalMoveThresholds.MaxRecords</c> 同量级）。</summary>
        public const int MaxRecords = 60;

        // ========================= ① 增发（Shares 增加）=========================

        /// <summary>增发比例下限 = 总股本的 **5%**。</summary>
        public const double OfferingFractionMin = 0.05d;

        /// <summary>增发比例上限 = 总股本的 **20%**。</summary>
        public const double OfferingFractionMax = 0.20d;

        /// <summary>增发价下限 = 现价的 **85%**（折价发行，A 股定增常见 8 折 ~ 9.5 折）。</summary>
        public const double OfferingDiscountMin = 0.85d;

        /// <summary>增发价上限 = 现价的 **95%**。</summary>
        public const double OfferingDiscountMax = 0.95d;

        /// <summary>
        /// 触发条件 (a) 的**上涨倍数**：股价 ≥ 基期价 × **1.5**（"发行价"用基期价代替 ——
        /// 本模组没有真实发行价字段，基期价就是"标的创建时的价格"，
        /// 见 <see cref="MarketAsset.BasePrice"/>；对本地上市公司它恰好就等于上市时的建议发行价）。
        /// </summary>
        public const double OfferingRallyRatio = 1.5d;

        /// <summary>
        /// 触发条件 (a) 的**连续上涨日数** = **10**（融资意愿强：股价持续走强，公司择机发行）。
        /// </summary>
        public const int OfferingRallyDays = 10;

        /// <summary>
        /// 触发条件 (b) 的**高估倍数**：现价 &gt; 基期价 × **2**。
        ///
        /// 真实口径是"公司资金需求高"，本模组没有这个指标（见类型注释），
        /// 因此用"股价高估"替代 —— 估值越高，发新股越划算，融资意愿越强。
        /// </summary>
        public const double OfferingOvervalueRatio = 2d;

        /// <summary>增发新股中计入**增发限售**的比例 = **20%**（真实定增锁定期 6 个月 / 18 个月）。</summary>
        public const double OfferingRestrictedFraction = 0.20d;

        /// <summary>增发限售的锁定期 = **15 个游戏日**（真实 6 个月 ⇒ 游戏 1 天 = 1 个月，取半个月档）。</summary>
        public const int OfferingLockDays = 15;

        /// <summary>
        /// 增发的**短期抛压**（herd 脉冲，负 = 折价抛压）：折价发行 ⇒ 老股东被摊薄 ⇒ 卖压。
        /// 复用 <c>MarketEngine.NoteRiskShock</c> 的既有 0.88/tick 衰减机制，**不新造冲击系统**。
        /// 量级小于小额解禁（-0.06），因为摊薄是"温和利空"，不是"供给洪水"。
        /// </summary>
        public const double OfferingHerdImpulse = -0.05d;

        // ========================= ② 回购注销（Shares 减少）=========================

        /// <summary>回购注销比例下限 = 总股本的 **2%**。</summary>
        public const double BuybackFractionMin = 0.02d;

        /// <summary>
        /// 玩家「提议」公司行动的比例下限（百分比，含端点）。
        /// 取 5% 是因为**增发**本身有 5% 的下限（OfferingFractionMin）：
        /// 下限若低于 5%，同一套界面在增发上会变成「点了必被拒」。
        /// </summary>
        public const double kPlayerFractionMinPercent = 5d;

        /// <summary>玩家提议比例上限（百分比），与 AI 比例上限同口径。</summary>
        public const double kPlayerFractionMaxPercent = 10d;

        /// <summary>回购注销比例上限 = 总股本的 **10%**。</summary>
        public const double BuybackFractionMax = 0.10d;

        /// <summary>
        /// 回购比例的**硬上限**：不得超过自由流通股本的 **30%**。
        /// 否则一次 10% 的回购就能把市场上流通的股票抽掉一大截 ⇒ 可买量瞬间归零。
        /// </summary>
        public const double BuybackMaxFreeFloatFraction = 0.30d;

        /// <summary>触发条件 (a) 的**低估倍数**：现价 &lt; 基期价 × **0.7**。</summary>
        public const double BuybackUndervalueRatio = 0.70d;

        /// <summary>触发条件 (b) 的**连续下跌日数** = **15**。</summary>
        public const int BuybackDeclineDays = 15;

        /// <summary>触发条件 (b) 的**累计跌幅**（%）= **25**（连续下跌 15 日且累计跌超 25%）。</summary>
        public const double BuybackDeclinePercent = 25d;

        /// <summary>
        /// 回购的**短期正向冲击**（herd 脉冲，正 = 护盘信号）：注销股本 ⇒ 每股价值提升。
        /// </summary>
        public const double BuybackHerdImpulse = 0.06d;

        // ========================= 判定（纯函数）=========================

        /// <summary>
        /// 是否满足**增发**触发条件（满足其一）：
        /// <list type="number">
        /// <item><description>(a) 现价 ≥ 基期价 × 1.5 **且** 连续上涨 ≥ 10 日；</description></item>
        /// <item><description>(b) 现价 &gt; 基期价 × 2（高估替代"资金需求高"）。</description></item>
        /// </list>
        /// </summary>
        public static bool MeetsOffering(CapitalActionInput input)
        {
            if (input == null || !input.Applies)
            {
                return false;
            }

            double basePrice = input.BasePrice;
            if (!(basePrice > 0.0001d) || !(input.Price > 0d))
            {
                return false;
            }

            double ratio = input.Price / basePrice;

            // (a) 融资意愿强：股价已显著高于发行价 + 连续 10 日上涨（趋势确认）。
            if (ratio >= CapitalActionRules.OfferingRallyRatio
                && input.UpStreak >= CapitalActionRules.OfferingRallyDays)
            {
                return true;
            }

            // (b) 高估：现价 > 基期价 × 2（"资金需求高"的替代口径，见类型注释）。
            return ratio > CapitalActionRules.OfferingOvervalueRatio;
        }

        /// <summary>
        /// 是否满足**回购注销**触发条件（满足其一）：
        /// <list type="number">
        /// <item><description>(a) 现价 &lt; 基期价 × 0.7（低估）；</description></item>
        /// <item><description>(b) 连续下跌 ≥ 15 日 **且** 累计跌幅 &gt; 25%。</description></item>
        /// </list>
        /// </summary>
        public static bool MeetsBuyback(CapitalActionInput input)
        {
            if (input == null || !input.Applies)
            {
                return false;
            }

            double basePrice = input.BasePrice;
            if (!(basePrice > 0.0001d) || !(input.Price > 0d))
            {
                return false;
            }

            double ratio = input.Price / basePrice;

            // (a) 低估：现价 < 基期价 × 0.7（护盘意愿强）。
            if (ratio < CapitalActionRules.BuybackUndervalueRatio)
            {
                return true;
            }

            // (b) 长期阴跌：连续 15 日下跌且累计跌幅 > 25%。
            if (input.DownStreak >= CapitalActionRules.BuybackDeclineDays)
            {
                double start = input.StreakStartPrice;
                if (start > 0.0001d)
                {
                    double dropPercent = (start - input.Price) / start * 100d;
                    if (dropPercent > CapitalActionRules.BuybackDeclinePercent)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// 信号强度（0..∞，用于"全市场同一天只触发 1 次"时挑最极端的那一只）。
        /// = |现价 / 基期价 − 1|，即"离基期价有多远"。没有基期价时返回 0。
        /// </summary>
        public static double SignalStrength(CapitalActionInput input)
        {
            if (input == null || !(input.BasePrice > 0.0001d) || !(input.Price > 0d))
            {
                return 0d;
            }

            double deviation = Math.Abs(input.Price / input.BasePrice - 1d);
            return IsFinite(deviation) ? deviation : 0d;
        }

        /// <summary>增发比例：把 [0,1) 的随机滚数线性映射到 **5% ~ 20%**。</summary>
        public static double OfferingFraction(double roll)
        {
            double clamped = Clamp01(roll);
            return CapitalActionRules.OfferingFractionMin
                + (CapitalActionRules.OfferingFractionMax - CapitalActionRules.OfferingFractionMin) * clamped;
        }

        /// <summary>增发价 = 现价 × **85% ~ 95%**（折价发行）。</summary>
        public static double OfferingPrice(double price, double roll)
        {
            if (!(price > 0d))
            {
                return 0d;
            }

            double clamped = Clamp01(roll);
            double factor = CapitalActionRules.OfferingDiscountMin
                + (CapitalActionRules.OfferingDiscountMax - CapitalActionRules.OfferingDiscountMin) * clamped;
            return price * factor;
        }

        /// <summary>增发新股数（股，向下取整，至少 1 股；总股本无效时返回 0）。</summary>
        public static double OfferingSharesToIssue(double totalShares, double fraction)
        {
            if (!(totalShares > 0d) || !(fraction > 0d))
            {
                return 0d;
            }

            double issued = Math.Floor(totalShares * fraction);
            return issued >= 1d ? issued : 1d;
        }

        /// <summary>增发新股中计入"增发限售"的股数（向下取整）= 新增股数 × 20%。</summary>
        public static double OfferingRestrictedPart(double issuedShares)
        {
            if (!(issuedShares > 0d))
            {
                return 0d;
            }

            double locked = Math.Floor(issuedShares * CapitalActionRules.OfferingRestrictedFraction);
            return locked > 0d ? locked : 0d;
        }

        /// <summary>
        /// 回购注销股数（股，向下取整）：min(总股本 × 比例, **自由流通股本 × 30%**, **可扣的市民/机构持仓**)，
        /// 并且**不超过自由流通股本**（否则自由流通会变成负数）。
        ///
        /// 为什么要吃 <paramref name="cancellableShares"/>：回购注销必须从"卖给公司的人"账上扣
        ///（父级裁决 ④：市民 / 机构持仓不足时只注销能扣到的部分，夹到 0，绝不留负数）。
        /// </summary>
        public static double BuybackSharesToCancel(
            double totalShares,
            double freeFloatShares,
            double fraction,
            double cancellableShares)
        {
            if (!(totalShares > 1d) || !(freeFloatShares > 0d) || !(fraction > 0d))
            {
                return 0d;
            }

            double byTotal = Math.Floor(totalShares * fraction);
            double byFreeFloat = Math.Floor(freeFloatShares * CapitalActionRules.BuybackMaxFreeFloatFraction);
            double byHolders = cancellableShares > 0d ? Math.Floor(cancellableShares) : 0d;

            double shares = byTotal;
            if (byFreeFloat < shares)
            {
                shares = byFreeFloat;
            }

            if (byHolders < shares)
            {
                shares = byHolders;
            }

            if (shares > freeFloatShares)
            {
                shares = Math.Floor(freeFloatShares);
            }

            return shares > 0d ? shares : 0d;
        }

        /// <summary>回购比例：把 [0,1) 的随机滚数线性映射到 **2% ~ 10%**。</summary>
        public static double BuybackFraction(double roll)
        {
            double clamped = Clamp01(roll);
            return CapitalActionRules.BuybackFractionMin
                + (CapitalActionRules.BuybackFractionMax - CapitalActionRules.BuybackFractionMin) * clamped;
        }

        // ========================= 频率闸门（纯函数）=========================

        /// <summary>同股间隔闸门：上一次事件日在 <see cref="MinDaysBetweenActions"/> 天内 ⇒ 不许再触发。</summary>
        public static bool PassesPerAssetGate(int lastActionDay, int dayIndex)
        {
            if (lastActionDay < 0)
            {
                return true;
            }

            return dayIndex - lastActionDay >= CapitalActionRules.MinDaysBetweenActions;
        }

        /// <summary>全市场每日闸门：今天已经触发过一次 ⇒ 不许再触发。</summary>
        public static bool PassesPerDayGate(int lastMarketActionDay, int dayIndex)
        {
            return lastMarketActionDay < 0 || dayIndex != lastMarketActionDay;
        }

        /// <summary>全市场滚动窗口内的触发次数（= <c>dayIndex - actionDay &lt; window</c> 的天数）。</summary>
        public static int CountInWindow(IEnumerable<int> actionDays, int dayIndex, int windowDays)
        {
            if (actionDays == null || windowDays <= 0)
            {
                return 0;
            }

            int count = 0;
            foreach (int actionDay in actionDays)
            {
                if (actionDay >= 0 && dayIndex - actionDay < windowDays)
                {
                    count += 1;
                }
            }

            return count;
        }

        /// <summary>全年（12 游戏日滚动窗口）闸门：窗口内已满 3 次 ⇒ 不许再触发。</summary>
        public static bool PassesYearGate(IEnumerable<int> actionDays, int dayIndex)
        {
            return CapitalActionRules.CountInWindow(
                actionDays, dayIndex, CapitalActionRules.GameDaysPerYear) < CapitalActionRules.MaxActionsPerYear;
        }

        /// <summary>
        /// **确定性伪随机**滚数（[0,1)，由 assetId + 游戏日 + 盐派生）。
        ///
        /// 为什么不用 <see cref="Random"/>：本模组的状态全部随存档往返，
        /// 一个"没有存盘的骰子"会让读档后的结果与玩家看到的不一致。
        /// 用 assetId + 游戏日哈希 ⇒ **同一存档重读得到同一结果**，
        /// 同时"哪一天哪只股票抽到多少比例"对玩家仍然完全不可预测。
        /// </summary>
        public static double Roll(string assetId, int dayIndex, int salt)
        {
            string key = (assetId ?? string.Empty) + "|" + dayIndex.ToString(CultureInfo.InvariantCulture)
                + "|" + salt.ToString(CultureInfo.InvariantCulture);
            return HashToUnit(key);
        }

        /// <summary>FNV-1a 32 位哈希 → [0,1)。空串也能给出稳定值。</summary>
        public static double HashToUnit(string text)
        {
            unchecked
            {
                uint hash = 2166136261u;
                if (text != null)
                {
                    for (int i = 0; i < text.Length; i++)
                    {
                        hash ^= text[i];
                        hash *= 16777619u;
                    }
                }

                return hash / 4294967296d;
            }
        }

        // ========================= 公告文案（纯字符串）=========================

        /// <summary>
        /// 增发公告：「XX 公司增发 A 股 X 万股，增发价 Y 元，总股本由 A 增至 B」。
        /// 文案**必须**包含"总股本由 … 增至 …"，玩家一眼能对上股本变化的数字。
        /// </summary>
        public static string BuildOfferingText(string name, double issuedShares, double price, double sharesBefore, double sharesAfter)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} 公司增发 A 股 {1:0.##} 万股，增发价 {2:0.##} 元，总股本由 {3:0.##} 万股增至 {4:0.##} 万股",
                string.IsNullOrEmpty(name) ? "该公司" : name,
                issuedShares / 10000d,
                price,
                sharesBefore / 10000d,
                sharesAfter / 10000d);
        }

        /// <summary>
        /// 回购公告：「XX 公司回购并注销 X 万股，总股本由 A 减至 B」。
        /// </summary>
        public static string BuildBuybackText(string name, double cancelledShares, double price, double sharesBefore, double sharesAfter)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} 公司回购并注销 {1:0.##} 万股，回购价 {2:0.##} 元，总股本由 {3:0.##} 万股减至 {4:0.##} 万股",
                string.IsNullOrEmpty(name) ? "该公司" : name,
                cancelledShares / 10000d,
                price,
                sharesBefore / 10000d,
                sharesAfter / 10000d);
        }

        /// <summary>
        /// 推进**连续上涨 / 连续下跌**计数器（每日收盘调用一次）。
        ///
        /// 口径：与**上一日收盘**比。上涨 ⇒ UpStreak +1、DownStreak 归零；
        /// 下跌 ⇒ DownStreak +1、UpStreak 归零；平盘 ⇒ 两个计数都归零（趋势被打断）。
        /// <see cref="CapitalActionAssetStateData.StreakStartPrice"/> 记录当前这一段趋势的**起点价**，
        /// 供"连续 15 日下跌且累计跌幅 &gt; 25%"使用。
        /// </summary>
        public static void AdvanceStreak(CapitalActionAssetStateData entry, double close)
        {
            if (entry == null || !(close > 0d) || !IsFinite(close))
            {
                return;
            }

            double previous = entry.LastClose;
            entry.LastClose = close;

            if (!(previous > 0.0001d))
            {
                // 第一天：只有基准，不算涨跌。
                entry.UpStreak = 0;
                entry.DownStreak = 0;
                entry.StreakStartPrice = close;
                return;
            }

            if (close > previous)
            {
                if (entry.UpStreak == 0)
                {
                    entry.StreakStartPrice = previous;
                }

                entry.UpStreak += 1;
                entry.DownStreak = 0;
            }
            else if (close < previous)
            {
                if (entry.DownStreak == 0)
                {
                    entry.StreakStartPrice = previous;
                }

                entry.DownStreak += 1;
                entry.UpStreak = 0;
            }
            else
            {
                entry.UpStreak = 0;
                entry.DownStreak = 0;
                entry.StreakStartPrice = close;
            }
        }

        private static double Clamp01(double value)
        {
            if (double.IsNaN(value) || value <= 0d)
            {
                return 0d;
            }

            return value >= 1d ? 1d : value;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }

    /// <summary>
    /// 判定"这只标的今天该不该做股本事件"的**纯数据输入**（由 ExchangeStore 组装）。
    /// </summary>
    public sealed class CapitalActionInput
    {
        public string AssetId;
        public string Symbol;

        /// <summary>现价（= 当日收盘，日结时刻）。</summary>
        public double Price;

        /// <summary>基期价（= 标的创建时的价格，本地公司 = 上市建议发行价）。</summary>
        public double BasePrice;

        /// <summary>总股本（股）。</summary>
        public double TotalShares;

        /// <summary>限售股（股）。</summary>
        public double RestrictedShares;

        /// <summary>自由流通股本（股）= 总股本 − 限售股。</summary>
        public double FreeFloatShares;

        /// <summary>连续上涨日数（由 <see cref="CapitalActionRules.AdvanceStreak"/> 维护）。</summary>
        public int UpStreak;

        /// <summary>连续下跌日数。</summary>
        public int DownStreak;

        /// <summary>当前这一段趋势的起点价。</summary>
        public double StreakStartPrice;

        /// <summary>是否可参与（股票 / 未退市 / 股本已知 / 未停牌）。</summary>
        public bool Applies;

        public CapitalActionInput()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>
    /// 一次股本事件的**执行计划**（纯数据，落地前算好）：
    /// <see cref="Fraction"/> 是"占总股本的比例"（断言①②⑤都要验它在区间内）。
    /// </summary>
    public sealed class CapitalActionPlan
    {
        /// <summary>方向（<see cref="CapitalActionKind"/>）。</summary>
        public int Kind;

        /// <summary>占总股本的比例（0..1）。增发 5%~20% / 回购 2%~10%。</summary>
        public double Fraction;

        /// <summary>增发新股数 或 回购注销股数（股）。</summary>
        public double Shares;

        /// <summary>增发价 / 回购价（元）。</summary>
        public double Price;

        /// <summary>信号强度（用于全市场同日择优，见 <see cref="CapitalActionRules.SignalStrength"/>）。</summary>
        public double Strength;
    }

    /// <summary>
    /// 单只标的的股本事件**状态**（随存档往返：触发间隔计数器必须保留，断言⑬）。
    /// </summary>
    [Serializable]
    public sealed class CapitalActionAssetStateData
    {
        public string AssetId;
        public string Symbol;

        /// <summary>最近一次事件的游戏日（-1 = 从未触发）；<c>day - this >= 20</c> 才允许下一次。</summary>
        public int LastActionDay = -1;

        /// <summary>最近一次事件的方向（<see cref="CapitalActionKind"/>）。</summary>
        public int LastKind = CapitalActionKind.None;

        /// <summary>累计事件次数（诊断用）。</summary>
        public int ActionCount;

        /// <summary>连续上涨日数（触发条件 (a)）。</summary>
        public int UpStreak;

        /// <summary>连续下跌日数（触发条件 (b)）。</summary>
        public int DownStreak;

        /// <summary>当前趋势段的起点价（连续下跌的累计跌幅用它算）。</summary>
        public double StreakStartPrice;

        /// <summary>上一日收盘价（推进计数器用；不参与任何算式）。</summary>
        public double LastClose;

        /// <summary>最近一次事件的公告文案（镜像到 <see cref="MarketAsset.CapitalActionNotice"/>）。</summary>
        public string LastNotice;

        public CapitalActionAssetStateData()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            LastNotice = string.Empty;
        }
    }

    /// <summary>
    /// 一条**股本事件公告**（进公告列表，随存档往返；比 <see cref="AbnormalMoveRecord"/> 多带股本前后值，
    /// 因为玩家最关心的就是"总股本从多少变成多少"）。
    /// </summary>
    [Serializable]
    public sealed class CapitalActionRecord
    {
        /// <summary>发布时的游戏日。</summary>
        public int DayIndex;

        /// <summary>发布时的市场 revision。</summary>
        public int Revision;

        public string AssetId;
        public string Symbol;

        /// <summary>方向（<see cref="CapitalActionKind"/>）。</summary>
        public int Kind;

        /// <summary>占总股本的比例（0..1）。</summary>
        public double Fraction;

        /// <summary>增发新股数 / 回购注销股数（股）。</summary>
        public double Shares;

        /// <summary>增发价 / 回购价（元）。</summary>
        public double Price;

        /// <summary>事件前的总股本（股）。</summary>
        public double SharesBefore;

        /// <summary>事件后的总股本（股）。</summary>
        public double SharesAfter;

        /// <summary>事件后的限售股（股）。</summary>
        public double RestrictedAfter;

        /// <summary>事件后的自由流通股本（股）。</summary>
        public double FreeFloatAfter;

        /// <summary>公告正文（中文，可直接显示）。</summary>
        public string Text;

        /// <summary>
        /// 本次事件注入的**情绪脉冲**（herd）：增发为负（折价 ⇒ 抛压），回购为正（护盘信号）。
        /// 落在这里是为了让"市场反应"可以被**事后核对**（断言④）：脉冲本身走的是
        /// <c>MarketEngine.NoteRiskShock</c> 的既有衰减通道，不存盘（几十拍内自然归零）。
        /// </summary>
        public double Impulse;

        public CapitalActionRecord()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Text = string.Empty;
        }
    }

    /// <summary>
    /// 股本事件的**整块存档状态**（挂在 <see cref="ExchangeStateData"/> 上）。
    /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档回落空状态（不升 schema，与 Merger / AbnormalMoves 同口径）。
    /// </summary>
    [Serializable]
    public sealed class CapitalActionStateData
    {
        /// <summary>最近一次已完成结算的游戏日（-1 = 从未结算）。内部"同日只跑一次"保护。</summary>
        public int LastSettledDay = -1;

        /// <summary>全市场最近一次触发事件的游戏日（-1 = 从未）。"每游戏日最多 1 次"用它。</summary>
        public int LastMarketActionDay = -1;

        /// <summary>全市场触发日滚动窗口（"每 12 游戏日最多 3 次"用它；只保留最近一个年度的）。</summary>
        public List<int> RecentActionDays;

        /// <summary>每标的的股本事件状态（间隔计数器 / 连续涨跌日数）。</summary>
        public List<CapitalActionAssetStateData> Assets;

        /// <summary>公告记录（旧 → 新）。</summary>
        public List<CapitalActionRecord> Records;

        public CapitalActionStateData()
        {
            RecentActionDays = new List<int>();
            Assets = new List<CapitalActionAssetStateData>();
            Records = new List<CapitalActionRecord>();
        }

        /// <summary>读档后归一：旧档缺字段（null）时补空表，绝不抛异常。</summary>
        public void EnsureInitialized()
        {
            if (RecentActionDays == null)
            {
                RecentActionDays = new List<int>();
            }

            if (Assets == null)
            {
                Assets = new List<CapitalActionAssetStateData>();
            }

            if (Records == null)
            {
                Records = new List<CapitalActionRecord>();
            }

            for (int i = 0; i < Assets.Count; i++)
            {
                CapitalActionAssetStateData entry = Assets[i];
                if (entry != null && entry.AssetId == null)
                {
                    entry.AssetId = string.Empty;
                }

                if (entry != null && entry.Symbol == null)
                {
                    entry.Symbol = string.Empty;
                }

                if (entry != null && entry.LastNotice == null)
                {
                    entry.LastNotice = string.Empty;
                }
            }

            for (int i = 0; i < Records.Count; i++)
            {
                CapitalActionRecord record = Records[i];
                if (record != null && record.Text == null)
                {
                    record.Text = string.Empty;
                }
            }
        }

        /// <summary>按 assetId 取（或新建）一只标的的状态条目。</summary>
        public CapitalActionAssetStateData EnsureAsset(string assetId, string symbol)
        {
            this.EnsureInitialized();
            if (string.IsNullOrEmpty(assetId))
            {
                return null;
            }

            for (int i = 0; i < Assets.Count; i++)
            {
                CapitalActionAssetStateData entry = Assets[i];
                if (entry != null && string.Equals(entry.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(entry.Symbol) && !string.IsNullOrEmpty(symbol))
                    {
                        entry.Symbol = symbol;
                    }

                    return entry;
                }
            }

            CapitalActionAssetStateData created = new CapitalActionAssetStateData();
            created.AssetId = assetId;
            created.Symbol = symbol == null ? string.Empty : symbol;
            Assets.Add(created);
            return created;
        }

        /// <summary>只裁剪滚动窗口里已经过期的日号（保留 1 个年度即可）。</summary>
        public void PruneRecentDays(int dayIndex)
        {
            this.EnsureInitialized();
            for (int i = RecentActionDays.Count - 1; i >= 0; i--)
            {
                if (RecentActionDays[i] < 0
                    || dayIndex - RecentActionDays[i] >= CapitalActionRules.GameDaysPerYear)
                {
                    RecentActionDays.RemoveAt(i);
                }
            }
        }
    }
}
