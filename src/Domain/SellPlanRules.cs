using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **分批出货**（玩法 B，口径定稿 2026-11-06）—— 纯计算，不碰任何引擎状态。
    ///
    /// 为什么必须有它：模组现在的卖单是"一次全成交"，于是重仓玩家永远看不到
    /// "我的量太大，会把价格打穿"这件事 —— 而这是真实市场里最大的那条约束。
    ///
    /// 口径（每条都能被单测钉死）：
    ///
    /// ① **可卖基数必须先扣掉锁定股数**（<see cref="SellableShares"/>）。
    ///    领域层已有 5% 持股锁定（<c>AbnormalMoveRules</c> 的 SevereLockDays），
    ///    若不扣，界面会给出一个永远达不成的"清仓天数"——那是假承诺，比没有更糟。
    /// ② **单日成交上限 = 当日成交量 × 玩家设定的比例**（<see cref="ClampDayCapPercent"/> 夹在 5%~25%），
    ///    下限保底 1 股（<see cref="kMinSharesPerFill"/>）：否则冷门标的会算出 0 股、卖单卡死。
    /// ③ **未成交部分滚存到次日**，不额外冻结：同一批股不能既在锁定里、又在两个卖单里。
    ///
    /// ⚠️ 这里**不产生任何新资金**：拆单只是把同一笔卖出延后到几个交易日，
    /// 所以守恒等式与一次性卖出完全相同 —— 这也是本玩法可以只加规则层就上线的原因。
    /// </summary>
    public static class SellPlanRules
    {
        /// <summary>默认单日卖出不超过当日成交量的 10%。</summary>
        public const double kDefaultDayCapPercent = 10.0d;

        /// <summary>比例下限 5%：再低就变成"永远卖不完"，玩家会当成 bug。</summary>
        public const double kMinDayCapPercent = 5.0d;

        /// <summary>比例上限 25%：高于它就等价于一次性砸盘，玩法失去意义（也避免与既有大额成交规则重复计费）。</summary>
        public const double kMaxDayCapPercent = 25.0d;

        /// <summary>每次至少成交 1 股（防止冷门标的算出 0 而卡死）。</summary>
        public const long kMinSharesPerFill = 1L;

        /// <summary>界面最多展示多少条在途卖单（cap 理由：超过 12 条玩家已经在同时管理 12 个计划，面板放不下）。</summary>
        public const int kMaxRows = 12;

        /// <summary>把玩家设定的比例夹进合法区间；NaN / 负数一律回落到默认值。</summary>
        public static double ClampDayCapPercent(double percent)
        {
            if (double.IsNaN(percent) || percent <= 0d)
            {
                return kDefaultDayCapPercent;
            }

            if (percent < kMinDayCapPercent)
            {
                return kMinDayCapPercent;
            }

            if (percent > kMaxDayCapPercent)
            {
                return kMaxDayCapPercent;
            }

            return percent;
        }

        /// <summary>
        /// ⚠️ **可卖量的权威实现在 <c>BlockHolderLockRules</c>**（2026-11-06 复核）：它已经有
        /// <c>SellableShares</c> / <c>ClampToUnlocked</c>（四个卖出入口共用的收口）/
        /// <c>LockedSellReason</c>（拒绝文案，不许另写）。本类**不导出同名 API**，
        /// 免得又出现第二份"可卖量"实现让人选错。
        ///
        /// 但**守恒必须在本层也成立**：<see cref="Advance"/> 收一个 <c>lockedShares</c>，
        /// 含义是「本计划剩余股数里处于锁定的部分」，成交时先扣掉它 ——
        /// 否则锁定期内还能按计划卖，5% 锁定形同虚设（这条是硬断言，别为通过去改实现）。
        /// 两层的分工：BlockHolderLockRules 管**持仓级**可卖量（真实能卖多少），
        /// 本类管**计划级**节奏（这批卖单今天最多出多少）。
        /// </summary>

        /// <summary>本拍计划成交量：min(剩余要卖, max(1, 当日成交量 × 比例))。</summary>
        public static long PlannedFill(long dayVolume, double dayCapPercent, long remainingShares)
        {
            if (remainingShares <= 0L)
            {
                return 0L;
            }

            double pct = ClampDayCapPercent(dayCapPercent);
            long byVolume = dayVolume > 0L
                ? (long)Math.Floor((double)dayVolume * pct / 100d)
                : 0L;

            if (byVolume < kMinSharesPerFill)
            {
                byVolume = kMinSharesPerFill;
            }

            return byVolume > remainingShares ? remainingShares : byVolume;
        }

        /// <summary>
        /// 预计还需几个游戏日清仓。<paramref name="avgDailyVolume"/> <= 0 时返回 -1，
        /// 界面必须按"暂时无法成交"处理而不是显示 -1 天（成交量为 0 是真实状态，不是错误）。
        /// </summary>
        public static int EstimatedDays(long remainingShares, long avgDailyVolume, double dayCapPercent)
        {
            if (remainingShares <= 0L)
            {
                return 0;
            }

            if (avgDailyVolume <= 0L)
            {
                return -1;
            }

            double pct = ClampDayCapPercent(dayCapPercent);
            double perDay = (double)avgDailyVolume * pct / 100d;

            if (perDay < (double)kMinSharesPerFill)
            {
                perDay = (double)kMinSharesPerFill;
            }

            return (int)Math.Ceiling((double)remainingShares / perDay);
        }

        /// <summary>
        /// 推进一拍：成交并滚存剩余，返回本拍成交量。
        ///
        /// ⚠️ 参数口径（写清楚免得接线时理解错）：`lockedShares` 指的是**本计划剩余股数里处于锁定的部分**
        /// （不是整个持仓的锁定量）。持仓口径的锁定与卖单口径的锁定是同一族规则，
        /// 接线时由引擎换算后传入，规则层只保证"锁定的部分绝不进入可卖基数"。
        /// </summary>
        public static long Advance(SellPlan plan, long dayVolume, long lockedShares, int day)
        {
            if (plan == null)
            {
                return 0L;
            }

            // 计划级扣锁定：锁定的那部分今天绝不参与成交（守恒硬断言）。
            // 这里只做减法、不导出公共 API —— 持仓级可卖量仍以 BlockHolderLockRules 为准。
            long locked = lockedShares > 0L ? lockedShares : 0L;
            long sellable = plan.RemainingShares - locked;
            if (sellable < 0L) { sellable = 0L; }

            long fill = PlannedFill(dayVolume, plan.DayCapPercent, sellable);

            if (fill <= 0L)
            {
                plan.SkippedDays += 1;
                return 0L;
            }

            plan.RemainingShares -= fill;
            plan.FilledShares += fill;
            plan.LastFilledDay = day;
            plan.LastFilledShares = fill;
            plan.LockedExcludedShares = lockedShares > 0L ? lockedShares : 0L;

            return fill;
        }

        /// <summary>卖单是否已完成（剩余为 0）。</summary>
        public static bool IsFinished(SellPlan plan)
        {
            return plan != null && plan.RemainingShares <= 0L;
        }
    }

    /// <summary>单个在途分批卖单（引擎侧持有）。</summary>
    public class SellPlan
    {
        public string AssetId = string.Empty;
        public string Symbol = string.Empty;
        public long TargetShares;
        public long RemainingShares;
        public long FilledShares;
        public double DayCapPercent = SellPlanRules.kDefaultDayCapPercent;
        public int CreatedDay;
        public int LastFilledDay;
        public long LastFilledShares;
        public long LockedExcludedShares;
        public int SkippedDays;
        public bool Active = true;
    }

    /// <summary>
    /// 分批出货的**只读视图行**（写快照用，字段名对齐 types.ts 的 SellPlanRowView）。
    /// estimatedDays = -1 表示当日无成交量，界面按"暂时无法成交"显示，不要显示 -1 天。
    /// </summary>
    public sealed class SellPlanRow
    {
        public string AssetId;
        public string Symbol;
        public long TargetShares;
        public long RemainingShares;
        public long FilledShares;
        public double DayCapPercent;
        public int EstimatedDays;
        public int LastFilledDay;
        public long LastFilledShares;
        public long LockedExcludedShares;

        public SellPlanRow()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            LastFilledDay = -1;
        }
    }

    /// <summary>分批出货总状态（只增字段即向后兼容）。</summary>
    public class SellPlanStateData
    {
        public List<SellPlan> Plans = new List<SellPlan>();

        public void EnsureInitialized()
        {
            if (Plans == null)
            {
                Plans = new List<SellPlan>();
            }
        }

        public SellPlan Find(string assetId)
        {
            EnsureInitialized();

            for (int i = 0; i < Plans.Count; i++)
            {
                if (string.Equals(Plans[i].AssetId, assetId, StringComparison.OrdinalIgnoreCase) && Plans[i].Active)
                {
                    return Plans[i];
                }
            }

            return null;
        }

        public SellPlan EnsureAsset(string assetId, string symbol)
        {
            SellPlan existing = Find(assetId);
            if (existing != null)
            {
                return existing;
            }

            EnsureInitialized();

            SellPlan created = new SellPlan();
            created.AssetId = assetId ?? string.Empty;
            created.Symbol = symbol ?? string.Empty;
            Plans.Add(created);

            return created;
        }
    }
}
