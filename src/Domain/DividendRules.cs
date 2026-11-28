using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **分红 / 除权**（玩法建议书第二批 ⑥）—— 纯计算，不碰任何引擎状态。
    ///
    /// 为什么必须有它：现在玩家**长期持股唯一的收益是价差**，公司赚不赚钱与持仓无关，
    /// 于是"长线"在这个模组里根本不是一个策略，只有"低买高卖"一种玩法。
    ///
    /// 口径（三条，每条都能被单测钉死）：
    ///
    /// ① **股息率锚在标的上**（3% ~ 6% / 年），由 <see cref="AnnualYield"/> 用标的 id 的稳定哈希给出 ——
    ///    不用随机数：同一只股票在同一年里的股息率必须可复现，否则玩家无法做"哪只值得拿"的判断。
    /// ② **每 30 个游戏日派一次**（<see cref="PayoutIntervalDays"/>），单次 = 年化 / 4。
    ///    为什么不按 366 天派一次：玩家一局常常只推进几十到一百多天，年付等于这功能不存在。
    /// ③ **除权必须同步**（<see cref="ExDividendPrice"/>）：派息当天价格按每股股息下调。
    ///    这是"钱从哪来"的唯一诚实答案 —— 不降价就是凭空印钱，玩家会发现"持股拿分红"是无限套利，
    ///    整个经济模型当场失效。
    ///
    /// ⚠️ 单次股息率的量级很小（0.75% ~ 1.5%），**故意**的：这是现金流，不是奖金。
    /// 想靠它暴富的玩家会发现"为了 1% 的红利去承担 30 天的波动"并不划算 —— 这才是真实的权衡。
    /// </summary>
    public static class DividendRules
    {
        /// <summary>派息间隔（游戏日）：30 天 ≈ 一个季度。</summary>
        public const int PayoutIntervalDays = 30;

        /// <summary>年化股息率下限（3%）。</summary>
        public const double kAnnualYieldMin = 0.03d;

        /// <summary>年化股息率上限（6%）。</summary>
        public const double kAnnualYieldMax = 0.06d;

        /// <summary>每股股息向下取整到的精度（0.01 元）。低于它的股息不派（一次不到一分钱没有意义）。</summary>
        public const double kPerShareTick = 0.01d;

        /// <summary>单次每股股息上限相对股价的比例（1.8%）：防止极端价格变化下"分红把股价吃穿"。</summary>
        public const double kMaxPerShareRatio = 0.018d;

        /// <summary>价格地板：除权后价格不得低于它（否则会出现 0 价标的）。</summary>
        public const double kPriceFloor = 0.01d;

        /// <summary>最多保留多少条派息记录（界面「最近分红」只看最近 8 次）。</summary>
        public const int kMaxRecords = 8;

        /// <summary>
        /// 标的的**年化股息率**（3% ~ 6%，稳定可复现）。
        ///
        /// 用 FNV-1a 而不是 <c>string.GetHashCode()</c>：后者在 .NET 里**每次进程启动都可能变**
        /// （字符串哈希随机化），那样同一年存档重进游戏股息率就变了，玩家的判断直接被系统打脸。
        /// </summary>
        public static double AnnualYield(string assetId)
        {
            double hash01 = StableHash01(assetId);
            return kAnnualYieldMin + (kAnnualYieldMax - kAnnualYieldMin) * hash01;
        }

        /// <summary>单次派息的比例（年化 / 4）。</summary>
        public static double PayoutYieldFor(string assetId)
        {
            return AnnualYield(assetId) / 4d;
        }

        /// <summary>
        /// 每股股息（元/股）。
        ///
        /// 向下取整到 0.01：界面和存档里都是"每股 0.42 元"这种数，
        /// 不取整会出现 0.4237984 这种数字，玩家没法核对是不是真的到账。
        /// </summary>
        public static double DividendPerShare(string assetId, double price)
        {
            if (!(price > 0d))
            {
                return 0d;
            }

            double raw = price * PayoutYieldFor(assetId);
            double cap = price * kMaxPerShareRatio;
            if (raw > cap)
            {
                raw = cap;
            }

            double ticked = Math.Floor(raw / kPerShareTick) * kPerShareTick;
            if (ticked < kPerShareTick)
            {
                return 0d;
            }

            // 除权后不能把价格打成 0（低价股尤其容易踩到）。
            if (price - ticked < kPriceFloor)
            {
                return 0d;
            }

            return ticked;
        }

        /// <summary>除权价：派息当天的参考价（同步下调，见文件头 ③）。</summary>
        public static double ExDividendPrice(double price, double dividendPerShare)
        {
            double after = price - dividendPerShare;
            return after < kPriceFloor ? kPriceFloor : after;
        }

        /// <summary>某一档持有人这次能拿到的现金（股数 × 每股股息）。负数/NaN 一律按 0 处理。</summary>
        public static double CashFor(double shares, double dividendPerShare)
        {
            if (!(shares > 0d) || !(dividendPerShare > 0d))
            {
                return 0d;
            }

            return shares * dividendPerShare;
        }

        /// <summary>是否到了这只标的的派息日。
        ///
        /// <paramref name="lastPaidDay"/> 为负数（从未派过）时**不立刻派**：
        /// 新开局第一天就全市场派息会让玩家一进场就白拿一笔，且掩盖"持有一段时间才有回报"这件事。
        /// 首次派息从"第一次看到这只标的的那天"起算。
        /// </summary>
        public static bool IsPayoutDue(int lastPaidDay, int today, int firstSeenDay)
        {
            if (today < 0)
            {
                return false;
            }

            int anchor = lastPaidDay >= 0 ? lastPaidDay : firstSeenDay;
            if (anchor < 0)
            {
                return false;
            }

            return today - anchor >= PayoutIntervalDays;
        }

        /// <summary>
        /// 稳定哈希到 [0,1)：FNV-1a 32 位。
        ///
        /// ⚠️ 不能用 <c>string.GetHashCode()</c> —— .NET 对字符串哈希做了随机化，
        /// 同一个 id 在不同进程里结果不同，读档后股息率会跳变（玩家会觉得"系统在骗我"）。
        /// </summary>
        private static double StableHash01(string assetId)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return 0.5d;
            }

            uint hash = 2166136261u;
            for (int i = 0; i < assetId.Length; i++)
            {
                hash ^= assetId[i];
                hash *= 16777619u;
            }

            return (hash % 1000000u) / 1000000d;
        }
    }

/// <summary>某只标的分红的滚动状态（何时第一次见到、上次派息是哪天）。</summary>
    public sealed class DividendAssetStateData
    {
        public string AssetId;
        public string Symbol;

        /// <summary>上次派息日（-1 = 从未派过）。</summary>
        public int LastPaidDay = -1;

        /// <summary>第一次被看到的日子（-1 = 还没见过）。派息从这天起算，见 IsPayoutDue。</summary>
        public int FirstSeenDay = -1;

        public DividendAssetStateData()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>一次派息的记录（界面「最近分红」直接显示它，存档往返也用它）。</summary>
    public sealed class DividendRecord
    {
        public int DayIndex;
        public string AssetId;
        public string Symbol;

        /// <summary>每股股息（元/股，已取整到 0.01）。</summary>
        public double DividendPerShare;

        /// <summary>玩家这次到账（元）。</summary>
        public double PlayerCash;

        /// <summary>市民 / 机构这次到账（元）—— 合计，明细由引擎按桶权重摊。</summary>
        public double CitizenCash;

        public double PriceBefore;
        public double PriceAfter;

        public DividendRecord()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>分红整块状态（随存档往返，见 ExchangeStateData.Dividends）。</summary>
    public sealed class DividendStateData
    {
        public List<DividendRecord> Records = new List<DividendRecord>();
        public List<DividendAssetStateData> Assets = new List<DividendAssetStateData>();

        public void EnsureInitialized()
        {
            if (Records == null)
            {
                Records = new List<DividendRecord>();
            }

            if (Assets == null)
            {
                Assets = new List<DividendAssetStateData>();
            }
        }

        public DividendAssetStateData EnsureAsset(string assetId, string symbol)
        {
            EnsureInitialized();
            for (int i = 0; i < Assets.Count; i++)
            {
                if (string.Equals(Assets[i].AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return Assets[i];
                }
            }

            DividendAssetStateData created = new DividendAssetStateData();
            created.AssetId = assetId ?? string.Empty;
            created.Symbol = symbol ?? string.Empty;
            Assets.Add(created);
            return created;
        }
    }
}
