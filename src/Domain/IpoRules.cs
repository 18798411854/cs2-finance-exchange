using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **打新（新股申购）**（0.7.0 之后的下一块玩法）—— 纯计算，不碰引擎状态。
    ///
    /// 为什么要有它：现在"新公司上市"对玩家是**被动**的——审批通过就直接开盘，玩家只能等它涨。
    /// A 股最有参与感的一段（申购 → 冻结 → 中签 → 上市首日）在这版里完全缺失，
    /// 玩家既没有"我用低成本拿到了一手新股"的获得感，也没有"没中签白占资金几天"的机会成本。
    ///
    /// 口径（每条都能被单测钉死）：
    ///
    /// ① **一张签 = <see cref="kLotteryUnit"/> 股**，申购量按签取整（向下）；单账户最多
    ///   <see cref="kMaxSigns"/> 签 —— 不设上限的话大户会把中签率摊薄到 0。
    /// ② **中签率锚在标的上**（0.1% ~ 5%，FNV-1a 稳定哈希），不用随机数：
    ///   同一只新股在任何存档、任何机器上中签率必须一致，否则玩家没法复盘。
    /// ③ **中签逐签判定**，每签一个独立稳定随机数；不是"整体乘一个比例"——
    ///   后者会让 1 签和 20 签的中签概率完全线性，失去"多申购多中"的真实体感。
    /// ④ **申购全额冻结**（数量 × 发行价），未中签部分在交割日原路退回；
    ///   冻结期间的钱**不可用于其他下单**（由引擎的 AvailableMargin 保证，见接线卡）。
    /// ⑤ **发行价 = 参考价 × (1 − 折价)**，折价 10%~20% 稳定哈希：新股上市首日有涨幅空间，
    ///   但不给小到可以无视，也不大到"闭眼白捡"（免费午餐在 \`NoFreeLunch\` 断言里被挡住）。
    /// ⑥ **中签即得股**（交割日到账）：不产生新的钱，只是"冻结的现金 → 股票"。
    ///
    /// **命名澄清（别当两套叫法）**：`ListingDay` / `IsListingDay` / `DaysUntilListing` 沿用旧称，
    /// 语义是**交割日**，不是"股票第一次能交易的日子"——标的在注册当日就 AddListedAsset 进二级市场，
    /// 玩家当天即可买卖；这一天只是中签股份到账、未中签资金退回。界面文案统一用「交割/待交割」。
    /// </summary>
    public static class IpoRules
    {
        /// <summary>一张签对应的股数（沪市 1000 股/签；界面单位统一用「股」，签数只在引擎内部用）。</summary>
        public const int kLotteryUnit = 1000;

        /// <summary>单账户最多申购多少签。</summary>
        public const int kMaxSigns = 20;

        /// <summary>申购窗口天数（发行公告 → 申购截止）。</summary>
        public const int kSubscriptionDays = 3;

        /// <summary>申购截止后多少天交割（中签股份到账、未中签资金退回的那天）。</summary>
        public const int kListingDelayDays = 2;

        /// <summary>中签率下限/上限（0.1% ~ 5%）。</summary>
        public const double kMinAllotmentRate = 0.001d;
        public const double kMaxAllotmentRate = 0.05d;

        /// <summary>发行价折价区间（相对参考价）：10% ~ 20%。</summary>
        public const double kMinDiscount = 0.10d;
        public const double kMaxDiscount = 0.20d;

        /// <summary>发行价精度（元）。</summary>
        public const double kPriceTick = 0.01d;

        /// <summary>该新股的稳定中签率（0.1%~5%），同一 id 恒定。</summary>
        public static double AllotmentRate(string assetId)
        {
            double unit = StableUnit(assetId, 41);
            return kMinAllotmentRate + (kMaxAllotmentRate - kMinAllotmentRate) * unit;
        }

        /// <summary>该新股的稳定折价（10%~20%），同一 id 恒定。</summary>
        public static double Discount(string assetId)
        {
            double unit = StableUnit(assetId, 67);
            return kMinDiscount + (kMaxDiscount - kMinDiscount) * unit;
        }

        /// <summary>发行价 = 参考价 × (1 − 折价)，取整到 0.01，且不低于 0.01。</summary>
        public static double IssuePrice(double referencePrice, string assetId)
        {
            if (!(referencePrice > 0d) || double.IsNaN(referencePrice))
            {
                return 0d;
            }

            double price = referencePrice * (1d - Discount(assetId));
            double rounded = Math.Round(price / kPriceTick) * kPriceTick;
            return rounded >= kPriceTick ? Math.Round(rounded, 2) : kPriceTick;
        }

        /// <summary>申购量换算成签数（向下取整，且不超过单账户上限）。</summary>
        public static int SignsFor(int quantity)
        {
            if (quantity <= 0)
            {
                return 0;
            }

            int signs = quantity / kLotteryUnit;
            return signs > kMaxSigns ? kMaxSigns : signs;
        }

        /// <summary>申购冻结金额 = 申购股数 × 发行价（按签对齐后的股数算）。</summary>
        public static double FrozenCash(int quantity, double issuePrice)
        {
            int signs = SignsFor(quantity);
            if (signs <= 0 || !(issuePrice > 0d))
            {
                return 0d;
            }

            return Math.Round(signs * kLotteryUnit * issuePrice, 2);
        }

        /// <summary>第 <paramref name="signIndex"/> 签是否中签（逐签独立稳定随机）。</summary>
        public static bool SignWins(string assetId, int signIndex, double allotmentRate)
        {
            if (signIndex < 0 || signIndex >= kMaxSigns)
            {
                return false;
            }

            double rate = allotmentRate;
            if (double.IsNaN(rate) || rate <= 0d)
            {
                return false;
            }

            double unit = StableUnit(assetId + "#" + signIndex.ToString(), 97);
            return unit < rate;
        }

        /// <summary>中签签数（逐签判定后求和）。</summary>
        public static int WinningSigns(string assetId, int signs, double allotmentRate)
        {
            if (signs <= 0)
            {
                return 0;
            }

            int capped = signs > kMaxSigns ? kMaxSigns : signs;
            int wins = 0;
            for (int i = 0; i < capped; i++)
            {
                if (SignWins(assetId, i, allotmentRate))
                {
                    wins++;
                }
            }

            return wins;
        }

        /// <summary>中签股数 = 中签签数 × 每签股数。</summary>
        public static int AllottedShares(string assetId, int signs, double allotmentRate)
        {
            return WinningSigns(assetId, signs, allotmentRate) * kLotteryUnit;
        }

        /// <summary>交割日退款 = 冻结金额 − 中签股数 × 发行价。</summary>
        public static double Refund(double frozenCash, int allottedShares, double issuePrice)
        {
            if (!(frozenCash > 0d))
            {
                return 0d;
            }

            double spent = allottedShares > 0 && issuePrice > 0d
                ? Math.Round(allottedShares * issuePrice, 2)
                : 0d;
            double refund = frozenCash - spent;
            return refund > 0d ? Math.Round(refund, 2) : 0d;
        }

        /// <summary>申购截止日 = 公告日 + 窗口天数。</summary>
        public static int SubscriptionCloseDay(int announceDay)
        {
            return announceDay + kSubscriptionDays;
        }

        /// <summary>交割日 = 申购截止日 + 交割延迟（方法名沿用旧称 ListingDay，见类注释）。</summary>
        public static int ListingDay(int announceDay)
        {
            return SubscriptionCloseDay(announceDay) + kListingDelayDays;
        }

        /// <summary>今天是否在申购窗口内（含两端）。</summary>
        public static bool IsSubscriptionOpen(int announceDay, int day)
        {
            return day >= announceDay && day <= SubscriptionCloseDay(announceDay);
        }

        /// <summary>今天是否应当交割（即 ListingDay 当天）。</summary>
        public static bool IsListingDay(int announceDay, int day)
        {
            return day == ListingDay(announceDay);
        }

        /// <summary>距离交割还有几天（已交割返回 0）。</summary>
        public static int DaysUntilListing(int announceDay, int day)
        {
            int left = ListingDay(announceDay) - day;
            return left > 0 ? left : 0;
        }

        /// <summary>
        /// 上市首日参考涨幅：中签收益 = (开盘价 − 发行价) / 发行价。
        /// 用来给界面显示"中签一手预计赚多少"，也用来断言"发行折价确实留了空间"。
        /// </summary>
        public static double FirstDayGain(double issuePrice, double openPrice)
        {
            if (!(issuePrice > 0d) || double.IsNaN(openPrice))
            {
                return 0d;
            }

            return (openPrice - issuePrice) / issuePrice;
        }

        /// <summary>[0,1) 稳定单位值（FNV-1a，同一输入跨进程恒定）。</summary>
        public static double StableUnit(string text, int salt)
        {
            uint hash = 2166136261u ^ (uint)(salt * 2654435761u);
            if (text != null)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    hash ^= text[i];
                    hash *= 16777619u;
                }
            }

            return (hash % 1000000u) / 1000000d;
        }
        /// <summary>中签率下限/上限改为由超购倍数推出前的硬边界：1% ~ 100%（冷门股认购不足 ⇒ 必中）。</summary>
        public const double kMinWinRate = 0.01d;
        public const double kMaxWinRate = 1.00d;

        /// <summary>
        /// 该新股的**超购倍数**（1.0 ~ 40x，FNV-1a 稳定哈希）。
        /// 这是打新玩法的核心变量：倍数越高越热，中签率越低、首日涨幅越高，但**单位冻结资金的期望收益反而下降**。
        /// </summary>
        public static double OversubscribeMultiple(string assetId)
        {
            double unit = StableUnit(assetId, 131);
            return 1d + 39d * unit;
        }

        /// <summary>中签率 = 100 ÷ 超购倍数（%），夹在 1%~100%。</summary>
        public static double WinRate(string assetId)
        {
            double multiple = OversubscribeMultiple(assetId);
            double rate = 100d / multiple / 100d;
            return rate < kMinWinRate ? kMinWinRate : (rate > kMaxWinRate ? kMaxWinRate : rate);
        }

        /// <summary>预计首日涨幅 = clamp(0.12×ln(超购) − 0.02, −20%, +44%)。</summary>
        public static double ExpectedOpenPremium(string assetId)
        {
            double multiple = OversubscribeMultiple(assetId);
            double premium = 0.12d * System.Math.Log(multiple) - 0.02d;
            if (premium < -0.20d) { return -0.20d; }
            if (premium > 0.44d) { return 0.44d; }
            return premium;
        }

        /// <summary>热度标签（字符串原文，前端不按阈值重拼）。</summary>
        public static string HotLabel(string assetId)
        {
            double multiple = OversubscribeMultiple(assetId);
            if (multiple >= 20d) { return "极热"; }
            if (multiple >= 8d) { return "热门"; }
            if (multiple >= 3d) { return "一般"; }
            return "冷清";
        }

        /// <summary>破发风险评估（字符串原文）：超购越低越容易破发。</summary>
        public static string BreakRiskLabel(string assetId)
        {
            double multiple = OversubscribeMultiple(assetId);
            if (multiple >= 10d) { return "低"; }
            if (multiple >= 4d) { return "中"; }
            return "高";
        }

        /// <summary>状态字符串：open / closed / listed。</summary>
        public static string Status(int announceDay, int day)
        {
            if (day < announceDay) { return "open"; }
            if (day <= SubscriptionCloseDay(announceDay)) { return "open"; }
            if (day >= ListingDay(announceDay)) { return "listed"; }
            return "closed";
        }

    }

    /// <summary>一只在途新股的申购状态（随存档往返）。</summary>
    public sealed class IpoIssueStateData
    {
        public string AssetId;
        public string Symbol;

        /// <summary>参考价（公告时的市价口径）。</summary>
        public double ReferencePrice;

        /// <summary>发行价（参考价 × (1 − 折价)，开仓时锁定）。</summary>
        public double IssuePrice;

        public int AnnounceDay;

        /// <summary>玩家申购签数（0 = 没申购）。</summary>
        public int PlayerSigns;

        /// <summary>冻结金额（申购时从交易所账户扣走）。</summary>
        public double FrozenCash;

        /// <summary>已交割的中签股数（0 = 还没交割或没中签）。</summary>
        public int AllottedShares;

        /// <summary>已退回的未中签资金。</summary>
        public double Refunded;

        /// <summary>是否已完成交割。</summary>
        public bool Settled;

        public IpoIssueStateData()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>界面一行「我的申购」（只读视图）。</summary>
    public sealed class IpoSubscriptionRow
    {
        public string IpoId;
        public string Symbol;
        public string Name;
        public int SubscribedShares;
        public double FrozenCash;
        public int AllottedShares;
        public double RefundCash;
        public double LotteryRate;
        public double IssuePrice;
        public string Status;
        public double Profit;
        public double ProfitPercent;
        public int ListingDay;

        public IpoSubscriptionRow()
        {
            IpoId = string.Empty;
            Symbol = string.Empty;
            Name = string.Empty;
            Status = string.Empty;
        }
    }

    /// <summary>打新整块状态（随存档往返，见 ExchangeStateData.Ipo）。</summary>
    public sealed class IpoStateData
    {
        public List<IpoIssueStateData> Issues = new List<IpoIssueStateData>();

        /// <summary>最多保留多少条已交割记录（界面只看最近 8 条）。</summary>
        public const int kMaxSettledRecords = 8;

        public void EnsureInitialized()
        {
            if (Issues == null)
            {
                Issues = new List<IpoIssueStateData>();
            }
        }

        public IpoIssueStateData Find(string assetId)
        {
            EnsureInitialized();
            for (int i = 0; i < Issues.Count; i++)
            {
                if (string.Equals(Issues[i].AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return Issues[i];
                }
            }

            return null;
        }

        public IpoIssueStateData Ensure(string assetId, string symbol, double referencePrice, int announceDay)
        {
            IpoIssueStateData existing = Find(assetId);
            if (existing != null)
            {
                return existing;
            }

            IpoIssueStateData created = new IpoIssueStateData();
            created.AssetId = assetId ?? string.Empty;
            created.Symbol = symbol ?? string.Empty;
            created.ReferencePrice = referencePrice;
            created.IssuePrice = IpoRules.IssuePrice(referencePrice, assetId);
            created.AnnounceDay = announceDay;
            Issues.Add(created);
            return created;
        }
    }


    /// <summary>界面一行打新（只读视图）。所有数字由引擎算好，前端不自算。</summary>
    public sealed class IpoRow
    {
        public string AssetId;
        public string Symbol;
        public double IssuePrice;
        public int AnnounceDay;
        public int ListingDay;
        public int Signs;
        public double FrozenCash;
        public int AllottedShares;
        public double Refunded;
        public double AllotmentRate;

        // ===== 前端契约（wb types.ts）要求的补充字段 =====
        public string Name;
        public string Sector;
        public double IssueShares;
        public int MinLot;
        public int SubscribeEndDay;
        public double OversubscribeX;
        public double WinRatePercent;
        public string HotLabel;
        public string BreakRiskLabel;
        public double ExpectedOpenPremium;
        public string Status;
        public bool Settled;
        public int DaysToListing;

        /// <summary>距申购截止还有几天（0 = 今天截止；已截止为 0）。</summary>
        public int DaysLeft;

        public IpoRow()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Name = string.Empty;
            Sector = string.Empty;
            HotLabel = string.Empty;
            BreakRiskLabel = string.Empty;
            Status = string.Empty;
        }
    }

}
