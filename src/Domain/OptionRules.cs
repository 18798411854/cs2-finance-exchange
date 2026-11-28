using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **股票期权**（0.6.9 之后的新玩法，第一批只做规则层）—— 纯计算，不碰任何引擎状态。
    ///
    /// 为什么要有它：这个模组已经有方向性做多/做空（靠保证金）、指数期货、城投债、可交易贷款，
    /// 但**没有一条玩法是围绕「波动率」展开的**。玩家能赌方向，不能赌"波动会变大"；
    /// 而真实市场的一半定价语言（时间价值、隐含波动、到期日衰减）在这里完全缺失。
    ///
    /// 口径（每条都能被单测钉死）：
    ///
    /// ① **欧式、到期现金交割**：不能提前行权，避免"美式最优行权价"这类需要逐日回推的复杂语义；
    ///    到期日按标的现价结算，收益 = 价内幅度 × 张数 × 合约乘数。
    /// ② **定价用 Black-Scholes，无风险利率取 0**：城投债利率是玩家可选项、且会变，
    ///    把 r 引进来会让"同一张期权在两天的报价不同"变成两个原因（时间 + 利率），
    ///    玩家无法归因。取 r=0 后，时间价值和波动率是唯二变量，且**平价关系退化成 C − P = S − K**，
    ///    可以直接被单测钉死（这条等式就是"没有免费午餐"的数学形式）。
    /// ③ **权利金永不低于内在价值**（<see cref="MidPrice"/> 里 max(intrinsic, bs)）：
    ///    否则玩家可以"买入深度价内 → 立刻行权"白拿差价，整个经济模型当场失效。
    /// ④ **做市价差常数**（<see cref="kHalfSpread"/>）：买入付 ask = mid×(1+2%)，
    ///    于是"同价买入立即结算"必然亏 2% + 时间价值 —— 这是反套利断言，不是装饰。
    /// ⑤ **期限固定 20 个游戏日**（<see cref="kBaseExpiryDays"/>）：一局常只推进几十天，
    ///    月期权合约刚好卡在"能看到到期"和"不会立刻到期"之间。
    ///
    /// ⚠️ 波动率口径：引擎里的 <c>Volatility</c> 是**日频**量级（0.02 ≈ 日波动 2%）。
    /// 报价需要年化，用 <see cref="AnnualVolatilityFromDaily"/> 乘 √252 换算，别直接塞进 d1。
    /// </summary>
    public static class OptionRules
    {
        /// <summary>合约乘数：1 张期权对应 100 股标的（A 股 ETF 期权的常见量级，便于心算）。</summary>
        public const int kContractMultiplier = 100;

        /// <summary>到期期限（游戏日）：固定 20 天。</summary>
        public const int kBaseExpiryDays = 20;

        /// <summary>一年的交易日数（游戏内按 252 折算时间价值，与现实的期权报价习惯一致）。</summary>
        public const double kTradingDaysPerYear = 252d;

        /// <summary>行权价网格（相对现价的比例），5 档覆盖 ±10%。</summary>
        public static readonly double[] kStrikeRatios = new double[] { 0.90d, 0.95d, 1.00d, 1.05d, 1.10d };

        /// <summary>权利金精度：0.01 元，低于它的报价直接抬到地板（否则会出现 0 元期权 = 免费彩票）。</summary>
        public const double kMinPremium = 0.01d;

        /// <summary>行权价精度：0.01 元。</summary>
        public const double kStrikeTick = 0.01d;

        /// <summary>做市半价差：买入付 ask = mid×(1+2%)，卖出得 bid = mid×(1−2%)。</summary>
        public const double kHalfSpread = 0.02d;

        /// <summary>期权链最多下发多少只标的（股票数 × 5 档 × 2 方向 太重，截到 6 只 = 60 行）。</summary>
        public const int kOptionChainMaxUnderlyings = 6;

        /// <summary>单只标的同时可持有的最大张数（防止一份权利金买下整只股票的名义敞口）。</summary>
        public const int kMaxContractsPerAsset = 100;

        /// <summary>波动率夹子：日波动换算成年化后限制在 [1%, 300%]，避免极端输入把报价打成天价。</summary>
        public const double kMinAnnualVolatility = 0.01d;
        public const double kMaxAnnualVolatility = 3.00d;

        /// <summary>日频波动率 → 年化波动率（乘 √252）。传入值 ≤0 时返回下限。</summary>
        public static double AnnualVolatilityFromDaily(double dailyVolatility)
        {
            if (double.IsNaN(dailyVolatility) || dailyVolatility <= 0d)
            {
                return kMinAnnualVolatility;
            }

            double annual = dailyVolatility * Math.Sqrt(kTradingDaysPerYear);
            return Clamp(annual, kMinAnnualVolatility, kMaxAnnualVolatility);
        }

        /// <summary>内在价值：价内幅度（不含时间价值）。</summary>
        public static double Intrinsic(bool isCall, double spot, double strike)
        {
            if (spot <= 0d || strike <= 0d)
            {
                return 0d;
            }

            double value = isCall ? spot - strike : strike - spot;
            return value > 0d ? value : 0d;
        }

        /// <summary>
        /// 中间价（理论价）：Black-Scholes，r=0，无股息。
        /// 剩余天数 ≤0 时退化为内在价值；返回前再抬到 ≥ 内在价值 且 ≥ <see cref="kMinPremium"/>。
        /// </summary>
        public static double MidPrice(bool isCall, double spot, double strike, double annualVolatility, int remainingDays)
        {
            double intrinsic = Intrinsic(isCall, spot, strike);
            if (spot <= 0d || strike <= 0d)
            {
                return kMinPremium;
            }

            if (remainingDays <= 0)
            {
                return Math.Max(intrinsic, kMinPremium);
            }

            double sigma = Clamp(annualVolatility, kMinAnnualVolatility, kMaxAnnualVolatility);
            double t = remainingDays / kTradingDaysPerYear;
            double sqrtT = Math.Sqrt(t);
            double d1 = (Math.Log(spot / strike) + 0.5d * sigma * sigma * t) / (sigma * sqrtT);
            double d2 = d1 - sigma * sqrtT;

            double bs = isCall
                ? spot * NormalCdf(d1) - strike * NormalCdf(d2)
                : strike * NormalCdf(-d2) - spot * NormalCdf(-d1);

            // ③ 权利金永不低于内在价值：BS 在极端参数下会算到内在价值以下（数值截断），
            // 那种价格等于送钱，必须抬回来。
            double mid = bs > intrinsic ? bs : intrinsic;
            return Math.Max(mid, kMinPremium);
        }

        /// <summary>买入价（做市商卖出）：mid × (1 + 半价差)。</summary>
        public static double AskPrice(bool isCall, double spot, double strike, double annualVolatility, int remainingDays)
        {
            return RoundMoney(MidPrice(isCall, spot, strike, annualVolatility, remainingDays) * (1d + kHalfSpread));
        }

        /// <summary>卖出价（做市商买入）：mid × (1 − 半价差)。</summary>
        public static double BidPrice(bool isCall, double spot, double strike, double annualVolatility, int remainingDays)
        {
            return RoundMoney(MidPrice(isCall, spot, strike, annualVolatility, remainingDays) * (1d - kHalfSpread));
        }

        /// <summary>行权价网格（5 档，四舍五入到 0.01，且不低于 0.01）。</summary>
        public static double[] StrikeGrid(double spot)
        {
            double[] strikes = new double[kStrikeRatios.Length];
            for (int i = 0; i < kStrikeRatios.Length; i++)
            {
                strikes[i] = StrikeAt(spot, i);
            }

            return strikes;
        }

        /// <summary>第 <paramref name="index"/> 档行权价（越界返回 -1）。</summary>
        public static double StrikeAt(double spot, int index)
        {
            if (spot <= 0d || index < 0 || index >= kStrikeRatios.Length)
            {
                return -1d;
            }

            double raw = Math.Round(spot * kStrikeRatios[index] / kStrikeTick) * kStrikeTick;
            return Math.Max(kStrikeTick, Math.Round(raw, 2));
        }

        /// <summary>到期日（开仓日 + 期限）。</summary>
        public static int ExpiryDay(int openedDay)
        {
            return openedDay + kBaseExpiryDays;
        }

        /// <summary>剩余天数（到期日当天为 0）。</summary>
        public static int RemainingDays(int openedDay, int currentDay)
        {
            int remaining = ExpiryDay(openedDay) - currentDay;
            return remaining > 0 ? remaining : 0;
        }

        /// <summary>是否已到期（到期日当天即到期，现金交割）。</summary>
        public static bool IsExpired(int openedDay, int currentDay)
        {
            return currentDay >= ExpiryDay(openedDay);
        }

        /// <summary>到期现金交割金额（不受做市价差影响，按结算价直接算）。</summary>
        public static double Payoff(bool isCall, double spotAtExpiry, double strike, int contracts)
        {
            if (contracts <= 0)
            {
                return 0d;
            }

            return RoundMoney(Intrinsic(isCall, spotAtExpiry, strike) * contracts * kContractMultiplier);
        }

        /// <summary>买入权利金总额（ask × 张数 × 乘数）。</summary>
        public static double PremiumCost(bool isCall, double spot, double strike, double annualVolatility, int remainingDays, int contracts)
        {
            if (contracts <= 0)
            {
                return 0d;
            }

            return RoundMoney(AskPrice(isCall, spot, strike, annualVolatility, remainingDays) * contracts * kContractMultiplier);
        }

        /// <summary>按可用现金能买几张（向下取整，且不超过单标的上限）。</summary>
        public static int AffordableContracts(double cash, double askPrice)
        {
            if (cash <= 0d || askPrice <= 0d || double.IsNaN(cash))
            {
                return 0;
            }

            double perContract = askPrice * kContractMultiplier;
            if (perContract <= 0d)
            {
                return 0;
            }

            int contracts = (int)Math.Floor(cash / perContract);
            return contracts > kMaxContractsPerAsset ? kMaxContractsPerAsset : contracts;
        }

        /// <summary>标准正态分布函数（Abramowitz-Stegun 7.1.26，绝对误差 &lt; 7.5e-8，只依赖 System）。</summary>
        public static double NormalCdf(double x)
        {
            if (double.IsNaN(x))
            {
                return 0.5d;
            }

            double sign = x < 0d ? -1d : 1d;
            double z = Math.Abs(x) / Math.Sqrt(2d);
            double t = 1d / (1d + 0.3275911d * z);
            double poly = t * (0.254829592d
                + t * (-0.284496736d
                + t * (1.421413741d
                + t * (-1.453152027d
                + t * 1.061405429d))));
            double erf = sign * (1d - poly * Math.Exp(-z * z));
            return 0.5d * (1d + erf);
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value))
            {
                return min;
            }

            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        private static double RoundMoney(double value)
        {
            return Math.Round(value, 2, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>
    /// 一张在手的期权（存档往返用）。字段刻意保持"到期结算所需的最小集"：
    /// 有了开仓日、行权价、方向、张数，到期那天就能独立算出该赔多少，不必依赖回放。
    /// </summary>
    public sealed class OptionPositionStateData
    {
        public string AssetId;
        public string Symbol;

        /// <summary>true = 认购（看涨），false = 认沽（看跌）。</summary>
        public bool IsCall;

        /// <summary>行权价（元/股，开仓时锁定，不随现价变）。</summary>
        public double Strike;

        /// <summary>张数（1 张 = <see cref="OptionRules.kContractMultiplier"/> 股）。</summary>
        public int Contracts;

        /// <summary>开仓日（游戏日）；到期日 = 开仓日 + 20，见 <see cref="OptionRules.ExpiryDay"/>。</summary>
        public int OpenedDay;

        /// <summary>实付权利金总额（元），用于算盈亏与界面展示。</summary>
        public double PremiumPaid;

        /// <summary>开仓时标的价格（元/股）。</summary>
        public double EntrySpot;

        public OptionPositionStateData()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>期权整块状态（随存档往返，见 ExchangeStateData.Options）。</summary>
    public sealed class OptionStateData
    {
        public List<OptionPositionStateData> Positions = new List<OptionPositionStateData>();

        /// <summary>累计权利金收入（玩家付给做市方的钱，审计用）。</summary>
        public double TotalPremiumIn;

        /// <summary>累计到期赔付（做市方赔给玩家的钱，审计用）。</summary>
        public double TotalPayoutOut;

        /// <summary>因为做市方现金不足而没赔出去的部分（只应出现在市民池极小的存档里）。</summary>
        public double TotalShortfall;

        public void EnsureInitialized()
        {
            if (Positions == null)
            {
                Positions = new List<OptionPositionStateData>();
            }
        }
    }


    /// <summary>
    /// 界面一行期权（只读视图）。所有数字都由领域层算好，界面**不得自算** ——
    /// 自算会与引擎口径分叉（这条在分红/并购套利上已经踩过）。
    /// </summary>
    public sealed class OptionRow
    {
        public string AssetId;
        public string Symbol;

        /// <summary>true = 认购，false = 认沽。</summary>
        public bool IsCall;

        public double Strike;
        public int Contracts;
        public int OpenedDay;
        public int ExpiryDay;
        public int RemainingDays;

        /// <summary>实付权利金总额。</summary>
        public double PremiumPaid;

        /// <summary>按今日现价 + 剩余天数重估的盯市价值（用中间价，不含买卖价差）。</summary>
        public double MarkValue;

        /// <summary>盯市盈亏 = 盯市价值 − 实付权利金。</summary>
        public double Pnl;

        /// <summary>当前内在价值（每股）。</summary>
        public double Intrinsic;

        /// <summary>按做市方买回价平掉全部张数能收回的现金（0 = 当前不可平，例如已到期）。</summary>
        public double CloseValue;

        /// <summary>做市方买回价（mid × 0.98），界面平仓提示里直接显示。</summary>
        public double BidPrice;

        /// <summary>是否可提前平仓（到期日当天为 false，只能等现金交割）。</summary>
        public bool CanClose;

        public OptionRow()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }


    /// <summary>
    /// 期权链的一行（只读报价）：某标的 × 某档行权价 × 认购/认沽。
    /// 报价、内在价值、可买张数全部由 <see cref="OptionRules"/> 算好，界面不得自算。
    /// </summary>
    public sealed class OptionChainRow
    {
        public string UnderlyingId;
        public string UnderlyingSymbol;
        public double UnderlyingPrice;
        public bool IsCall;
        public int StrikeIndex;
        public double Strike;
        public int RemainingDays;
        public double AnnualVolatility;
        public double MidPrice;
        public double AskPrice;
        public double BidPrice;
        public double Intrinsic;
        public bool InTheMoney;
        public int ContractsHeld;
        public int MaxContracts;

        public OptionChainRow()
        {
            UnderlyingId = string.Empty;
            UnderlyingSymbol = string.Empty;
        }
    }



}
