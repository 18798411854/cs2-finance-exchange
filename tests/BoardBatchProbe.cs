using System;
using FinanceExchange.Domain;

/// <summary>
/// ===== 第 0 批新玩法（A/B/C/D）的守恒与边界断言 =====
///
/// 这四条玩法各自带一个"能让系统凭空生东西"的风险点，所以每条都配一条**守恒断言** ——
/// 只要守恒破了，宁可不发这个功能：
///   A 举牌：席位不能重复占（否则一标的能刷出多个否决权）；
///   B 分批出货：锁定股不能算进可卖基数（否则锁定期内照样能卖空）；
///   C 接大宗：挂单量不能超过机构的真实减持量（否则凭空空生出股票）；
///   D 定投：现金不足必须跳过（否则会透支成负现金）。
///
/// 全部是**纯规则层**断言：不碰 ExchangeStore、不建市场、不写存档 ——
/// 因此可以在任何环境下跑，也不会因为引擎还在改而红。
/// </summary>
public static class BoardBatchProbe
{
    private static int s_Passed;

    public static void Run()
    {
        TestDirectorSeat();
        TestSellPlan();
        TestBlockTrade();
        TestDip();

        Console.WriteLine("Board/batch probe passed: " + s_Passed.ToString());
    }

    // ===== A 举牌（控）=====
    // 守恒点：**每标的仅 1 席**。席位是可否决资本动作的权力，重复占席 = 凭空多出否决权。
    private static void TestDirectorSeat()
    {
        // ① 门槛：恰好 5% 就该给（用 >= 而不是 >）。票 1,000,000 股自由流通，玩家拿 50,000 股。
        Check(
            "举牌门槛·恰好 5% 达标",
            DirectorSeatRules.MeetsThreshold(50000L, 1000000L),
            "50,000 / 1,000,000 = 5.00% 必须算达标（用 >= 不用 >，玩家会自己数）");
        Check(
            "举牌门槛·4.99% 不达标",
            !DirectorSeatRules.MeetsThreshold(49900L, 1000000L),
            "49,900 / 1,000,000 = 4.99% 不能算达标");
        Check(
            "举牌门槛·流通股本未知给 0",
            Math.Abs(DirectorSeatRules.OwnershipPercent(50000L, 0L)) < 1e-9,
            "自由流通股本 <= 0 时持股比例必须是 0，不能除零出 NaN/Infinity");

        DirectorSeatAsset asset = new DirectorSeatAsset();
        asset.AssetId = "asset-0";
        asset.Symbol = "AST0";

        string reason;
        bool ok = DirectorSeatRules.CanClaim(asset, 49900L, 1000000L, out reason);
        Check("董事席·未达门槛被拒且给人话", !ok && reason != null && reason.IndexOf("未达") >= 0,
            "未达门槛必须拒，并且 reason 要能直接显示给玩家（含「未达」），不能只给一个 false");

        ok = DirectorSeatRules.CanClaim(asset, 50000L, 1000000L, out reason);
        Check("董事席·达标可申领", ok, "恰好 5% 必须可申领");

        DirectorSeatRules.Claim(asset, 740000, 50000L, 5.0d);
        Check("董事席·占席后 HasSeat", asset.HasSeat, "Claim 之后必须置 HasSeat");
        Check("董事席·占席即给满配额", asset.VetoLeft == DirectorSeatRules.kVetoPerSeat,
            "占席当天就要给满否决配额（否则玩家会觉得「举了个寂寞」）");

        // ② 守恒：同一标的第二次申领必须被拒（每标的仅 1 席）
        ok = DirectorSeatRules.CanClaim(asset, 200000L, 1000000L, out reason);
        Check("董事席·第二席被拒（守恒）", !ok && reason != null && reason.IndexOf("仅一席") >= 0,
            "已达 20% 也不能再占一席 —— 每标的仅 1 席，reason 要写明「每标的仅一席」");

        // ③ 否决：用掉一次后进入 30 日冷却，到期惰性恢复
        Check("董事席·否决初始可用", DirectorSeatRules.CanVeto(asset, 740000), "占席后否决应立即可用");
        // ⚠️ 2026-11-06 去重后语义：否决不再是"传 actionId 进来"（CapitalActionRecord 没有稳定 id，
        //    自造 id 会让否决与引擎真正要执行的那条对不上），改成"按标的武装 → 引擎执行前消费"。
        Check("董事席·举旗成功", DirectorSeatRules.ArmVeto(asset, 740000, "下一次资本动作"), "第一次举旗应成功");
        Check("董事席·举旗后配额归零", asset.VetoLeft == 0 && asset.VetoUsedCount == 1,
            "举旗一次后 VetoLeft 必须归 0、UsedCount 记 1");
        Check("董事席·举旗后处于待拦状态", DirectorSeatRules.IsArmed(asset), "武装后 IsArmed 必须为 true");
        Check("董事席·引擎消费后拦下动作", DirectorSeatRules.TryConsumeVeto(asset, 740001, "增发"),
            "资本动作执行前消费否决，应拦下并返回 true");
        Check("董事席·消费一次即解除武装", !DirectorSeatRules.IsArmed(asset) && asset.BlockedActionId == "增发",
            "拦下后必须解除武装并记下被拦动作名");
        Check("董事席·未举旗时不拦动作", !DirectorSeatRules.TryConsumeVeto(asset, 740002, "回购"),
            "没有武装时不得拦下任何动作（否则玩家会莫名被否）");
        Check("董事席·冷却期内不可用", !DirectorSeatRules.CanVeto(asset, 740029), "第 29 天仍在冷却，不能再用否决");
        Check("董事席·30 日后自动恢复", DirectorSeatRules.CanVeto(asset, 740030),
            "冷却满 30 日必须惰性恢复配额（不需要额外日结循环）");
    }

    // ===== B 分批出货（怕）=====
    // 守恒点：**锁定股不计入可卖基数**。锁定期内还能卖 = 5% 锁定形同虚设。
    private static void TestSellPlan()
    {
        // ⚠️ 2026-11-06 去重：可卖基数的**唯一实现**在 BlockHolderLockRules.SellableShares
        //    （配 ClampToUnlocked 收口 + LockedSellReason 文案），SellPlanRules 不再提供第二份。
        //    这里改为钉住拆单层自己的守恒：只按节奏拆，绝不放大剩余量、绝不为负。
        Check("分批·只按节奏拆不放大剩余", SellPlanRules.PlannedFill(1000000L, 10d, 700L) == 700L,
            "可卖 700 时，成交量再大也只成交 700（放大剩余量 = 凭空多卖）");
        Check("分批·剩余为 0 不产生成交", SellPlanRules.PlannedFill(1000000L, 10d, 0L) == 0L,
            "剩余 0 时必须 0 成交");
        Check("分批·剩余为负不产生负成交", SellPlanRules.PlannedFill(1000000L, 10d, -50L) == 0L,
            "剩余为负时必须 0（负成交会反向加仓）");

        SellPlan plan = new SellPlan();
        plan.AssetId = "asset-0";
        plan.Symbol = "AST0";
        plan.TargetShares = 1000L;
        plan.RemainingShares = 1000L;
        plan.DayCapPercent = 10.0d;

        // 成交量足够大（1,000,000 股），一天就能卖完 1,000 —— 但有 400 股被锁。
        long filled = SellPlanRules.Advance(plan, 1000000L, 400L, 740001);
        Check("分批·锁定股当天卖不掉（守恒）", filled == 600L && plan.RemainingShares == 400L,
            "锁 400 股时，即使成交量够也必须只成交 600 股、剩 400 —— 这是守恒断言的核心");

        // 解锁后再推一拍：剩下的 400 才能卖
        filled = SellPlanRules.Advance(plan, 1000000L, 0L, 740002);
        Check("分批·解锁后清完", filled == 400L && SellPlanRules.IsFinished(plan),
            "锁定解除后剩余 400 应能一次卖完并标记完成");

        // 按量拆：成交量 1,000 股 / 上限 10% ⇒ 每拍最多 100 股
        SellPlan slow = new SellPlan();
        slow.RemainingShares = 1000L;
        slow.DayCapPercent = 10.0d;
        long oneFill = SellPlanRules.PlannedFill(1000L, 10.0d, slow.RemainingShares);
        Check("分批·按当日成交量比例拆单", oneFill == 100L,
            "成交量 1,000 × 10% = 100 股/拍（不能一把全砸出去）");
        Check("分批·不超过剩余量", SellPlanRules.PlannedFill(1000000L, 25.0d, 50L) == 50L,
            "计划成交量必须被剩余量夹住，不能超卖");
        Check("分批·上限百分比夹取",
            Math.Abs(SellPlanRules.ClampDayCapPercent(99.0d) - 25.0d) < 1e-9
            && Math.Abs(SellPlanRules.ClampDayCapPercent(1.0d) - 5.0d) < 1e-9
            && Math.Abs(SellPlanRules.ClampDayCapPercent(0.0d) - SellPlanRules.kDefaultDayCapPercent) < 1e-9,
            "99% → 25%（上限）、1% → 5%（下限）、0/NaN → 默认 10%（未设置走默认，不是夹到下限）");
        Check("分批·成交量为 0 不快进", SellPlanRules.EstimatedDays(1000L, 0L, 10.0d) == -1,
            "成交量为 0 时返回 -1（界面按「暂时无法成交」显示，不能显示 -1 天）");
    }

    // ===== C 接大宗（贪）=====
    // 守恒点：**大宗不得凭空生成股票**。挂单量必须 <= 机构真实减持量。
    private static void TestBlockTrade()
    {
        string reason;
        bool ok = BlockTradeRules.CanOpen(5000L, 3000L, 20.0d, out reason);
        Check("大宗·减持不足被拒（守恒）", !ok && reason != null && reason.IndexOf("守恒") >= 0,
            "挂 5,000 股但机构只减持 3,000 股 ⇒ 必须拒（否则凭空多出 2,000 股），reason 要写「守恒」");

        ok = BlockTradeRules.CanOpen(5000L, 5000L, 20.0d, out reason);
        Check("大宗·减持恰好够可开", ok, "减持量恰好等于挂单量时允许开单");

        ok = BlockTradeRules.CanOpen(3000L, 9000L, 20.0d, out reason);
        Check("大宗·减持多于挂单可开", ok, "机构减持得更多当然可以开（只要挂单 <= 减持）");

        ok = BlockTradeRules.CanOpen(500L, 9000L, 20.0d, out reason);
        Check("大宗·低于最小单被拒", !ok, "挂 500 股（< 1,000 股门槛）应被拒，让它走普通盘口");

        ok = BlockTradeRules.CanOpen(5000L, 9000L, 0.0d, out reason);
        Check("大宗·参考价无效被拒", !ok, "参考价 <= 0 时不能开单（否则成交价是 0）");

        // 配额分配：多人抢同一笔供给时按意向比例分配，**向下取整、不凭空多给**
        long allocated = BlockTradeRules.Allocate(1000L, 3000L, 1500L);
        Check("大宗·配额按比例向下取整", allocated == 500L,
            "总意向 3,000 / 供给 1,500 / 我要 1,000 ⇒ 分到 500（floor，不能四舍五入多给）");
        Check("大宗·供给够则全额满足", BlockTradeRules.Allocate(1000L, 1000L, 5000L) == 1000L,
            "意向总量不超过供给时应全额满足");
        Check("大宗·零意向不分配", BlockTradeRules.Allocate(0L, 100L, 100L) == 0L,
            "意向为 0 必须分到 0");

        // 折价：薄量给最大折价、流动给最小折价，中间线性
        Check("大宗·折价夹在 8~12%",
            Math.Abs(BlockTradeRules.DiscountFor(1.0d) - 12.0d) < 1e-9
            && Math.Abs(BlockTradeRules.DiscountFor(10.0d) - 8.0d) < 1e-9
            && Math.Abs(BlockTradeRules.DiscountFor(3.0d) - 10.6666667d) < 0.01d,
            "薄量（<=1.5%）给 12%、流动（>=6%）给 8%、中间线性（3% 换手 ≈ 10.67%）");
        Check("大宗·零成交同上限", Math.Abs(BlockTradeRules.DiscountFor(0.0d) - 12.0d) < 1e-9,
            "没有成交数据时给最大折价（保守）");
        Check("大宗·锁定 5 天", BlockTradeRules.LockedUntilDay(740000) == 740005,
            "接大宗的股票要锁 5 个游戏日（复用 blockHolderLockDays 那套口径）");
    }

    // ===== D 定投（攒）=====
    // 守恒点：**现金不足必须跳过，绝不透支**。
    private static void TestDip()
    {
        string reason;
        bool skip = DipRules.ShouldSkip(10000.0d, 9999.0d, 20.0d, out reason);
        Check("定投·现金不足跳过（守恒）", skip && reason != null && reason.IndexOf("现金不足") >= 0,
            "要买 10,000 但只有 9,999 ⇒ 必须跳过，reason 要写「现金不足」（透支会破坏现金守恒）");

        skip = DipRules.ShouldSkip(10000.0d, 10000.0d, 20.0d, out reason);
        Check("定投·现金刚好够要买", !skip, "现金恰好等于金额时必须能买（不能因为 <= 判错而永远买不进）");

        skip = DipRules.ShouldSkip(10000.0d, 100000.0d, 0.0d, out reason);
        Check("定投·无有效价格跳过", skip && reason.IndexOf("价格") >= 0,
            "价格 <= 0（停牌/未上市）必须跳过，不能按 0 价买入");

        skip = DipRules.ShouldSkip(0.0d, 100000.0d, 20.0d, out reason);
        Check("定投·未设金额跳过", skip, "金额 <= 0 表示未设置，必须跳过（不能白送份额）");

        // 金额夹取：负数/NaN 归 0（未设置），过小抬到 1 万，过大压到 5,000 万
        Check("定投·金额夹取",
            Math.Abs(DipRules.ClampAmount(-1.0d)) < 1e-9
            && Math.Abs(DipRules.ClampAmount(double.NaN)) < 1e-9
            && Math.Abs(DipRules.ClampAmount(5000.0d) - 10000.0d) < 1e-9
            && Math.Abs(DipRules.ClampAmount(100000000.0d) - 50000000.0d) < 1e-9,
            "负数/NaN → 0；5,000 → 10,000（下限）；1 亿 → 5,000 万（上限）");

        // 周期：每 5 个游戏日一期；首次（lastBuyDay = 0）立刻到期
        Check("定投·首次立刻到期", DipRules.IsDueDay(740000, 0), "没买过时第一期应立刻到期");
        Check("定投·未满 5 日不买", !DipRules.IsDueDay(740004, 740000), "第 4 天还没到周期");
        Check("定投·满 5 日买", DipRules.IsDueDay(740005, 740000), "第 5 天到期");

        // 份额与均价：向下取整，不产生"白拿份额"
        Check("定投·份额向下取整", DipRules.SharesFor(1000.0d, 30.0d) == 33L,
            "1,000 元 / 30 元 = 33.33 ⇒ 33 股（floor，不四舍五入多给）");
        Check("定投·零份额", DipRules.SharesFor(10.0d, 1000000.0d) == 0L,
            "金额买不到 1 股时返回 0（不能给 1 股）");
        Check("定投·均价", Math.Abs(DipRules.AverageCost(3000.0d, 100L) - 30.0d) < 1e-9,
            "总成本 3,000 / 100 股 = 30 元均价");
        Check("定投·无份额时均价 0", Math.Abs(DipRules.AverageCost(3000.0d, 0L)) < 1e-9,
            "份额为 0 时均价必须 0（界面按「尚未成交」显示，不能 NaN）");

        // 推进一期：现金不足时不动钱、只累计跳过次数
        DipPlan plan = new DipPlan();
        plan.Enabled = true;
        plan.AmountPerCycle = 10000.0d;
        plan.Shares = 0L;
        plan.TotalCost = 0.0d;

        long bought = DipRules.Advance(plan, 740005, 9999.0d, 20.0d);
        Check("定投·现金不足时不动钱（守恒）",
            bought == 0L && plan.Shares == 0L && Math.Abs(plan.TotalCost) < 1e-9 && plan.SkippedCount == 1,
            "现金不足这一期：买入 0 股、总成本仍 0、跳过次数 +1 —— 绝不能出现负现金或凭空份额");

        bought = DipRules.Advance(plan, 740006, 10000.0d, 20.0d);
        Check("定投·现金充足时按额买入",
            bought == 500L && plan.Shares == 500L && Math.Abs(plan.TotalCost - 10000.0d) < 1e-9,
            "10,000 元 / 20 元 = 500 股，累计成本 10,000");

        // ===== 全市场定投（v2）：权重分配 / 整手取整 / 模式归一 =====
        double[] budgets = DipRules.AllocateByWeight(1000000.0d, new double[] { 0.5d, 0.3d, 0.2d });
        Check("全市场定投·按指数权重分配",
            budgets.Length == 3
            && Math.Abs(budgets[0] - 500000.0d) < 1e-6
            && Math.Abs(budgets[1] - 300000.0d) < 1e-6
            && Math.Abs(budgets[2] - 200000.0d) < 1e-6,
            "100 万按 50%/30%/20% 权重拆成 50/30/20 万");

        double[] equal = DipRules.AllocateByWeight(30000.0d, new double[] { 0d, double.NaN, 0d });
        Check("全市场定投·权重缺失时等权兜底",
            Math.Abs(equal[0] - 10000.0d) < 1e-6
            && Math.Abs(equal[1] - 10000.0d) < 1e-6
            && Math.Abs(equal[2] - 10000.0d) < 1e-6,
            "读档首拍权重表为空时按等权分配，不能整期不买");

        double[] single = DipRules.AllocateByWeight(10000.0d, new double[] { 1.0d });
        Check("全市场定投·单成分股全给",
            single.Length == 1 && Math.Abs(single[0] - 10000.0d) < 1e-6,
            "只有一只成分股时全部预算给它");

        Check("全市场定投·主板整手向下取整",
            DipRules.WholeLotSharesFor(999.0d, 10.0d, 100) == 0L
            && DipRules.WholeLotSharesFor(1000.0d, 10.0d, 100) == 100L
            && DipRules.WholeLotSharesFor(1999.0d, 10.0d, 100) == 100L,
            "预算 999 元买不到 1 手；1000 元 = 1 手；1999 元仍只买 1 手（不能四舍五入）");

        Check("全市场定投·成长板两手起买",
            DipRules.WholeLotSharesFor(2999.0d, 10.0d, 200) == 200L
            && DipRules.WholeLotSharesFor(4000.0d, 10.0d, 200) == 400L,
            "成长板一手 200 股，2999 元只够 1 手；4000 元买 2 手");

        Check("全市场定投·模式归一",
            DipRules.NormalizeMode(null) == DipRules.kModeSingle
            && DipRules.NormalizeMode("") == DipRules.kModeSingle
            && DipRules.NormalizeMode("MARKET") == DipRules.kModeMarket
            && DipRules.IsWholeMarket("market")
            && !DipRules.IsWholeMarket("single"),
            "老存档缺 Mode / 未知值 ⇒ 单标的；market 大小写不敏感");
    }

    private static void Check(string name, bool ok, string why)
    {
        if (ok)
        {
            s_Passed += 1;
            return;
        }

        Console.WriteLine("  [board-batch FAIL] " + name + " —— " + why);
        throw new InvalidOperationException("board/batch probe failed: " + name);
    }
}
