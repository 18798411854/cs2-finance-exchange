using System;
using System.Collections.Generic;
using FinanceExchange.Domain;

/// <summary>
/// 基金经理（轻量版）纯规则探针。
///
/// 只测 src\Domain\FundRules.cs 的常量与纯函数：不建市场、不写存档、不碰市民池。
/// 引擎侧的资金守恒（SettleCitizenTradeNotional）由 ExchangeStore 单测另行覆盖。
/// </summary>
internal static class FundProbe
{
    internal static int Pass;
    internal static int Fail;

    private static void Check(string name, bool ok)
    {
        if (ok)
        {
            Pass++;
        }
        else
        {
            Fail++;
            Console.WriteLine("  FAIL  F " + name);
        }
    }

    private static bool Near(double left, double right, double epsilon)
    {
        return Math.Abs(left - right) <= epsilon;
    }

    internal static void Run()
    {
        // ===== 1. 名称校验 =====
        string reason;
        Check("F 空名称拒绝", !FundRules.ValidateName("", out reason));
        Check("F 纯空格拒绝", !FundRules.ValidateName("   ", out reason));
        Check("F 超过 16 字拒绝", !FundRules.ValidateName("12345678901234567", out reason));
        Check("F 竖线拒绝", !FundRules.ValidateName("a|b", out reason));
        Check("F 换行拒绝", !FundRules.ValidateName("a\nb", out reason));
        Check("F 正常名称通过", FundRules.ValidateName("稳健增长", out reason));

        // ===== 2. 种子资金 =====
        Check("F 种子低于下限夹到 100 万", Near(FundRules.ClampSeed(1d), FundRules.kMinSeed, 1e-9));
        Check("F 种子高于上限夹到 10 亿", Near(FundRules.ClampSeed(1e12), FundRules.kMaxSeed, 1e-9));
        Check("F 种子 NaN 回落 0", FundRules.ClampSeed(double.NaN) == 0d);
        Check("F 区间内合法", FundRules.IsSeedValid(FundRules.kMinSeed)
            && FundRules.IsSeedValid(FundRules.kMaxSeed));
        Check("F 区间外不合法", !FundRules.IsSeedValid(1d) && !FundRules.IsSeedValid(1e12));

        // ===== 3. 管理费 =====
        Check("F 管理费 0.1% 夹到 0.5%", Near(FundRules.ClampMgmtFeePercent(0.1d), 0.005d, 1e-12));
        Check("F 管理费 99% 夹到 2%", Near(FundRules.ClampMgmtFeePercent(99d), 0.02d, 1e-12));
        Check("F 管理费 NaN 回落默认", Near(FundRules.ClampMgmtFeePercent(double.NaN), 0.01d, 1e-12));
        Check("F 管理费率合法区间夹取", Near(FundRules.ClampMgmtFeeRate(-1d), 0.01d, 1e-12)
            && Near(FundRules.ClampMgmtFeeRate(0.5d), 0.02d, 1e-12));

        // ===== 4. 净值 / 份额 =====
        Check("F NAV = 现金 / 份额", Near(FundRules.NavOf(200d, 100d), 2d, 1e-12));
        Check("F 零份额 NAV 回落 1", Near(FundRules.NavOf(200d, 0d), 1d, 1e-12));
        Check("F 负现金 NAV 回落 1", Near(FundRules.NavOf(-1d, 100d), 1d, 1e-12));
        Check("F 份额 = 金额 / NAV", Near(FundRules.SharesFor(100d, 2d), 50d, 1e-12));
        Check("F 非法 NAV 不给份额", FundRules.SharesFor(100d, 0d) == 0d);

        // ===== 5. 费用 =====
        double mgmt = FundRules.MgmtFeeFor(1000000d, 0.01d);
        Check("F 管理费 = 年化 / 12", Near(mgmt, 1000000d * 0.01d / 12d, 1e-6));
        Check("F 管理费不超过现金", FundRules.MgmtFeeFor(1d, 0.02d) <= 1d);
        Check("F 零现金不收费", FundRules.MgmtFeeFor(0d, 0.01d) == 0d);
        Check("F NaN 现金不收费", FundRules.MgmtFeeFor(double.NaN, 0.01d) == 0d);

        // ===== 6. 清盘 =====
        Check("F 0.19 连续 3 日清盘", FundRules.ShouldLiquidate(0.19d, 3));
        Check("F 0.19 连续 2 日不清盘", !FundRules.ShouldLiquidate(0.19d, 2));
        Check("F 恰好 0.2 不清盘", !FundRules.ShouldLiquidate(0.2d, 3));
        Check("F 兑付比例现金不足按比例", Near(FundRules.PayoutRatio(100d, 100d, 1.5d), 2d / 3d, 1e-9));
        Check("F 现金充足兑付比例 1", Near(FundRules.PayoutRatio(200d, 100d, 1.5d), 1d, 1e-12));

        // ===== 7. 策略篮子 =====
        List<FundCandidate> candidates = new List<FundCandidate>();
        candidates.Add(NewCandidate("A", 10d, 300d, 0.05d, 0.10d, 0.02d));
        candidates.Add(NewCandidate("B", 10d, 100d, 0.03d, 0.20d, -0.01d));
        candidates.Add(NewCandidate("C", 10d, 50d, 0.01d, -0.05d, 0.05d));

        List<FundHoldingWeight> broad = FundRules.BuildBasket(FundStrategy.Broad, candidates);
        double broadSum = SumWeights(broad);
        Check("F 宽基取全部正市值", broad.Count == 3);
        Check("F 宽基权重合计 1", Near(broadSum, 1d, 1e-9));
        Check("F 宽基按市值权重", Near(broad[0].Weight, 300d / 450d, 1e-9));

        List<FundHoldingWeight> dividend = FundRules.BuildBasket(FundStrategy.Dividend, candidates);
        Check("F 红利按股息率权重", Near(dividend[0].Weight, 0.05d / 0.09d, 1e-9)
            && Near(SumWeights(dividend), 1d, 1e-9));

        List<FundHoldingWeight> growth = FundRules.BuildBasket(FundStrategy.Growth, candidates);
        Check("F 成长剔除负动量", growth.Count == 2
            && string.Equals(growth[0].AssetId, "B", StringComparison.OrdinalIgnoreCase));

        List<FundHoldingWeight> eventBasket = FundRules.BuildBasket(FundStrategy.Event, candidates);
        Check("F 事件篮子按绝对冲击 + 动量取全部候选", eventBasket.Count == 3
            && string.Equals(eventBasket[0].AssetId, "B", StringComparison.OrdinalIgnoreCase));
        Check("F 空候选返回空篮子",
            FundRules.BuildBasket(FundStrategy.Broad, new List<FundCandidate>()).Count == 0);
        Check("F null 候选不抛异常", FundRules.BuildBasket(FundStrategy.Broad, null).Count == 0);

        List<FundCandidate> many = new List<FundCandidate>();
        for (int i = 0; i < 30; i++)
        {
            many.Add(NewCandidate("M" + i.ToString(), 10d, 100d + i, 0.03d, 0.01d, 0d));
        }

        List<FundHoldingWeight> capped = FundRules.BuildBasket(FundStrategy.Broad, many);
        Check("F 篮子最多 12 只", capped.Count == FundRules.kMaxBasket);
        Check("F 截断后权重仍合计 1", Near(SumWeights(capped), 1d, 1e-9));

        // ===== 8. 篮子收益 =====
        List<FundCandidate> movers = new List<FundCandidate>();
        movers.Add(NewCandidate("UP", 10d, 100d, 0d, 0d, 0d));
        movers[0].PrevClose = 10d;
        movers[0].Price = 11d;
        movers.Add(NewCandidate("FLAT", 10d, 100d, 0d, 0d, 0d));
        movers[1].PrevClose = 10d;
        movers[1].Price = 10d;
        List<FundHoldingWeight> half = new List<FundHoldingWeight>();
        half.Add(NewWeight("UP", 0.5d));
        half.Add(NewWeight("FLAT", 0.5d));
        Check("F 篮子收益 = 加权涨跌幅", Near(FundRules.BasketReturn(half, movers), 0.05d, 1e-9));

        movers[0].Price = 15d;
        Check("F 单日收益夹在 +5%", Near(FundRules.BasketReturn(half, movers), 0.05d, 1e-9));
        movers[0].Price = 5d;
        Check("F 单日收益夹在 -5%", Near(FundRules.BasketReturn(half, movers), -0.05d, 1e-9));
        Check("F 空篮子收益 0", FundRules.BasketReturn(new List<FundHoldingWeight>(), movers) == 0d);
        Check("F 日盈亏 = 现金 × 95% × 收益",
            Near(FundRules.DailyPnl(1000000d, 0.01d), 9500d, 1e-6));
        Check("F 零现金日盈亏 0", FundRules.DailyPnl(0d, 0.01d) == 0d);

        // ===== 9. 外部净流 =====
        List<double> history = new List<double>();
        history.Add(0.02d);
        history.Add(0.02d);
        history.Add(0.02d);
        Check("F 近 3 日平均收益", Near(FundRules.AverageRecentReturn(history, 3), 0.02d, 1e-12));
        Check("F 正评级外部申购", Near(FundRules.ExternalFlowTarget(1000000d, history), 8000d, 1e-6));
        history.Clear();
        history.Add(-0.02d);
        history.Add(-0.02d);
        history.Add(-0.02d);
        Check("F 负评级外部赎回", Near(FundRules.ExternalFlowTarget(1000000d, history), -8000d, 1e-6));
        history.Clear();
        history.Add(1d);
        history.Add(1d);
        history.Add(1d);
        Check("F 单日外部流上限 10%", Near(FundRules.ExternalFlowTarget(1000000d, history), 10000d, 1e-6));
        Check("F 空历史外部流 0", FundRules.ExternalFlowTarget(1000000d, new List<double>()) == 0d);

        // ===== 10. 归一化 =====
        FundState fund = new FundState();
        fund.Cash = -100d;
        fund.PlayerShares = 100d;
        fund.ExternalShares = 50d;
        fund.Nav = -1d;
        fund.HighWaterNav = 0d;
        fund.MgmtFeeAnnual = 99d;
        fund.Basket.Add(NewWeight("A", 1d));
        fund.Basket.Add(NewWeight("B", 1d));
        fund.ReturnHistory.Add(0.1d);
        fund.ReturnHistory.Add(0.2d);
        fund.ReturnHistory.Add(0.3d);
        fund.ReturnHistory.Add(0.4d);
        fund.ReturnHistory.Add(0.5d);
        fund.ReturnHistory.Add(0.6d);
        FundRules.Normalize(fund);
        Check("F 负现金归零", fund.Cash == 0d);
        Check("F 总份额 = 玩家 + 外部", Near(fund.TotalShares, 150d, 1e-9));
        Check("F 份额不一致被纠正", Near(fund.TotalShares, fund.PlayerShares + fund.ExternalShares, 1e-9));
        Check("F 高水位负数回落 1", Near(fund.HighWaterNav, 1d, 1e-12));
        Check("F 管理费越界夹到 2%", Near(fund.MgmtFeeAnnual, 0.02d, 1e-12));
        Check("F 权重合计 >1 被归一", Near(SumWeights(fund.Basket), 1d, 1e-9));
        Check("F 收益历史最多 5 条", fund.ReturnHistory.Count == 5);

        // ===== 11. 策略解析 =====
        Check("F 策略解析 0-3",
            FundRules.ParseStrategy(0) == FundStrategy.Broad
            && FundRules.ParseStrategy(1) == FundStrategy.Dividend
            && FundRules.ParseStrategy(2) == FundStrategy.Growth
            && FundRules.ParseStrategy(3) == FundStrategy.Event);
        Check("F 非法策略回落宽基", FundRules.ParseStrategy(99) == FundStrategy.Broad);
        Check("F 策略中文名", FundRules.Describe(FundStrategy.Event) == "事件");

        // ===== 12. 外部高水位金额（Q012 复核口径）=====
        Check("F 外部市值 = NAV × 外部份额",
            Near(FundRules.ExternalValueOf(1.2d, 100d), 120d, 1e-9));
        Check("F 业绩报酬只收外部超额",
            Near(FundRules.PerfFeeForExternal(1.2d, 100d, 100d), 3d, 1e-9));
        Check("F 外部未超高水位不收费",
            FundRules.PerfFeeForExternal(1.2d, 100d, 150d) == 0d);
        Check("F 外部申购上移高水位",
            Near(FundRules.AddExternalHighWater(100d, 50d), 150d, 1e-9));
        Check("F 外部赎回下移高水位且不为负",
            Near(FundRules.ReduceExternalHighWater(100d, 40d), 60d, 1e-9)
            && FundRules.ReduceExternalHighWater(100d, 140d) == 0d);

        // ===== 13. 市民三桶通道（A003 R2：基金外部流必须走唯一交易收口）=====
        MarketEngine market = new MarketEngine();
        market.CitizenFeePercent = 0d;
        // 三桶都灌满：SeedCitizenCashByWeight 在"未启用"时只按旧权重注资，启用后权重变化
        // 会让某个桶为 0，从而触发引擎的桶内 ClampCash 截断（不是基金侧的问题）。
        market.SeedCitizenCash(1000000d, 1000000d, 1000000d);
        double beforeBuy = market.CitizenCashTotal;
        bool engaged = market.BuildCitizenCashView().Engaged;
        double buy = market.SettleCitizenTradeNotional(10000d);
        double afterBuy = market.CitizenCashTotal;
        Check("F 市民池注资后处于启用态", engaged);
        Check("F 买入返回实际成交额", Near(buy, 10000d, 1e-6));
        // 市民费率有下限（ClampFeePercent 的 kMinFeePercent），0% 也会收最低费。
        double buyMinFee = CitizenCashRules.FeeOn(10000d, 0d);
        Check("F 买入守恒：市民现金减少 = 成交额 + 最低手续费",
            Near(beforeBuy - afterBuy, 10000d + buyMinFee, 1e-6));

        double sell = market.SettleCitizenTradeNotional(-4000d);
        double afterSell = market.CitizenCashTotal;
        double sellMinFee = CitizenCashRules.FeeOn(4000d, 0d);
        Check("F 卖出返回实际成交额", Near(sell, 4000d, 1e-6));
        Check("F 卖出守恒：市民现金增加 = 成交额 − 最低手续费",
            Near(afterSell - afterBuy, 4000d - sellMinFee, 1e-6));

        market.CitizenFeePercent = 1d;
        double beforeFee = market.CitizenCashTotal;
        double buyWithFee = market.SettleCitizenTradeNotional(1000d);
        double afterFee = market.CitizenCashTotal;
        Check("F 含费买入返回不含费成交额", Near(buyWithFee, 1000d, 1e-6));
        Check("F 含费买入：市民支出 = 成交额 + 费用", Near(beforeFee - afterFee, 1010d, 1e-6));

        MarketEngine disabledMarket = new MarketEngine();
        double disabledSettled = disabledMarket.SettleCitizenTradeNotional(500d);
        Check("F 未启用市民池：原样返回且不动现金",
            Near(disabledSettled, 500d, 1e-9) && disabledMarket.CitizenCashTotal == 0d);

        // ===== 14. R1：份额 × NAV 必须始终等于基金现金 =====
        FundState identity = new FundState();
        identity.Cash = 123456.78d;
        identity.PlayerShares = 100000d;
        identity.ExternalShares = 23456.78d;
        FundRules.Normalize(identity);
        Check("F 份额 × NAV = 基金现金",
            Near(identity.TotalShares * identity.Nav, identity.Cash, 0.01d));

        // ===== 15. 平衡性常量 =====
        Check("F 业绩报酬 15%", Near(FundRules.kPerfFeeRate, 0.15d, 1e-12));
        Check("F 一年按 12 个游戏日", FundRules.kDaysPerYear == 12);
        Check("F 最多 3 只基金", FundRules.kMaxFunds == 3);
        Check("F 等级门槛 3", FundRules.kUnlockLevel == 3);
        Check("F 清盘线 0.2", Near(FundRules.kLiquidationNav, 0.2d, 1e-12));

        // ===== 16. 净值曲线 / 回撤（近 3 日简报的数据基础） =====
        Check("F 回撤：空序列 0", Near(FundRules.MaxDrawdown(null), 0d, 1e-12));
        Check("F 回撤：单点 0", Near(FundRules.MaxDrawdown(new List<double> { 1.1d }), 0d, 1e-12));
        Check("F 回撤：单调上涨 0",
            Near(FundRules.MaxDrawdown(new List<double> { 1d, 1.1d, 1.2d }), 0d, 1e-12));
        Check("F 回撤：1 → 1.5 → 1.2 = 20%",
            Near(FundRules.MaxDrawdown(new List<double> { 1d, 1.5d, 1.2d }), 0.2d, 1e-9));
        Check("F 回撤：峰值后腰斩 50%",
            Near(FundRules.MaxDrawdown(new List<double> { 1d, 0.5d }), 0.5d, 1e-9));

        List<double> cappedNav = new List<double>();
        for (int i = 0; i < 40; i++)
        {
            FundRules.AppendCapped(cappedNav, i, FundRules.kNavHistoryMax);
        }

        Check("F 净值历史截断到 30 条",
            cappedNav.Count == 30 && Near(cappedNav[0], 10d, 1e-9) && Near(cappedNav[29], 39d, 1e-9));
        bool nullSafe = true;
        try
        {
            FundRules.AppendCapped(null, 1d, 5);
        }
        catch
        {
            nullSafe = false;
        }

        Check("F 历史追加 null 安全", nullSafe);

        Check("F 近 3 日合计取最后 3 项",
            Near(FundRules.RecentSum(new List<double> { 1d, 2d, 3d, 4d, 5d }, 3), 12d, 1e-12));
        Check("F 近 3 日合计不足取全部",
            Near(FundRules.RecentSum(new List<double> { 1d, 2d }, 3), 3d, 1e-12));
        Check("F 近 3 日合计空序列 0", Near(FundRules.RecentSum(null, 3), 0d, 1e-12));
        Check("F 近 3 日净值收益取首尾",
            Near(FundRules.RecentNavReturn(new List<double> { 1d, 1.1d, 1.0d, 1.2d }, 3), 0.2d, 1e-9));
        Check("F 近 3 日净值收益不足取全部",
            Near(FundRules.RecentNavReturn(new List<double> { 1d, 0.9d }, 3), -0.1d, 1e-9));

        // ===== 17. 规模效应：调仓成本随 AUM 上浮 =====
        Check("F 规模成本：空仓 1×", Near(FundRules.RebalanceCostMultiplier(0d), 1d, 1e-12));
        Check("F 规模成本：1 亿 1.5×",
            Near(FundRules.RebalanceCostMultiplier(100000000d), 1.5d, 1e-9));
        Check("F 规模成本：10 亿封顶 3×",
            Near(FundRules.RebalanceCostMultiplier(1000000000d), 3d, 1e-12));
        Check("F 规模成本：成本率 0.1% → 0.3%",
            Near(FundRules.RebalanceCostRateFor(0d), 0.001d, 1e-12)
            && Near(FundRules.RebalanceCostRateFor(1000000000d), 0.003d, 1e-12));

        FundState trimmed = new FundState();
        trimmed.NavHistory = null;
        trimmed.PnlHistory = null;
        trimmed.FeeHistory = null;
        trimmed.FlowHistory = null;
        FundRules.Normalize(trimmed);
        Check("F 旧档缺失的历史字段归一为空列表",
            trimmed.NavHistory != null && trimmed.PnlHistory != null
            && trimmed.FeeHistory != null && trimmed.FlowHistory != null
            && trimmed.NavHistory.Count == 0 && trimmed.PnlHistory.Count == 0);

        for (int i = 0; i < 40; i++)
        {
            trimmed.NavHistory.Add(i);
            trimmed.PnlHistory.Add(i);
            trimmed.FeeHistory.Add(i);
            trimmed.FlowHistory.Add(i);
        }

        FundRules.Normalize(trimmed);
        Check("F 归一后净值 30 条 / 简报 5 条",
            trimmed.NavHistory.Count == FundRules.kNavHistoryMax
            && trimmed.PnlHistory.Count == FundRules.kHistoryMax
            && trimmed.FeeHistory.Count == FundRules.kHistoryMax
            && trimmed.FlowHistory.Count == FundRules.kHistoryMax);
    }

    private static FundCandidate NewCandidate(
        string id,
        double price,
        double marketCap,
        double dividendYield,
        double momentum,
        double eventShock)
    {
        FundCandidate candidate = new FundCandidate();
        candidate.AssetId = id;
        candidate.Symbol = id;
        candidate.Price = price;
        candidate.PrevClose = price;
        candidate.MarketCap = marketCap;
        candidate.DividendYield = dividendYield;
        candidate.Momentum20 = momentum;
        candidate.EventShock = eventShock;
        return candidate;
    }

    private static FundHoldingWeight NewWeight(string id, double weight)
    {
        FundHoldingWeight row = new FundHoldingWeight();
        row.AssetId = id;
        row.Symbol = id;
        row.Weight = weight;
        return row;
    }

    private static double SumWeights(List<FundHoldingWeight> rows)
    {
        double sum = 0d;
        for (int i = 0; i < rows.Count; i++)
        {
            sum += rows[i].Weight;
        }

        return sum;
    }
}
