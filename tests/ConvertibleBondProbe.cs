using System;
using FinanceExchange.Domain;

internal static class ConvertibleBondProbe
{
    internal static int Pass;
    internal static int Fail;
    private static void Check(string name, bool ok)
    {
        if (ok) { Pass++; }
        else { Fail++; Console.WriteLine("  FAIL  E " + name); }
    }

    internal static void Run()
    {
        // 债底
        Check("E 票息=城投×0.6", Math.Abs(ConvertibleBondRules.CouponPercent(4.5d) - 2.7d) < 1e-9);
        Check("E 票息非正时为0", ConvertibleBondRules.CouponPercent(0d) == 0d && ConvertibleBondRules.CouponPercent(-1d) == 0d);
        Check("E 期限不受城投1080夹取", ConvertibleBondRules.kTermDays == 1825);

        // 转股价
        Check("E 溢价率夹在5%~15%", Math.Abs(ConvertibleBondRules.ConversionPrice(20d, 0d) - 21d) < 1e-9
                                    && Math.Abs(ConvertibleBondRules.ConversionPrice(20d, 99d) - 23d) < 1e-9);
        Check("E 溢价率稳定可复现", Math.Abs(ConvertibleBondRules.PremiumFor("a-1") - ConvertibleBondRules.PremiumFor("a-1")) < 1e-12);
        Check("E 不同标的溢价率不同", Math.Abs(ConvertibleBondRules.PremiumFor("a-1") - ConvertibleBondRules.PremiumFor("b-9")) > 1e-9);
        Check("E 均价为0时不能定价", ConvertibleBondRules.ConversionPrice(0d, 0.1d) == 0d);

        // 转股守恒（核心）
        double cv = 25d;
        Check("E 转换比例=面值/转股价", Math.Abs(ConvertibleBondRules.ConversionRatio(cv) - 4d) < 1e-9);
        long sh = ConvertibleBondRules.SharesFor(1000d, cv);
        Check("E 转股股数向下取整", sh == 40L);
        double odd = ConvertibleBondRules.OddCash(1000d, sh, cv);
        Check("E 零头必须退还（守恒）", Math.Abs(odd) < 1e-9 && Math.Abs((double)sh * cv + odd - 1000d) < 1e-9);
        long sh2 = ConvertibleBondRules.SharesFor(1234.56d, 25d);
        double odd2 = ConvertibleBondRules.OddCash(1234.56d, sh2, 25d);
        Check("E 非整面值时守恒仍成立",
            Math.Abs((double)sh2 * 25d + odd2 - 1234.56d) < 0.01 && sh2 == 49L);

        // 连击与触发
        var bond = new ConvertibleBondAsset { ConversionPrice = 25d };
        for (int i = 0; i < 30; i++) ConvertibleBondRules.AdvanceStreaks(bond, 25d * 1.35d);
        Check("E 连续30日≥130%触发强赎", ConvertibleBondRules.ShouldForceRedeem(bond) && bond.Above130Streak == 30);
        ConvertibleBondRules.AdvanceStreaks(bond, 25d * 1.0d);
        Check("E 一旦不满足立即归零", bond.Above130Streak == 0 && !ConvertibleBondRules.ShouldForceRedeem(bond));

        var bond2 = new ConvertibleBondAsset { ConversionPrice = 25d };
        for (int i = 0; i < 29; i++) ConvertibleBondRules.AdvanceStreaks(bond2, 25d * 0.6d);
        Check("E 只有29日不触发回售", !ConvertibleBondRules.ShouldPutBack(bond2) && bond2.Below70Streak == 29);
        ConvertibleBondRules.AdvanceStreaks(bond2, 25d * 0.6d);
        Check("E 第30日触发回售", ConvertibleBondRules.ShouldPutBack(bond2));

        // 兑付价：强赎必须高于回售（否则套利）
        Check("E 强赎105% > 回售103%（防套利）",
            ConvertibleBondRules.kForcedRedeemPercent > ConvertibleBondRules.kPutBackPercent
            && Math.Abs(ConvertibleBondRules.ForcedRedeemAmount(1000d) - 1050d) < 1e-9
            && Math.Abs(ConvertibleBondRules.PutBackAmount(1000d) - 1030d) < 1e-9);

        // 转股价值
        Check("E 转股价值=面值×正股/转股价", Math.Abs(ConvertibleBondRules.ConversionValue(30d, 25d) - 120d) < 1e-9);


    }
}
