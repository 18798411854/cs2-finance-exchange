using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **指数定投**（玩法 D，口径定稿 2026-11-06）—— 纯计算，不碰任何引擎状态。
    ///
    /// 为什么必须有它：模组里所有玩法都要求玩家**主动盯盘**，没有一条是"设好就不管"的。
    /// 缺这一条，普通玩家在游戏里没有低门槛的参与方式。
    ///
    /// 口径（每条都能被单测钉死）：
    ///
    /// ① **每 5 个游戏日扣一次定额**（<see cref="CycleDays"/>），买入按当日市价，对手盘走现有成交模型 ——
    ///    **不新增任何流动性来源**，所以钱只是从玩家现金变成持仓，守恒等式不变。
    /// ② **现金不足当日跳过并记原因**（<see cref="ShouldSkip"/>）：不透支、不欠账、不借贷。
    ///    这是这条玩法唯一的红线 —— 一旦允许透支，它就成了隐藏的杠杆，与两融规则打架。
    /// ③ **成本线必须给摊薄后的均价**（<see cref="AverageCost"/>），玩家看到的价值就是"我越跌越买摊了多少"。
    /// </summary>
    public static class DipRules
    {
        /// <summary>单标的定投（v1 口径，老存档缺 Mode 时的默认值）。</summary>
        public const string kModeSingle = "single";

        /// <summary>
        /// 全市场定投（v2）：按**大盘指数的同一套权重**买入全部成分股。
        ///
        /// 为什么权重不另起一套：玩家要的是"托底指数"，只有用指数自己的权重分配资金，
        /// 买入才对点位的影响与指数编制一致；自己按市值 / 等权重算一份，会与
        /// `MarketEngine.IndexWeightOf`（含单只 10% 上限与再分配）分叉。
        /// </summary>
        public const string kModeMarket = "market";

        /// <summary>扣款周期（游戏日）：5 天。太短会和日结挤在一起，太长没有"摊薄"的体感。</summary>
        public const int CycleDays = 5;

        /// <summary>单次金额上限（元）：防止玩家一次性把定投写成建仓工具。</summary>
        public const double kMaxAmountPerCycle = 50000000d;

        /// <summary>单次金额下限（元）：低于它一期买不到 1 份，界面会一直显示"无成交"像坏了。</summary>
        public const double kMinAmountPerCycle = 10000d;

        /// <summary>是否到了扣款日（距上次扣款满 CycleDays）。</summary>
        public static bool IsDueDay(int day, int lastBuyDay)
        {
            if (lastBuyDay <= 0)
            {
                return true;
            }

            return day - lastBuyDay >= CycleDays;
        }

        /// <summary>金额夹进合法区间；NaN/负数回落到 0（表示未设置，不自动买）。</summary>
        public static double ClampAmount(double amount)
        {
            if (double.IsNaN(amount) || amount < 0d)
            {
                return 0d;
            }

            if (amount > 0d && amount < kMinAmountPerCycle)
            {
                return kMinAmountPerCycle;
            }

            if (amount > kMaxAmountPerCycle)
            {
                return kMaxAmountPerCycle;
            }

            return amount;
        }

        /// <summary>要不要跳过这一期：现金不足或价格为 0（停牌/未上市）都跳过，绝不透支。</summary>
        public static bool ShouldSkip(double amount, double cash, double price, out string reason)
        {
            reason = string.Empty;

            if (amount <= 0d)
            {
                reason = "未设置定投金额";
                return true;
            }

            if (price <= 0d)
            {
                reason = "当日无有效价格";
                return true;
            }

            if (cash < amount)
            {
                reason = "现金不足（需 " + amount.ToString("0") + "，有 " + Math.Max(0d, cash).ToString("0") + "）";
                return true;
            }

            return false;
        }

        /// <summary>模式归一：未知 / 空串一律回落到单标的（老存档向后兼容，不抛异常）。</summary>
        public static string NormalizeMode(string mode)
        {
            return string.Equals(mode, kModeMarket, StringComparison.OrdinalIgnoreCase)
                ? kModeMarket
                : kModeSingle;
        }

        /// <summary>是否全市场模式。</summary>
        public static bool IsWholeMarket(string mode)
        {
            return string.Equals(mode, kModeMarket, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 把每期金额按权重拆到各标的（纯函数，便于单测钉死）。
        ///
        /// 规则：
        ///  · 权重和 &gt; 0 时按占比分配；权重未归一也能用（内部按和归一）；
        ///  · 权重全为 0 / 非有限值 ⇒ **等权**兜底（读档首拍指数权重尚未建立时仍能买）；
        ///  · 单个负权重 / NaN 视作 0，绝不出现负预算。
        /// 分配结果只是**预算上限**：每只再按整手向下取整，未用完的钱留在账上，不透支。
        /// </summary>
        public static double[] AllocateByWeight(double amount, IList<double> weights)
        {
            if (weights == null || weights.Count == 0)
            {
                return new double[0];
            }

            double[] results = new double[weights.Count];
            if (amount <= 0d)
            {
                return results;
            }

            double sum = 0d;
            for (int i = 0; i < weights.Count; i++)
            {
                double weight = weights[i];
                if (weight > 0d && !double.IsNaN(weight) && !double.IsInfinity(weight))
                {
                    sum += weight;
                }
            }

            if (sum <= 0d)
            {
                double equal = amount / (double)weights.Count;
                for (int i = 0; i < results.Length; i++)
                {
                    results[i] = equal;
                }

                return results;
            }

            for (int i = 0; i < weights.Count; i++)
            {
                double weight = weights[i];
                results[i] = weight > 0d && !double.IsNaN(weight) && !double.IsInfinity(weight)
                    ? amount * weight / sum
                    : 0d;
            }

            return results;
        }

        /// <summary>
        /// 预算能买到的**整手股数**（全市场模式用）：主板 100 股 / 成长板 200 股一手，
        /// 向下取整到整手；不足 1 手返回 0。与单标的路径的 `lots * lotShares` 同一口径。
        /// </summary>
        public static long WholeLotSharesFor(double amount, double price, int lotShares)
        {
            if (amount <= 0d || price <= 0d || lotShares <= 0)
            {
                return 0L;
            }

            double costPerLot = price * (double)lotShares;
            if (!(costPerLot > 0d) || double.IsInfinity(costPerLot))
            {
                return 0L;
            }

            double lots = Math.Floor(amount / costPerLot);
            if (lots < 1d)
            {
                return 0L;
            }

            // 金额上限 5,000 万，正常不会到这里；溢出时宁可不下单，也不产生负份额。
            if (lots > (double)long.MaxValue / (double)lotShares)
            {
                return 0L;
            }

            return (long)lots * (long)lotShares;
        }

        /// <summary>本拍买入份额（向下取整，不四舍五入：宁可少买也不产生"白拿份额"）。</summary>
        public static long SharesFor(double amount, double price)
        {
            if (amount <= 0d || price <= 0d)
            {
                return 0L;
            }

            long shares = (long)Math.Floor(amount / price);

            return shares > 0L ? shares : 0L;
        }

        /// <summary>摊薄后的均价。总份额为 0 时返回 0，界面按"尚未成交"处理。</summary>
        public static double AverageCost(double totalCost, long totalShares)
        {
            if (totalShares <= 0L || totalCost <= 0d)
            {
                return 0d;
            }

            return totalCost / (double)totalShares;
        }

        /// <summary>推进一期：成功返回买入份额并更新累计；失败只累加 skippedCount，不动钱。</summary>
        public static long Advance(DipPlan plan, int day, double cash, double price)
        {
            if (plan == null || !plan.Enabled)
            {
                return 0L;
            }

            if (!IsDueDay(day, plan.LastBuyDay))
            {
                return 0L;
            }

            string reason;
            double amount = ClampAmount(plan.AmountPerCycle);

            if (ShouldSkip(amount, cash, price, out reason))
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = reason;
                return 0L;
            }

            long shares = SharesFor(amount, price);

            if (shares <= 0L)
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = "金额买不到 1 份";
                return 0L;
            }

            plan.Shares += shares;
            plan.TotalCost += (double)shares * price;
            plan.AvgCost = AverageCost(plan.TotalCost, plan.Shares);
            plan.LastBuyDay = day;

            return shares;
        }
    }

    /// <summary>
    /// 定投的**只读视图行**（写快照用，字段名对齐 types.ts 的 DipRowView）。
    ///
    /// 两种模式（v2 起）：
    ///  · `single`：玩家指定**一只标的**（v1 口径）；
    ///  · `market`：按大盘指数的**同一套自由流通市值权重**买入全部成分股，供玩家托底指数。
    ///    每只按预算整手向下取整，不足 1 手的标的当期跳过；没花完的钱留在账上，不透支。
    ///    `AssetId` 为空，`Symbol` 由引擎填「全市场」。
    /// </summary>
    public sealed class DipRow
    {
        public string AssetId;
        public string Symbol;
        public bool Enabled;
        public double AmountPerCycle;
        public long Shares;
        public double TotalCost;
        public double AvgCost;
        public int LastBuyDay;
        public int SkippedCount;
        public string LastSkipReason;
        public int CycleDays;

        /// <summary>定投模式：`single` = 单标的，`market` = 全市场（按指数权重）。</summary>
        public string Mode;

        /// <summary>当前可买成分股数量（全市场模式展示用；单标的模式为 0）。</summary>
        public int ConstituentCount;

        /// <summary>上期实际买入的标的数量（全市场模式）。</summary>
        public int LastBoughtCount;

        /// <summary>上期实际投入金额（全市场模式：整手向下取整后的真实花费）。</summary>
        public double LastSpent;

        public DipRow()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            LastSkipReason = string.Empty;
            CycleDays = 5;
            Mode = DipRules.kModeSingle;
        }
    }

    /// <summary>定投计划（引擎侧持有；只增字段即向后兼容）。</summary>
    public class DipPlan
    {
        /// <summary>定投标的（v1 = 单只真实标的；全市场模式为空串）。</summary>
        public string AssetId = string.Empty;

        /// <summary>
        /// 定投模式：`single` / `market`。老存档没有这个字段 ⇒ 反序列化后为 null ⇒
        /// 由 <see cref="DipRules.NormalizeMode"/> 归一成单标的（不升 schema）。
        /// </summary>
        public string Mode = DipRules.kModeSingle;

        public bool Enabled;
        public double AmountPerCycle;
        public long Shares;
        public double TotalCost;
        public double AvgCost;
        public int LastBuyDay;
        public int SkippedCount;
        public string LastSkipReason = string.Empty;

        /// <summary>上期实际买入的标的数量（全市场模式；单标的成功时为 1）。</summary>
        public int LastBoughtCount;

        /// <summary>上期实际投入金额（全市场模式是整手取整后的真实花费，可能小于每期金额）。</summary>
        public double LastSpent;
    }
}
