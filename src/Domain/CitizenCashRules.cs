using System;

namespace FinanceExchange.Domain
{
    /// <summary>市民资金池的三个桶（与 <see cref="CitizenTier"/> 一一对应，顺序也相同）。</summary>
    public enum CitizenCashBucket
    {
        Retail = 0,
        Affluent = 1,
        Institution = 2
    }

    /// <summary>
    /// 一次「游戏日结算」的明细（收入 / 支出 / 净流入，按桶拆分）。
    ///
    /// 为什么单独成形：断言③要求「一个 tick 后 Δ现金 == 卖出所得 − 买入支出 − 手续费 +
    /// **收入 − 支出**」，其中收入与支出必须能**逐项**核对，而不是只对净额。
    /// </summary>
    public sealed class CitizenCashSettlement
    {
        /// <summary>结算对应的游戏日。</summary>
        public int DayIndex;

        /// <summary>参与计算的市民人口。</summary>
        public long Population;

        /// <summary>就业率（1 − 失业率，0..1）。</summary>
        public double EmploymentRate;

        /// <summary>本次结算的**总收入**（工资性 + 财产性，已含波动与财政系数）。</summary>
        public double GrossIncome;

        /// <summary>本次结算的**总支出**（三桶按各自比例之和）。</summary>
        public double Expense;

        /// <summary>净流入 = 收入 − 支出（可为负）。</summary>
        public double NetIncome;

        /// <summary>散户桶净流入。</summary>
        public double RetailNet;

        /// <summary>大户桶净流入。</summary>
        public double AffluentNet;

        /// <summary>机构桶净流入。</summary>
        public double InstitutionNet;
    }

    /// <summary>
    /// 市民 / 机构资金池的**只读视图**（快照 + 断言共用一份口径）。
    ///
    /// 字段覆盖三件事：
    /// <list type="bullet">
    /// <item><description>**存量**：三桶现金、三桶持仓市值、三桶总资产（= 现金 + 持仓）；</description></item>
    /// <item><description>**流量**：最近一次日结算的收入 / 支出 / 净流入、累计手续费、累计收入与支出；</description></item>
    /// <item><description>**本拍流水**：买入支出 / 卖出所得 / 手续费 / Δ现金 / 守恒漂移（断言③的核对依据）。</description></item>
    /// </list>
    /// </summary>
    public sealed class CitizenCashView
    {
        /// <summary>资金池是否已启用（未启用时完全走旧路径，逐位一致）。</summary>
        public bool Engaged;

        /// <summary>最近一次结算的游戏日（-1 = 从未结算）。</summary>
        public int LastSettleDay = -1;

        public double RetailCash;
        public double AffluentCash;
        public double InstitutionCash;

        public double RetailHoldingsValue;
        public double AffluentHoldingsValue;
        public double InstitutionHoldingsValue;

        /// <summary>最近一次日结算的总收入。</summary>
        public double DailyIncome;

        /// <summary>最近一次日结算的总支出。</summary>
        public double DailyExpense;

        /// <summary>最近一次日结算的净流入（收入 − 支出）。</summary>
        public double DailyNet;

        /// <summary>累计收入（自资金池启用起）。</summary>
        public double CumulativeIncome;

        /// <summary>累计支出（自资金池启用起）。</summary>
        public double CumulativeExpense;

        /// <summary>累计手续费（市民交易被扣走的部分）。</summary>
        public double CumulativeFees;

        // ===== 本拍流水（断言③逐项核对用）=====

        /// <summary>本拍买入支出（市值，不含手续费）。</summary>
        public double TickBuyValue;

        /// <summary>本拍卖出成交额（市值，不含手续费）。</summary>
        public double TickSellValue;

        /// <summary>本拍手续费（买卖双向，按成交额 × 费率）。</summary>
        public double TickFee;

        /// <summary>本拍日结算计入的收入。</summary>
        public double TickIncome;

        /// <summary>本拍日结算计入的支出。</summary>
        public double TickExpense;

        /// <summary>本拍开始时的三桶现金合计。</summary>
        public double CashAtTickStart;

        /// <summary>本拍结束时的三桶现金合计。</summary>
        public double CashAtTickEnd;

        /// <summary>实际 Δ现金 = <see cref="CashAtTickEnd"/> − <see cref="CashAtTickStart"/>。</summary>
        public double CashDelta;

        /// <summary>按守恒等式算出的**应有**Δ现金。</summary>
        public double ExpectedDelta;

        /// <summary>漂移 = 实际 − 应有（正常应为 0 或 1e-9 量级的浮点误差）。</summary>
        public double Drift;

        /// <summary>守恒断言是否通过（未启用资金池时恒为 true）。</summary>
        public bool CheckOk = true;

        /// <summary>三桶现金合计。</summary>
        public double CashTotal
        {
            get { return RetailCash + AffluentCash + InstitutionCash; }
        }

        /// <summary>三桶持仓市值合计。</summary>
        public double HoldingsTotal
        {
            get { return RetailHoldingsValue + AffluentHoldingsValue + InstitutionHoldingsValue; }
        }

        public double RetailTotalAssets
        {
            get { return RetailCash + RetailHoldingsValue; }
        }

        public double AffluentTotalAssets
        {
            get { return AffluentCash + AffluentHoldingsValue; }
        }

        public double InstitutionTotalAssets
        {
            get { return InstitutionCash + InstitutionHoldingsValue; }
        }

        /// <summary>三桶总资产合计（现金 + 持仓）。</summary>
        public double TotalAssets
        {
            get { return CashTotal + HoldingsTotal; }
        }
    }

    /// <summary>
    /// **市民 / 机构真实资金池规则**（唯一事实来源）。
    ///
    /// ===== 为什么要它（缺陷）=====
    /// 在它之前，市民买卖只是把「目标持仓市值」写进 <see cref="MarketAsset.CitizenHoldingValue"/>：
    /// **不扣现金、卖出也不产生现金**。于是
    /// <list type="bullet">
    /// <item><description>市民可以"无上限买" —— 这正是历史上"市民持仓超过总股本"的深层原因
    /// （<see cref="ShareSupplyRules"/> 只是事后夹住目标值，钱仍然凭空出现）；</description></item>
    /// <item><description>任何 tick 都算不出一条能逐项核对的资金流水，资金不守恒。</description></item>
    /// </list>
    ///
    /// ===== 现在的口径 =====
    /// <code>
    /// 每个游戏日结算一次：
    ///   收入 = (基准 × 人口 × 就业率 + 家庭财富 × 日收益率) × 波动系数 × 财政系数
    ///   支出 = Σ 各桶(该桶分到的收入 × 该桶支出比例)     // 散户比例最高
    ///   净流入 = 收入 − 支出                             // 进各桶现金
    ///
    /// 买入：必须先有钱 ⇒ 现金不足时**缩量**到可负担的市值（不是拒绝整单）
    /// 卖出：现金增加 = 成交额 − 手续费
    /// 守恒：Δ现金 == 卖出所得 − 买入支出 − 手续费 + 收入 − 支出
    /// </code>
    ///
    /// ===== 刻意保留的边界（不改别的东西）=====
    /// * **手续费率**不在这里定义：本类只**消费**调用方传入的费率（单位 %，与
    ///   <c>ExchangeStore.CitizenFeePercent</c> 同一口径），手续费实现本身不动。
    /// * **总股本可买量**仍然由 <see cref="ShareSupplyRules"/> 决定，本类只在它夹过的目标值
    ///   之上再做一次"现金够不够"的夹取。
    /// * 纯函数 / 纯数据：不读写任何引擎状态，阈值与公式都能被单测逐位钉死。
    /// </summary>
    public static class CitizenCashRules
    {
        // ===== 收入侧常量（每游戏日）=====

        /// <summary>
        /// 工资性收入的基准：每个市民每游戏日的**可投资净收入**（货币单位）。
        ///
        /// 为什么是 8：本模组里 1 货币 ≈ 真实 10 元（与 <see cref="CitizenTiers.kAffluentThreshold"/>
        /// = 500 万 ↔ 真实 50 万同一缩放比）。真实城镇居民日均可支配收入约 100 元 ⇒ 游戏内约 10；
        /// 其中真正进入股市的比例约 80% ⇒ 8。这个数只决定"城市越大、进股市的钱越多"的量级，
        /// 不改变任何守恒关系。
        /// </summary>
        public const double kIncomePerCitizenDay = 8d;

        /// <summary>
        /// 财产性收入的日收益率：家庭财富 × 万分之四 / 游戏日（≈ 年化 14.6%，
        /// 比真实的无风险利率高，因为这里把"房租 + 分红 + 利息"合并成一项）。
        ///
        /// 它让「家庭财富」这个已采集的指标真正参与资金供给（城市越富，市民越有钱买股票），
        /// 而不是只由人口决定。
        /// </summary>
        public const double kWealthYieldPerDay = 0.0004d;

        /// <summary>
        /// 收入波动系数（±18%）。用**按游戏日确定性**的伪随机（<see cref="StableUnit"/>）实现：
        /// 既有"随机成分"，又保证同一个存档重放得到同一串数字（不会因为读档而收入翻倍）。
        /// </summary>
        public const double kIncomeVolatility = 0.18d;

        /// <summary>财政系数强度：财政盈余 / 赤字对收入的影响上限 ±25%。</summary>
        public const double kFiscalInfluence = 0.25d;

        // ===== 支出侧常量（按桶的消费 / 生活成本比例）=====

        /// <summary>散户桶支出比例：可投资收入里最高的消费占比（生活成本压力最大）。</summary>
        public const double kExpenseRatioRetail = 0.55d;

        /// <summary>大户桶支出比例（生活成本占比远低于散户）。</summary>
        public const double kExpenseRatioAffluent = 0.35d;

        /// <summary>机构桶支出比例（运营成本占比最低）。</summary>
        public const double kExpenseRatioInstitution = 0.25d;

        // ===== 注资 / 结算周期 =====

        // 注：原 kSeedDays = 30（首次注资 = 30 天净收入）已在 0.6.6 废除：
        // 首日注资改为「目标池 × kSeedRatioOfTarget」，不再与人口 / 日收入挂钩。
        // 留着一个不再生效的常量，只会让后来者误判它仍在参与计算，故删除；
        // 旧口径的对照数值（30 × 人口 × 日收入）写在测试里当基准。

        /// <summary>结算周期（游戏日）。1 = 每个游戏日结算一次。</summary>
        public const int kSettleIntervalDays = 1;

        // ===== 资金池规模标定（按可交易自由流通市值，而不是按人口硬编码）=====

        /// <summary>
        /// 资金池目标 = 可交易自由流通市值 × 该比例。
        ///
        /// 为什么必须按市值标定：原先只有"人口 × 8"这一条收入式，城市即便 10 万人，
        /// 每日净流入也只有几十万，而全市场自由流通市值在十亿量级 ⇒ 市民买不动任何东西，
        /// 玩家感受到的就是"资金过少、对市场没有影响"（实测净流入/流通市值 ≈ 0.007%/日）。
        ///
        /// 80% 的含义：市民手里的**存量可投资金**与流通盘同量级（略小于盘子），
        /// 于是「市民的集体行为」能推动价格，但**不能**单方面控盘（散户永远比流通盘小）。
        /// </summary>
        public const double kPoolTargetRatioOfFloat = 0.80d;

        /// <summary>
        /// 每日向目标池补足缺口的比例（8%/日 ⇒ 约 9 个游戏日收敛到 95%）。
        ///
        /// 为什么是"补缺口"而不是"直接给固定金额"：这样池子会随市值自动成长
        /// （增发、新股上市、股价上涨都会抬高目标），不需要再调常数。
        /// </summary>
        public const double kDailyReplenishRate = 0.08d;

        /// <summary>首次注资 = 目标池的 55%（真实市民本来就有存量储蓄，不是从 0 开始）。</summary>
        public const double kSeedRatioOfTarget = 0.55d;

        /// <summary>单日补足上限 = 目标池的 50%（防一次性暴涨；正常 8% 补足率下永远不触发）。</summary>
        public const double kMaxDailyReplenishRatio = 0.50d;

        /// <summary>
        /// 市民**需求侧**的参与率：市民持股目标上限 = 可交易自由流通市值 × 该比例。
        ///
        /// 为什么必须同时抬需求侧：现金池再大，若需求上限还是 CI 给的
        /// <c>CitizenHoldingsValue</c>（成交额 × 6，10 万人口城市仅约 1125 万），
        /// 市民买到那个数就"目标达成"停手，于是 99.7% 的现金永久闲置 ——
        /// 玩家看到的仍是"资金对市场没影响"。
        ///
        /// 35% 的含义：散户 + 机构合计持有约三分之一的自由流通盘（A 股口径下偏保守），
        /// 既能明显推动价格，又不足以把流通盘买光（剩下的 65% 留给玩家与本地公司减持）。
        /// </summary>
        public const double kDemandParticipationRatio = 0.35d;

        /// <summary>资金池目标规模：可交易自由流通市值 × <see cref="kPoolTargetRatioOfFloat"/>。</summary>
        public static double PoolTarget(double freeFloatCapitalization)
        {
            if (double.IsNaN(freeFloatCapitalization) || double.IsInfinity(freeFloatCapitalization)
                || freeFloatCapitalization <= 0d)
            {
                return 0d;
            }

            return freeFloatCapitalization * kPoolTargetRatioOfFloat;
        }

        /// <summary>
        /// 当日应补足的金额（纯函数）：缺口 × 补足率，且不超过目标池的 50%。
        /// 池子已达到/超过目标 ⇒ 返回 0（不再注入；收入式仍照常结算）。
        /// </summary>
        public static double Replenish(double target, double current)
        {
            if (double.IsNaN(target) || double.IsInfinity(target) || target <= 0d)
            {
                return 0d;
            }

            if (double.IsNaN(current) || double.IsInfinity(current))
            {
                current = 0d;
            }

            double gap = target - current;
            if (gap <= 0d)
            {
                return 0d;
            }

            double amount = gap * kDailyReplenishRate;
            double cap = target * kMaxDailyReplenishRatio;
            if (cap > 0d && amount > cap)
            {
                amount = cap;
            }

            return amount > 0d ? amount : 0d;
        }

        /// <summary>首次注资金额：目标池 × <see cref="kSeedRatioOfTarget"/>。</summary>
        public static double SeedAmount(double target)
        {
            if (double.IsNaN(target) || double.IsInfinity(target) || target <= 0d)
            {
                return 0d;
            }

            return target * kSeedRatioOfTarget;
        }

        // ===== 手续费的合法区间（与 ExchangeStore 的市民费率同口径，仅用于防御性夹取）=====

        /// <summary>市民手续费率下限（%）。</summary>
        public const double kMinFeePercent = 0d;

        /// <summary>市民手续费率上限（%）。与 <c>ExchangeStore.MaxCitizenFeePercent</c> 一致。</summary>
        public const double kMaxFeePercent = 2d;

        /// <summary>相等判定容差（货币单位），断言与诊断共用。</summary>
        public const double kMoneyTolerance = 0.000001d;

        /// <summary>该桶的支出比例（消费 / 生活成本 ÷ 收入）。散户最高。</summary>
        public static double ExpenseRatio(CitizenCashBucket bucket)
        {
            switch (bucket)
            {
                case CitizenCashBucket.Retail:
                    return kExpenseRatioRetail;
                case CitizenCashBucket.Affluent:
                    return kExpenseRatioAffluent;
                default:
                    return kExpenseRatioInstitution;
            }
        }

        /// <summary>桶的中文名（诊断 / 单测输出共用一份）。</summary>
        public static string BucketLabel(CitizenCashBucket bucket)
        {
            switch (bucket)
            {
                case CitizenCashBucket.Retail:
                    return "散户";
                case CitizenCashBucket.Affluent:
                    return "大户";
                default:
                    return "机构";
            }
        }

        /// <summary>就业率 = 1 − clamp(失业率, 0, 1)。失业率越高的城市，进股市的钱越少。</summary>
        public static double EmploymentRate(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return 0d;
            }

            double unemployment = metrics.UnemploymentRate;
            if (double.IsNaN(unemployment) || double.IsInfinity(unemployment))
            {
                return 1d;
            }

            if (unemployment <= 0d)
            {
                return 1d;
            }

            if (unemployment >= 1d)
            {
                return 0d;
            }

            return 1d - unemployment;
        }

        /// <summary>
        /// 财政系数 = 1 + 0.25 × clamp((收入 − 支出) / max(1000, 支出), −1, 1)。
        ///
        /// 财政盈余的城市，市民手里更宽裕（税率低 / 补贴多）；赤字城市相反。夹在 ±25% 以内，
        /// 保证它只是"修饰"而不是"主导"。收入与支出都是 0（旧档未采集）时返回 1 ⇒ 中性。
        /// </summary>
        public static double FiscalFactor(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return 1d;
            }

            double income = metrics.Income;
            double expense = metrics.Expense;
            if (double.IsNaN(income) || double.IsInfinity(income)
                || double.IsNaN(expense) || double.IsInfinity(expense))
            {
                return 1d;
            }

            double denominator = Math.Max(1000d, expense);
            double balance = (income - expense) / denominator;
            if (double.IsNaN(balance) || double.IsInfinity(balance))
            {
                return 1d;
            }

            if (balance < -1d)
            {
                balance = -1d;
            }
            else if (balance > 1d)
            {
                balance = 1d;
            }

            return 1d + kFiscalInfluence * balance;
        }

        /// <summary>波动系数（1 − 18% .. 1 + 18%），按 (游戏日, salt) 确定性伪随机。</summary>
        public static double VolatilityFactor(int dayIndex, int salt)
        {
            double unit = StableUnit(dayIndex, salt);
            return 1d - kIncomeVolatility + 2d * kIncomeVolatility * unit;
        }

        /// <summary>
        /// 确定性伪随机（0 ≤ x &lt; 1），FNV-1a + 位混合。
        ///
        /// **刻意不用 `Random`**：`Random` 是进程级状态，读档 / 重放 / 同一天的两次调用都会得到
        /// 不同的值 ⇒ 收入不再可复核，断言也钉不住。这里只依赖 (dayIndex, salt)，同一存档
        /// 永远得到同一串收入。
        /// </summary>
        public static double StableUnit(int dayIndex, int salt)
        {
            unchecked
            {
                uint hash = 2166136261u;
                hash = (hash ^ (uint)dayIndex) * 16777619u;
                hash = (hash ^ (uint)salt) * 16777619u;
                hash ^= hash >> 13;
                hash = hash * 1274126177u;
                hash ^= hash >> 16;
                return (hash & 0x00FFFFFFu) / 16777216d;
            }
        }

        /// <summary>
        /// 一个游戏日的**总收入**（工资性 + 财产性，乘以波动与财政系数）。
        /// 人口 ≤ 0 且家庭财富 ≤ 0 时返回 0（空城没有投资者）。
        /// </summary>
        public static double DailyIncome(CityMetrics metrics, int dayIndex)
        {
            if (metrics == null)
            {
                return 0d;
            }

            long population = metrics.Population > 0L ? metrics.Population : 0L;
            double employment = EmploymentRate(metrics);
            double wageIncome = kIncomePerCitizenDay * population * employment;

            double wealth = metrics.HouseholdWealth;
            if (double.IsNaN(wealth) || double.IsInfinity(wealth) || wealth < 0d)
            {
                wealth = 0d;
            }

            double wealthIncome = wealth * kWealthYieldPerDay;
            double gross = (wageIncome + wealthIncome) * VolatilityFactor(dayIndex, 0x51C7) * FiscalFactor(metrics);
            if (double.IsNaN(gross) || double.IsInfinity(gross) || gross < 0d)
            {
                return 0d;
            }

            return gross;
        }

        /// <summary>
        /// 按三桶权重把一天的收入拆成「收入 / 支出 / 净流入」。
        ///
        /// 权重口径与 <see cref="CitizenTiers.BucketWeights"/> 完全一致（调用方传入），
        /// 三项权重之和保证为 1；全 0 时退化为「全部记散户」（与旧版单一池的行为一致）。
        /// </summary>
        public static CitizenCashSettlement Settle(
            CityMetrics metrics,
            int dayIndex,
            double retailWeight,
            double affluentWeight,
            double institutionWeight)
        {
            CitizenCashSettlement settlement = new CitizenCashSettlement();
            settlement.DayIndex = dayIndex;
            settlement.Population = metrics == null || metrics.Population < 0L ? 0L : metrics.Population;
            settlement.EmploymentRate = EmploymentRate(metrics);

            double gross = DailyIncome(metrics, dayIndex);
            double retail;
            double affluent;
            double institution;
            NormalizeWeights(retailWeight, affluentWeight, institutionWeight, out retail, out affluent, out institution);

            double grossRetail = gross * retail;
            double grossAffluent = gross * affluent;
            double grossInstitution = gross * institution;

            settlement.GrossIncome = gross;
            settlement.Expense = grossRetail * kExpenseRatioRetail
                + grossAffluent * kExpenseRatioAffluent
                + grossInstitution * kExpenseRatioInstitution;
            settlement.NetIncome = settlement.GrossIncome - settlement.Expense;
            settlement.RetailNet = grossRetail * (1d - kExpenseRatioRetail);
            settlement.AffluentNet = grossAffluent * (1d - kExpenseRatioAffluent);
            settlement.InstitutionNet = grossInstitution * (1d - kExpenseRatioInstitution);
            return settlement;
        }

        /// <summary>把三桶权重现场归一（逐项 clamp ≥ 0，和恰为 1；全 0 ⇒ 全记散户）。</summary>
        public static void NormalizeWeights(
            double retailWeight,
            double affluentWeight,
            double institutionWeight,
            out double retail,
            out double affluent,
            out double institution)
        {
            retail = SafeWeight(retailWeight);
            affluent = SafeWeight(affluentWeight);
            institution = SafeWeight(institutionWeight);
            double sum = retail + affluent + institution;
            if (sum <= 0d || double.IsNaN(sum) || double.IsInfinity(sum))
            {
                retail = 1d;
                affluent = 0d;
                institution = 0d;
                return;
            }

            retail /= sum;
            affluent /= sum;
            institution /= sum;
        }

        /// <summary>成交额对应的手续费（费率单位 %，0..2）。</summary>
        public static double FeeOn(double notional, double feePercent)
        {
            double rate = ClampFeePercent(feePercent) / 100d;
            if (rate <= 0d)
            {
                return 0d;
            }

            double value = Math.Abs(notional);
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return 0d;
            }

            double fee = value * rate;
            if (double.IsNaN(fee) || double.IsInfinity(fee) || fee < 0d)
            {
                return 0d;
            }

            return fee;
        }

        /// <summary>
        /// **买入缩量**：这笔买入最多能花多少钱（返回**可负担的买入市值**，已含手续费）。
        ///
        /// `可负担市值 = 现金 ÷ (1 + 费率)`，再与期望值取小。
        /// 负数 / NaN 一律按 0 处理（宁可买不到，也不许超支）。
        /// </summary>
        public static double AffordableBuyValue(double cash, double feePercent, double desiredValue)
        {
            if (double.IsNaN(desiredValue) || double.IsInfinity(desiredValue) || desiredValue <= 0d)
            {
                return 0d;
            }

            double available = cash;
            if (double.IsNaN(available) || double.IsInfinity(available) || available <= 0d)
            {
                return 0d;
            }

            double rate = ClampFeePercent(feePercent) / 100d;
            double affordable = available / (1d + rate);
            if (double.IsNaN(affordable) || double.IsInfinity(affordable) || affordable <= 0d)
            {
                return 0d;
            }

            return affordable < desiredValue ? affordable : desiredValue;
        }

        /// <summary>把费率夹进合法区间（0..2 %），NaN / Infinity ⇒ 0。</summary>
        public static double ClampFeePercent(double feePercent)
        {
            if (double.IsNaN(feePercent) || double.IsInfinity(feePercent) || feePercent <= kMinFeePercent)
            {
                return kMinFeePercent;
            }

            return feePercent > kMaxFeePercent ? kMaxFeePercent : feePercent;
        }

        /// <summary>现金夹取：NaN / Infinity / 负数一律 0（资金池绝不允许负现金）。</summary>
        public static double ClampCash(double cash)
        {
            if (double.IsNaN(cash) || double.IsInfinity(cash) || cash < 0d)
            {
                return 0d;
            }

            return cash;
        }

        /// <summary>
        /// 按三桶权重把一笔金额拆成三份，**和永远等于入参**（余数给权重最大的那一桶）。
        ///
        /// 为什么必须这样拆：断言③要求逐项核对，"三份之和比总额少 1e-16"会让守恒等式
        /// 每拍都差一点点，久了就会漂移；把余数显式塞给一桶即可做到**精确求和**。
        /// </summary>
        public static void SplitValue(
            double amount,
            double retailWeight,
            double affluentWeight,
            double institutionWeight,
            out double retail,
            out double affluent,
            out double institution)
        {
            retail = 0d;
            affluent = 0d;
            institution = 0d;
            if (double.IsNaN(amount) || double.IsInfinity(amount) || amount == 0d)
            {
                return;
            }

            double r;
            double a;
            double i;
            NormalizeWeights(retailWeight, affluentWeight, institutionWeight, out r, out a, out i);

            retail = amount * r;
            affluent = amount * a;
            institution = amount * i;

            // 余数给权重最大的桶 ⇒ 三份之和与 amount **逐位相等**。
            double remainder = amount - retail - affluent - institution;
            if (r >= a && r >= i)
            {
                retail += remainder;
            }
            else if (a >= i)
            {
                affluent += remainder;
            }
            else
            {
                institution += remainder;
            }
        }

        /// <summary>守恒核对：返回 实际Δ现金 − 应有Δ现金 的漂移。</summary>
        public static double ConservationDrift(
            double cashDelta,
            double sellValue,
            double buyValue,
            double fee,
            double income,
            double expense)
        {
            double expected = sellValue - buyValue - fee + income - expense;
            double drift = cashDelta - expected;
            if (double.IsNaN(drift) || double.IsInfinity(drift))
            {
                return double.MaxValue;
            }

            return drift;
        }

        /// <summary>守恒容差（绝对 + 相对）：金额越大，允许的浮点误差越大。</summary>
        public static double ConservationTolerance(double scale)
        {
            double magnitude = Math.Abs(scale);
            if (double.IsNaN(magnitude) || double.IsInfinity(magnitude))
            {
                return kMoneyTolerance;
            }

            return kMoneyTolerance + magnitude * 1e-9d;
        }

        private static double SafeWeight(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d)
            {
                return 0d;
            }

            return value;
        }
    }
}
