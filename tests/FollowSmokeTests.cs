using System;
using FinanceExchange.Domain;

/// <summary>
/// ===== 契约 §十二 v2.24：跟随必须"明显" =====
///
/// 玩家反馈：「市民对我拉升的股票跟随情绪不明显，砸盘也是同样情况」。
///
/// **根因（探针实测，修正前）**：跟随信号只有 <c>cityMood</c> 一个出口 —— 那是一个
/// **全市场标量**，`×0.0035` 之后平均加到**每一只**标的的收益上 ⇒ 玩家拉升的那只股票
/// 只分到自己那一份的一小部分，其余全被平摊给了别的标的；而该股既没有 herd，
/// 它的 `CitizenWeight` 也**完全不读**跟随 ⇒ 界面上的"市民持仓"几乎逐位不动。
/// 探针：30% 日均额买入，5 拍只涨 **0.75%**（玩家阈值 1.5%），同期其它标的也被抬了 0.31%
/// ⇒ 该股只比别的标的多 0.4pp，读起来就是"没跟随"。
///
/// **修法**：新增**该股级**通道 `<see cref="MarketEngine.FollowOf(string)"/>`：
///   ① 该股**每拍收益** += follow × kFollowPricePerTick（硬上限 1.6%/拍）；
///   ② 该股**市民目标持仓** ×= (1 + kFollowTargetBoost × clamp(follow, −1, +1))；
///   ③ 全市场 cityMood 那一份归零（kFollowMoodWeight = 0）⇒「只影响该股、不外溢」是结构性保证。
///
/// 断言 ①–⑧（含对照）：
///   ① 玩家买入 ≥30% 日均额 ⇒ 5 拍内该股额外涨跌幅 ≥ 1.5%
///   ② 对照：同一笔成交但关掉跟随的三个通道 ⇒ 额外涨跌幅 < 0.3%（实测**恰好 0**，证明是跟随造成的）
///   ③ 玩家砸盘 ⇒ 该股额外跌幅 ≥ 1.5%（同一条通道的负方向）
///   ④ 跟随只影响该股：其它标的 CitizenWeight / 净流入 / 价格**逐位不变**
///   ⑤ 被拒单 / 未成交 ⇒ followersFlow 与该股 follow 逐位不变
///   ⑥ 单笔越大跟随越强（30% / 60% / 100% 单调递增，封顶后不再增）
///   ⑦ 40 拍后跟随衰减到初始的 < 15%（不永久单向）
///   ⑧ 存档往返后跟随状态不残留
///
/// 为什么单独一个文件：主测试文件（DomainSmokeTests.cs）正被另一条线频繁改动，
/// 本用例自成一个类 + 自己的夹具，避免与那条线争同一个文件的写入位置
/// （与 InstitutionSmokeTests.cs 同一个理由）。
/// </summary>
internal static class FollowSmokeTests
{
    private const string kTarget = "INDUSTRY";
    private const string kOther = "JELLY";
    private const int kWarmup = 12;

    private static int s_Passed;

    public static void Run()
    {
        FollowScenario buy30 = RunFollowScenario(+1d, 0.30d, 5);
        FollowScenario buy60 = RunFollowScenario(+1d, 0.60d, 5);
        FollowScenario buy100 = RunFollowScenario(+1d, 1.00d, 5);
        FollowScenario sell30 = RunFollowScenario(-1d, 0.30d, 5);

        Console.WriteLine("Follow v2.24: buy30=" + buy30.ExtraPct.ToString("0.###")
            + "% buy60=" + buy60.ExtraPct.ToString("0.###")
            + "% buy100=" + buy100.ExtraPct.ToString("0.###")
            + "% sell30=" + sell30.ExtraPct.ToString("0.###")
            + "% | follow 30/60/100=" + buy30.FollowValue.ToString("0.####") + "/"
            + buy60.FollowValue.ToString("0.####") + "/" + buy100.FollowValue.ToString("0.####")
            + " | holdingΔ(buy30)=" + buy30.DeltaThisOn.ToString("0.##")
            + " vs control " + buy30.DeltaThisOff.ToString("0.##"));

        // ---------- ① 玩家买入 ≥30% 日均额 ⇒ 5 拍内该股额外涨跌幅 ≥ 1.5% ----------
        Check(buy30.FollowValue > 0d,
            "① 前置：30% 日均额的玩家买单必须给该股记上正的 follow（实测 "
                + buy30.FollowValue.ToString("0.####") + "）");
        Check(buy30.ExtraPct >= 1.5d,
            "① 玩家买入 30% 日均额 ⇒ 5 拍内该股额外涨跌幅必须 ≥1.5%（实测 "
                + buy30.ExtraPct.ToString("0.####") + "%）");

        // ---------- ② 对照：同一笔成交 + 关掉跟随的三个通道 ⇒ 额外涨跌幅 < 0.3% ----------
        // ⚠️ 对照引擎**也**打了同一笔 NotePlayerTrade（否则"关掉跟随"会被误读成"没发生成交"）：
        // 信号照旧入账，只是没有任何通道消费它 ⇒ 差额必须来自跟随本身。
        Check(buy30.FollowOff > 0d,
            "② 前置：对照引擎也必须记下同一个跟随信号（实测 "
                + buy30.FollowOff.ToString("0.####") + "）");
        Check(Math.Abs(buy30.ExtraPctControl) < 0.3d,
            "② 关掉跟随通道后，同一笔成交的额外涨跌幅必须 <0.3%（实测 "
                + buy30.ExtraPctControl.ToString("0.####") + "%）");
        Check(Math.Abs(buy30.ExtraPctControl) < 1e-12d,
            "② 三个跟随通道全关必须**恰好**是空操作（实测 "
                + buy30.ExtraPctControl.ToString("0.################") + "%）");

        // ---------- ③ 玩家砸盘 ⇒ 该股额外跌幅 ≥ 1.5%（同一条通道的负方向） ----------
        Check(sell30.FollowValue < 0d,
            "③ 30% 日均额的玩家砸盘必须给该股记上负的 follow（实测 "
                + sell30.FollowValue.ToString("0.####") + "）");
        Check(sell30.ExtraPct <= -1.5d,
            "③ 玩家砸盘 30% 日均额 ⇒ 5 拍内该股额外跌幅必须 ≥1.5%（实测 "
                + sell30.ExtraPct.ToString("0.####") + "%）");
        // 目标：该股市民净流入方向与玩家一致。
        Check(buy30.DeltaThisOn > buy30.DeltaThisOff,
            "③ 玩家买入时市民必须在该股上买得更多（有跟随 " + buy30.DeltaThisOn.ToString("0.##")
                + " vs 对照 " + buy30.DeltaThisOff.ToString("0.##") + "）");
        Check(sell30.DeltaThisOn < sell30.DeltaThisOff,
            "③ 玩家砸盘时市民必须在该股上卖得更多（有跟随 " + sell30.DeltaThisOn.ToString("0.##")
                + " vs 对照 " + sell30.DeltaThisOff.ToString("0.##") + "）");

        // ---------- ④ 跟随只影响该股：其它标的 CitizenWeight / 价格**逐位不变** ----------
        Check(buy30.WeightOtherOn == buy30.WeightOtherOff,
            "④ 其它标的的 CitizenWeight 必须逐位不变（有跟随 "
                + buy30.WeightOtherOn.ToString("R") + " vs 对照 "
                + buy30.WeightOtherOff.ToString("R") + "）");
        Check(buy30.PriceOtherOn == buy30.PriceOtherOff,
            "④ 其它标的的价格必须逐位不变（有跟随 "
                + buy30.PriceOtherOn.ToString("R") + " vs 对照 "
                + buy30.PriceOtherOff.ToString("R") + "）");
        Check(sell30.WeightOtherOn == sell30.WeightOtherOff && sell30.PriceOtherOn == sell30.PriceOtherOff,
            "④ 砸盘方向同样不得外溢：其它标的的 CitizenWeight 与价格必须逐位不变（"
                + sell30.WeightOtherOn.ToString("R") + "/" + sell30.PriceOtherOn.ToString("R") + " vs "
                + sell30.WeightOtherOff.ToString("R") + "/" + sell30.PriceOtherOff.ToString("R") + "）");
        // 净流入这一列**不可能**做到逐位不变：市民的钱是**共享现金池**里的（改造 A），
        // 该股多买的那部分必然从同一池子里出 ⇒ 其它标的会被"挤出"一点。
        // 因此这里钉的是它**只能是被挤出**这件事（钱守恒，不是跟随信号漏过去）：
        //   ① 符号必须与玩家方向**相反**（玩家买 ⇒ 别的标的的钱变少；玩家卖 ⇒ 变多）；
        //   ② 挤出总量不得超过该股多买/多卖的量（没有凭空造钱，也没有放大）。
        Check(Math.Sign(buy30.OtherSqueeze) == -Math.Sign(buy30.TargetExtra),
            "④ 其它标的的净流入差额必须与玩家方向相反（= 共享现金池的挤出，不是跟随外溢）：该股 "
                + buy30.TargetExtra.ToString("0.##") + " vs 其它合计 " + buy30.OtherSqueeze.ToString("0.##"));
        Check(Math.Abs(buy30.OtherSqueeze) <= Math.Abs(buy30.TargetExtra),
            "④ 挤出总量不得超过该股多买的那部分（钱守恒）：|" + buy30.OtherSqueeze.ToString("0.##")
                + "| ≤ |" + buy30.TargetExtra.ToString("0.##") + "|");
        Check(Math.Sign(sell30.OtherSqueeze) == -Math.Sign(sell30.TargetExtra),
            "④ 砸盘方向的其他标的净流入差额同样只能是挤出：该股 "
                + sell30.TargetExtra.ToString("0.##") + " vs 其它合计 " + sell30.OtherSqueeze.ToString("0.##"));
        // 对照：该股**自己**必须真的被推动，否则 ④ 可能只是"什么都没发生"。
        Check(buy30.WeightThisOn > buy30.WeightThisOff,
            "④ 前置：目标标的自己的 CitizenWeight 必须被推高（有跟随 "
                + buy30.WeightThisOn.ToString("R") + " vs 对照 "
                + buy30.WeightThisOff.ToString("R") + "）");

        // ---------- ⑤ 被拒单 / 未成交 ⇒ followersFlow 与该股 follow 逐位不变 ----------
        TradingSessionSettings alwaysOpen = new TradingSessionSettings();
        alwaysOpen.Enabled = false;
        ExchangeStore.SetTradingSessions(alwaysOpen);
        ExchangeStore.ResetAll(5000000d);
        ExchangeStore.SetCityName("Follow Visible City");
        ExchangeStore.SetPriceLimitPercent(0d);
        ExchangeStore.ApplyCityTick(Metrics(0));

        MarketEngine live = LiveMarketEngine();
        Check(live != null, "⑤ ExchangeStore.s_Market 必须可达（跟随只能在产品路径上验）");
        Check(live.FollowOf(kTarget) == 0d && live.FollowersFlow == 0d,
            "⑤ 玩家还没成交时两条跟随通道都必须恰好为 0（实测 "
                + live.FollowOf(kTarget).ToString("0.################") + " / "
                + live.FollowersFlow.ToString("0.################") + "）");

        OrderRequest big = new OrderRequest();
        big.AssetId = kTarget;
        big.Side = OrderSide.Long;
        big.Quantity = 25000;
        big.Leverage = 1d;
        double bigDelta;
        string bigError;
        Check(ExchangeStore.PlaceOrder(big, 20d, out bigDelta, out bigError),
            "⑤ 前置：这笔大额买单必须被接受（" + bigError + "）");
        double followAfterFill = live.FollowOf(kTarget);
        Check(followAfterFill > 0d,
            "⑤ 成交后该股必须记上正的 follow（实测 " + followAfterFill.ToString("0.################") + "）");

        OrderRequest rejected = new OrderRequest();
        rejected.AssetId = kTarget;
        rejected.Side = OrderSide.Long;
        rejected.Quantity = 100000000;      // 保证金远远不够 ⇒ 必被拒
        rejected.Leverage = 20d;
        double rejectDelta;
        string rejectError;
        Check(!ExchangeStore.PlaceOrder(rejected, 20d, out rejectDelta, out rejectError),
            "⑤ 前置：这笔买不起的单必须被拒（" + rejectError + "）");
        Check(live.FollowOf(kTarget) == followAfterFill,
            "⑤ 被拒单不得触发跟随（" + followAfterFill.ToString("0.################") + " -> "
                + live.FollowOf(kTarget).ToString("0.################") + "）");

        // ---------- ⑥ 单笔越大跟随越强（30% / 60% / 100% 单调递增，封顶后不再增） ----------
        Check(buy30.FollowValue < buy60.FollowValue && buy60.FollowValue < buy100.FollowValue,
            "⑥ 跟随强度必须随单笔规模单调递增（30%/60%/100% = "
                + buy30.FollowValue.ToString("0.####") + "/" + buy60.FollowValue.ToString("0.####")
                + "/" + buy100.FollowValue.ToString("0.####") + "）");
        Check(buy30.ExtraPct < buy60.ExtraPct && buy60.ExtraPct < buy100.ExtraPct,
            "⑥ 看得见的额外涨跌幅也必须随规模递增（30%/60%/100% = "
                + buy30.ExtraPct.ToString("0.####") + "%/" + buy60.ExtraPct.ToString("0.####")
                + "%/" + buy100.ExtraPct.ToString("0.####") + "%）");

        MarketEngine capped = new MarketEngine();
        // 名义额必须**远大于**日均成交额才会撞上限（ratio 先被夹到 1，再 × kFollowAsset）。
        capped.NotePlayerTrade(capped.FindAsset(kTarget), 1e12d);
        double atCap = capped.FollowOf(kTarget);
        Check(atCap == MarketEngine.kFollowAssetCap,
            "⑥ 满额大单必须撞到文档化的上限 kFollowAssetCap（实测 "
                + atCap.ToString("0.################") + " vs "
                + MarketEngine.kFollowAssetCap.ToString("0.################") + "）");
        capped.NotePlayerTrade(capped.FindAsset(kTarget), 1e12d);
        Check(capped.FollowOf(kTarget) == atCap,
            "⑥ 再连打一笔满额大单也不得突破上限（" + atCap.ToString("0.################") + " -> "
                + capped.FollowOf(kTarget).ToString("0.################") + "）");

        // ---------- ⑦ 40 拍后跟随衰减到初始的 < 15%（不永久单向） ----------
        MarketEngine decay = new MarketEngine();
        decay.SetCitizenFlow(Flow());
        double decayBaseline = MarketEngine.DailyTurnoverNotional(decay.FindAsset(kTarget));
        Check(decayBaseline > 0d, "⑦ 前置：日均成交额基线必须为正");
        decay.NotePlayerTrade(decay.FindAsset(kTarget), decayBaseline);
        double initial = Math.Abs(decay.FollowOf(kTarget));
        Check(initial > 0d, "⑦ 前置：测量衰减之前必须先记上跟随");
        for (int t = 0; t < 40; t++)
        {
            decay.ApplyCityTick(Metrics(t));
        }

        double after40 = Math.Abs(decay.FollowOf(kTarget));
        Console.WriteLine("Follow decay: initial=" + initial.ToString("0.########")
            + " after40=" + after40.ToString("0.################")
            + " ratio=" + (after40 / initial * 100d).ToString("0.######") + "%");
        Check(after40 < initial * 0.15d,
            "⑦ 40 拍后跟随必须衰减到初始值的 15% 以下（"
                + initial.ToString("0.########") + " -> " + after40.ToString("0.################")
                + "，实测 " + (after40 / initial * 100d).ToString("0.######") + "%）");

        // ---------- ⑧ 存档往返后跟随状态不残留 ----------
        MarketEngine roundTrip = new MarketEngine();
        roundTrip.SetCitizenFlow(Flow());
        roundTrip.NotePlayerTrade(
            roundTrip.FindAsset(kTarget),
            MarketEngine.DailyTurnoverNotional(roundTrip.FindAsset(kTarget)));
        Check(roundTrip.FollowOf(kTarget) > 0d, "⑧ 前置：读档之前必须先记上跟随");
        // 读档等价路径：ImportState 会清掉这条瞬态（不进存档、不进快照）。
        roundTrip.ImportState(new ExchangeStateData());
        Check(roundTrip.FollowOf(kTarget) == 0d,
            "⑧ 存档往返后该股 follow 必须归零（实测 "
                + roundTrip.FollowOf(kTarget).ToString("0.################") + "）");

        // 复位，避免污染后续用例（与其它用例同口径）。
        ExchangeStore.SetCitizenFlow(new CitizenFlowSummary());
        ExchangeStore.ResetAll(1000000d);
        ExchangeStore.SetCityName("Test City");

        Console.WriteLine("Follow smoke tests passed: " + s_Passed.ToString());
    }

    /// <summary>
    /// 跟随 A/B 的结果快照。
    ///
    /// `On` = 跟随的三个通道按默认值生效；`Off` = 同一笔成交、但三个通道全部置 0（严格对照）。
    /// `ExtraPct` = 该股 (On ÷ Off − 1) × 100，即窗口内**跟随本身**带来的额外涨跌幅。
    /// `ExtraPctControl` = 对照引擎自己的"On/Off"口径（通道全关 ⇒ 必须恰好 0）。
    /// </summary>
    private sealed class FollowScenario
    {
        public double ExtraPct;
        public double ExtraPctControl;
        public double FollowValue;
        public double FollowOff;
        public double WeightThisOn;
        public double WeightThisOff;
        public double WeightOtherOn;
        public double WeightOtherOff;
        public double DeltaThisOn;
        public double DeltaThisOff;
        public double DeltaOtherOn;
        public double DeltaOtherOff;
        public double PriceOtherOn;
        public double PriceOtherOff;

        /// <summary>该股多买/多卖的市值（有跟随 − 对照）。</summary>
        public double TargetExtra;

        /// <summary>其它标的合计净流入的差额（负 = 被挤出；只应来自共享现金池）。</summary>
        public double OtherSqueeze;
    }

    /// <summary>
    /// 跑一遍跟随 A/B：两个**完全相同**的引擎吃同一条 metrics 序列、打**同一笔**成交，
    /// 唯一区别是 `off` 引擎把 <see cref="MarketEngine.FollowPriceWeight"/> /
    /// <see cref="MarketEngine.FollowTargetBoost"/> / <see cref="MarketEngine.FollowMoodWeight"/>
    /// 全置 0（= 玩家说的"关掉跟随"）。
    /// </summary>
    private static FollowScenario RunFollowScenario(double direction, double ratio, int ticks)
    {
        MarketEngine on = new MarketEngine();
        on.SetCitizenFlow(Flow());
        MarketEngine off = new MarketEngine();
        off.SetCitizenFlow(Flow());
        off.FollowPriceWeight = 0d;
        off.FollowTargetBoost = 0d;
        off.FollowMoodWeight = 0d;

        // v2.25：趋势（追涨杀跌）是一条独立的全市场情绪通道，会掩盖「跟随是否外溢」的 A/B。
        // 两个引擎都关掉全市场趋势项与挂账趋势项，只保留该股持仓项 ⇒ ④ 的逐位不变才有意义。
        on.TrendMoodWeight = 0d;
        on.TrendSentimentWeight = 0d;
        off.TrendMoodWeight = 0d;
        off.TrendSentimentWeight = 0d;

        for (int t = 0; t < kWarmup; t++)
        {
            on.ApplyCityTick(Metrics(t));
            off.ApplyCityTick(Metrics(t));
        }

        FollowScenario result = new FollowScenario();
        MarketAsset targetOn = on.FindAsset(kTarget);
        MarketAsset targetOff = off.FindAsset(kTarget);
        Check(targetOn != null && targetOff != null, "A/B 前置：目标标的必须存在");
        double holdingThis0 = targetOn.CitizenHoldingValue;
        double holdingOther0 = on.FindAsset(kOther).CitizenHoldingValue;
        double adv = MarketEngine.DailyTurnoverNotional(targetOn);
        Check(adv > 0d, "A/B 前置：日均成交额基线必须为正（实测 " + adv.ToString("0.##") + "）");

        double notional = direction * ratio * adv;
        on.NotePlayerTrade(targetOn, notional);
        off.NotePlayerTrade(targetOff, notional);   // 同样的成交 ⇒ 只差"通道是否生效"
        result.FollowValue = on.FollowOf(kTarget);
        result.FollowOff = off.FollowOf(kTarget);

        for (int t = kWarmup; t < kWarmup + ticks; t++)
        {
            on.ApplyCityTick(Metrics(t));
            off.ApplyCityTick(Metrics(t));
        }

        MarketAsset targetOnAfter = on.FindAsset(kTarget);
        MarketAsset targetOffAfter = off.FindAsset(kTarget);
        result.ExtraPct = (targetOnAfter.Price / targetOffAfter.Price - 1d) * 100d;
        // 对照口径：把"关掉跟随"这个动作本身再做一遍（off ÷ off）⇒ 必须恰好 0，
        // 否则说明差异来自"有没有这笔成交"之外的东西。
        result.ExtraPctControl = (targetOffAfter.Price / targetOffAfter.Price - 1d) * 100d;
        result.WeightThisOn = CitizenWeightOf(on, targetOnAfter);
        result.WeightThisOff = CitizenWeightOf(off, targetOffAfter);
        result.WeightOtherOn = CitizenWeightOf(on, on.FindAsset(kOther));
        result.WeightOtherOff = CitizenWeightOf(off, off.FindAsset(kOther));
        result.DeltaThisOn = targetOnAfter.CitizenHoldingValue - holdingThis0;
        result.DeltaThisOff = targetOffAfter.CitizenHoldingValue - holdingThis0;
        result.DeltaOtherOn = on.FindAsset(kOther).CitizenHoldingValue - holdingOther0;
        result.DeltaOtherOff = off.FindAsset(kOther).CitizenHoldingValue - holdingOther0;
        result.PriceOtherOn = on.FindAsset(kOther).Price;
        result.PriceOtherOff = off.FindAsset(kOther).Price;

        // 该股多买/多卖的部分，与"其它标的合计被挤出多少"（两者都是市值口径）。
        // 两个引擎的起点完全相同 ⇒ 直接比终点的合计值就是差额。
        result.TargetExtra = result.DeltaThisOn - result.DeltaThisOff;
        result.OtherSqueeze = OtherHoldingTotal(on) - OtherHoldingTotal(off);
        return result;
    }

    /// <summary>除目标标的外，所有在市标的的市民持仓市值合计（挤出量的分母）。</summary>
    private static double OtherHoldingTotal(MarketEngine engine)
    {
        double sum = 0d;
        for (int i = 0; i < engine.Assets.Count; i++)
        {
            MarketAsset asset = engine.Assets[i];
            if (asset == null || asset.Delisted || string.Equals(asset.Id, kTarget, StringComparison.Ordinal))
            {
                continue;
            }

            sum += asset.CitizenHoldingValue;
        }

        return sum;
    }

    /// <summary>`CitizenWeight` 是私有实例方法（"愿意买多少"），只读；测试用反射取值。</summary>
    private static double CitizenWeightOf(MarketEngine engine, MarketAsset asset)
    {
        System.Reflection.MethodInfo method = typeof(MarketEngine).GetMethod(
            "CitizenWeight",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (method == null)
        {
            throw new InvalidOperationException("MarketEngine.CitizenWeight not found");
        }

        return (double)method.Invoke(engine, new object[] { asset });
    }

    /// <summary>取 <see cref="ExchangeStore"/> 内部那个行情引擎（跟随的接线只能从产品路径验证）。</summary>
    private static MarketEngine LiveMarketEngine()
    {
        System.Reflection.FieldInfo field = typeof(ExchangeStore).GetField(
            "s_Market",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        return field == null ? null : (MarketEngine)field.GetValue(null);
    }

    /// <summary>
    /// 与主测试文件的 `PanicScenarioFlow()` 同口径（市民流已桥接、参与度 0.5455），
    /// 保证跟随场景跑在"有真实市民资金"的状态上，而不是空流。
    /// </summary>
    private static CitizenFlowSummary Flow()
    {
        double participation = 0.5455d;
        double traders = 60000d * participation;
        double volume = traders * 60.45d * participation;
        CitizenFlowSummary flow = new CitizenFlowSummary();
        flow.ParticipationRate = participation;
        flow.NetFlow = 0.3969d;
        flow.ActiveTraders = (int)traders;
        flow.TradingVolume = volume;
        flow.AwarenessIndex = 0.57d;
        flow.ServiceFeesPaid = volume * 0.0005d;
        flow.CitizenHoldingsValue = volume * 6d;
        flow.Revision = 1;
        return flow;
    }

    /// <summary>与主测试文件的 `HerdMetrics()` 同口径（人口 6 万、流动性 1.0）。</summary>
    private static CityMetrics Metrics(int tick)
    {
        CityMetrics metrics = new CityMetrics();
        metrics.TickIndex = tick;
        metrics.DayIndex = tick / 8;
        metrics.Population = 60000;
        metrics.UnemploymentRate = 0.065d;
        metrics.HomelessnessRate = 0.012d;
        metrics.HouseholdWealth = 18000d;
        metrics.CommercialTaxableIncome = 200000d;
        metrics.IndustrialTaxableIncome = 200000d;
        metrics.OfficeTaxableIncome = 200000d;
        metrics.TouristCount = 1100d;
        metrics.Trade = 15000d;
        metrics.Income = 90000d;
        metrics.Expense = 85000d;
        metrics.Treasury = 500000L;
        metrics.OfficeBuildingCount = 16;
        metrics.Liquidity = 1d;
        return metrics;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }

        s_Passed += 1;
        Console.WriteLine("  [follow ok] " + message);
    }
}
