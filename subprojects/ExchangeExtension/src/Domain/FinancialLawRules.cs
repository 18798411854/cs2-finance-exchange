using System;
using System.Collections.Generic;

namespace ExchangeExtension.Domain
{
    /// <summary>
    /// 一次嫌疑度评估的输入：全部是**可观测代理**（契约 §1）。
    ///
    /// 游戏没有"市民逐笔交易记录"，因此下面的量都是能从存档/主模组快照直接读到的代理量：
    /// <list type="bullet">
    /// <item><description>家庭财产 <c>Household.m_Resources</c></description></item>
    /// <item><description>教育程度 <c>CitizenFlags.EducationBit1..3</c></description></item>
    /// <item><description>市场成交量（全市场当日成交量合计）</description></item>
    /// <item><description>市场波动率</description></item>
    /// <item><description>市民持仓集中度（最高单一标的占市民持仓市值的比例）</description></item>
    /// <item><description>异常交易警示次数 alertCount</description></item>
    /// </list>
    /// </summary>
    [Serializable]
    public struct SuspicionInputs
    {
        /// <summary>家庭财产（Household.m_Resources，元）。</summary>
        public int HouseholdResources;

        /// <summary>教育等级 0..4，解码方式与游戏 <c>Citizen.GetEducationLevel()</c> 一致。</summary>
        public int EducationLevel;

        /// <summary>市场侧：全市场当日成交量合计。</summary>
        public double Volume;

        /// <summary>市场侧：波动率（0.25 = 25%）。</summary>
        public double Volatility;

        /// <summary>市场侧：市民持仓集中度 0..1（最高单一标的占比）。</summary>
        public double Concentration;

        /// <summary>市场侧：异常交易警示次数。</summary>
        public int AlertCount;
    }

    /// <summary>一次嫌疑度评估的结论（用哪条条文、嫌疑度多少、是否够判决线）。</summary>
    [Serializable]
    public sealed class LawVerdict
    {
        /// <summary>是否达到判决线。</summary>
        public bool Convict;

        /// <summary>命中的条文 id；没有任何启用条文时为空串。</summary>
        public string ArticleId;

        /// <summary>命中的条文名（已本地化）；没有则为空串。</summary>
        public string ArticleName;

        /// <summary>嫌疑度 0..100（取所有**启用**条文里的最高值）。</summary>
        public double Suspicion;

        public LawVerdict()
        {
            ArticleId = string.Empty;
            ArticleName = string.Empty;
        }
    }

    /// <summary>
    /// 金融法规与投机倒把执法的**纯规则**（不依赖 Unity / 游戏程序集，可单测）。
    ///
    /// 所有公式都以**具名常量**给出，量纲写在注释里，界面上的说明文案与之对齐，
    /// 这样玩家能看懂"为什么我被判了"。
    /// </summary>
    public static class FinancialLawRules
    {
        /// <summary>稳定 id 前缀（与 ListingSystem.kCompanyIdPrefix 同样的思路）。</summary>
        public const string kCitizenIdPrefix = "CIT";

        // =====================================================================
        // 一、嫌疑度模型的量纲常量
        //
        // 每个分量先归一化到 0..1，再按条文各自的权重线性加权，
        // 最后 ×100 得到 0..100 的嫌疑度。
        // **每条条文的权重之和都必须是 1**，否则量纲会漂（单测会校验这一点）。
        // =====================================================================

        /// <summary>家庭财产归一化下界：1000 元（低于此视为没有投机能力）。</summary>
        public const double kWealthScoreMin = 1000d;

        /// <summary>家庭财产归一化上界：1000 万元（达到即财富分满分）。</summary>
        public const double kWealthScoreMax = 10000000d;

        /// <summary>教育等级上限（游戏 GetEducationLevel() 取值为 0..4）。</summary>
        public const int kMaxEducationLevel = 4;

        /// <summary>成交量参考满量：全市场当日成交量合计 50000 即成交分满分。</summary>
        public const double kVolumeReference = 50000d;

        /// <summary>波动率参考满量：波动率 0.5（50%）即波动分满分。</summary>
        public const double kVolatilityReference = 0.5d;

        /// <summary>持仓集中度参考满量：最高单一标的占比 100% 即集中分满分。</summary>
        public const double kConcentrationReference = 1d;

        /// <summary>异常交易警示参考满量：20 次警示即警示分满分。</summary>
        public const double kAlertReference = 20d;

        /// <summary>偏离度参考满量：对数财富偏离 + 教育偏离合计达到 2 即满分。</summary>
        public const double kDeviationReference = 2d;

        /// <summary>社会平均家庭财产（对数偏离的基准），单位元。</summary>
        public const double kMeanHouseholdResources = 50000d;

        /// <summary>社会平均教育等级。</summary>
        public const double kMeanEducationLevel = 2d;

        /// <summary>教育偏离换算系数：1 级教育 ≈ 0.25 个对数财富单位。</summary>
        public const double kEducationDeviationScale = 0.25d;

        // ===== 条文权重（每条内部之和 = 1）=====

        /// <summary>禁止过度投机：成交量 × 家庭财产。</summary>
        public const double kTradingWealthWeight = 0.50d;
        public const double kTradingVolumeWeight = 0.50d;

        /// <summary>禁止高杠杆投机：杠杆强度（以**波动率**作代理）× 家庭财产。</summary>
        public const double kLeverageWealthWeight = 0.45d;
        public const double kLeverageVolatilityWeight = 0.40d;
        public const double kLeverageVolumeWeight = 0.15d;

        /// <summary>禁止操纵市场：异常交易警示 × 教育程度。</summary>
        public const double kManipulationAlertWeight = 0.35d;
        public const double kManipulationVolumeWeight = 0.30d;
        public const double kManipulationEducationWeight = 0.20d;
        public const double kManipulationConcentrationWeight = 0.15d;

        /// <summary>禁止囤积居奇：持仓集中度 × 家庭财产。</summary>
        public const double kHoardingConcentrationWeight = 0.55d;
        public const double kHoardingWealthWeight = 0.25d;
        public const double kHoardingVolatilityWeight = 0.20d;

        /// <summary>禁止内幕交易：教育与财富显著偏离均值。</summary>
        public const double kInsiderDeviationWeight = 0.60d;
        public const double kInsiderEducationWeight = 0.25d;
        public const double kInsiderWealthWeight = 0.15d;

        // =====================================================================
        // 二、参数规范化
        // =====================================================================

        /// <summary>嫌疑阈值夹到 0..100（契约 §4）。</summary>
        public static double NormalizeThreshold(double value)
        {
            return ExtensionRules.Clamp(Safe(value), 0d, 100d);
        }

        /// <summary>基准刑期夹到 1..360 游戏日（契约 §4）。</summary>
        public static int NormalizeJailDays(int value)
        {
            return (int)ExtensionRules.Clamp(value, FinancialLawState.kMinJailDays, FinancialLawState.kMaxJailDays);
        }

        /// <summary>没收比例夹到 0..100（%）。</summary>
        public static double NormalizeConfiscationPercent(double value)
        {
            return ExtensionRules.Clamp(Safe(value), 0d, 100d);
        }

        /// <summary>把 NaN / Infinity 统一当 0（与通胀度量同样的脏数据防护）。</summary>
        public static double Safe(double value)
        {
            return InflationRules.Safe(value);
        }

        /// <summary>结果夹到 0..100 的嫌疑度。</summary>
        public static double Clamp100(double value)
        {
            return ExtensionRules.Clamp(Safe(value), 0d, 100d);
        }

        // =====================================================================
        // 三、条文开关
        // =====================================================================

        public static LawArticleState FindArticle(FinancialLawState state, string articleId)
        {
            if (state == null || state.Articles == null || string.IsNullOrEmpty(articleId))
            {
                return null;
            }

            for (int i = 0; i < state.Articles.Count; i++)
            {
                LawArticleState entry = state.Articles[i];
                if (entry != null && string.Equals(entry.ArticleId, articleId, StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>某条条文当前是否启用（未知条文一律视为未启用）。</summary>
        public static bool IsArticleEnabled(FinancialLawState state, string articleId)
        {
            LawArticleState entry = FindArticle(state, articleId);
            return entry != null && entry.Enabled;
        }

        /// <summary>启用/停用某条条文。返回是否发生了变化。</summary>
        public static bool SetArticleEnabled(FinancialLawState state, string articleId, bool enabled)
        {
            LawArticleState entry = FindArticle(state, articleId);
            if (entry == null)
            {
                return false;
            }

            if (entry.Enabled == enabled)
            {
                return false;
            }

            entry.Enabled = enabled;
            return true;
        }

        /// <summary>切换某条条文（界面 toggleArticle）。返回是否发生了变化。</summary>
        public static bool ToggleArticle(FinancialLawState state, string articleId)
        {
            LawArticleState entry = FindArticle(state, articleId);
            if (entry == null)
            {
                return false;
            }

            entry.Enabled = !entry.Enabled;
            return true;
        }

        /// <summary>是否至少有一条条文启用。</summary>
        public static bool AnyArticleEnabled(FinancialLawState state)
        {
            if (state == null || state.Articles == null)
            {
                return false;
            }

            for (int i = 0; i < state.Articles.Count; i++)
            {
                LawArticleState entry = state.Articles[i];
                if (entry != null && entry.Enabled)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 当前是否应当执法：总开关打开 **且** 至少一条条文启用（契约 §2：
        /// 全部关闭或总开关关闭时停止执法）。
        /// </summary>
        public static bool CanEnforce(FinancialLawState state)
        {
            if (state == null)
            {
                return false;
            }

            state.EnsureInitialized();
            return state.Enabled && AnyArticleEnabled(state);
        }

        // =====================================================================
        // 四、嫌疑度分量（全部归一化到 0..1）
        // =====================================================================

        /// <summary>
        /// 财富分：对家庭财产取 log10 后线性归一化到 [1000, 1000万]。
        /// 用对数是因为财富分布跨好几个数量级，线性映射会让中产全部挤在 0 附近。
        /// </summary>
        public static double WealthScore(double householdResources)
        {
            double resources = Safe(householdResources);
            if (resources <= kWealthScoreMin)
            {
                return 0d;
            }

            double value = Math.Log10(1d + resources);
            double min = Math.Log10(1d + kWealthScoreMin);
            double max = Math.Log10(1d + kWealthScoreMax);
            return ExtensionRules.Normalize(value, min, max);
        }

        /// <summary>教育分：教育等级 / 4。</summary>
        public static double EducationScore(int educationLevel)
        {
            double level = educationLevel;
            return ExtensionRules.Normalize(level, 0d, kMaxEducationLevel);
        }

        /// <summary>成交分：全市场成交量 / 50000。</summary>
        public static double VolumeScore(double volume)
        {
            return ExtensionRules.Normalize(Safe(volume), 0d, kVolumeReference);
        }

        /// <summary>波动分：波动率 / 0.5。</summary>
        public static double VolatilityScore(double volatility)
        {
            return ExtensionRules.Normalize(Safe(volatility), 0d, kVolatilityReference);
        }

        /// <summary>集中分：最高单一标的占比 / 100%。</summary>
        public static double ConcentrationScore(double concentration)
        {
            return ExtensionRules.Normalize(Safe(concentration), 0d, kConcentrationReference);
        }

        /// <summary>警示分：异常交易警示次数 / 20。</summary>
        public static double AlertScore(double alertCount)
        {
            return ExtensionRules.Normalize(Safe(alertCount), 0d, kAlertReference);
        }

        /// <summary>
        /// 偏离分：**高于**社会均值的对数财富偏离 + 教育偏离×0.25，归一化到 [0, 2]。
        ///
        /// 取**单侧**（只看高于均值的一侧）是有意的模型决策：
        /// 内幕交易依赖的是信息与资源优势，**低于**均值的贫穷/低教育市民不构成嫌疑。
        /// 若取双侧，一个无家可归、未受教育的市民会得到 60 分"内幕交易嫌疑"，
        /// 那显然荒谬。单侧也让"所有代理都为 0 → 嫌疑度 0"这条不变量成立。
        /// </summary>
        public static double DeviationScore(double householdResources, int educationLevel)
        {
            double resources = Safe(householdResources);
            double wealthGap = Math.Log10(1d + resources) - Math.Log10(1d + kMeanHouseholdResources);
            if (wealthGap < 0d)
            {
                wealthGap = 0d;
            }

            double educationGap = (educationLevel - kMeanEducationLevel) * kEducationDeviationScale;
            if (educationGap < 0d)
            {
                educationGap = 0d;
            }

            return ExtensionRules.Normalize(wealthGap + educationGap, 0d, kDeviationReference);
        }

        // =====================================================================
        // 五、按条文计算嫌疑度
        // =====================================================================

        /// <summary>
        /// 计算某条条文下的嫌疑度 0..100。未知条文返回 0。
        ///
        /// 公式（每项权重之和 = 1，因此结果天然落在 0..100）：
        /// <code>
        /// excessive_trading    100 × (0.50·财富 + 0.50·成交量)
        /// excessive_leverage   100 × (0.45·财富 + 0.40·波动 + 0.15·成交量)
        /// market_manipulation  100 × (0.35·警示 + 0.30·成交量 + 0.20·教育 + 0.15·集中)
        /// hoarding             100 × (0.55·集中 + 0.25·财富 + 0.20·波动)
        /// insider_trading      100 × (0.60·偏离 + 0.25·教育 + 0.15·财富)
        /// </code>
        /// </summary>
        public static double SuspicionOf(string articleId, SuspicionInputs inputs)
        {
            if (string.IsNullOrEmpty(articleId))
            {
                return 0d;
            }

            double wealth = WealthScore(inputs.HouseholdResources);
            double education = EducationScore(inputs.EducationLevel);
            double volume = VolumeScore(inputs.Volume);
            double volatility = VolatilityScore(inputs.Volatility);
            double concentration = ConcentrationScore(inputs.Concentration);
            double alert = AlertScore(inputs.AlertCount);

            double score;
            if (string.Equals(articleId, FinancialLawCatalog.ExcessiveTrading, StringComparison.Ordinal))
            {
                score = kTradingWealthWeight * wealth + kTradingVolumeWeight * volume;
            }
            else if (string.Equals(articleId, FinancialLawCatalog.ExcessiveLeverage, StringComparison.Ordinal))
            {
                score = kLeverageWealthWeight * wealth
                    + kLeverageVolatilityWeight * volatility
                    + kLeverageVolumeWeight * volume;
            }
            else if (string.Equals(articleId, FinancialLawCatalog.MarketManipulation, StringComparison.Ordinal))
            {
                score = kManipulationAlertWeight * alert
                    + kManipulationVolumeWeight * volume
                    + kManipulationEducationWeight * education
                    + kManipulationConcentrationWeight * concentration;
            }
            else if (string.Equals(articleId, FinancialLawCatalog.Hoarding, StringComparison.Ordinal))
            {
                score = kHoardingConcentrationWeight * concentration
                    + kHoardingWealthWeight * wealth
                    + kHoardingVolatilityWeight * volatility;
            }
            else if (string.Equals(articleId, FinancialLawCatalog.InsiderTrading, StringComparison.Ordinal))
            {
                double deviation = DeviationScore(inputs.HouseholdResources, inputs.EducationLevel);
                score = kInsiderDeviationWeight * deviation
                    + kInsiderEducationWeight * education
                    + kInsiderWealthWeight * wealth;
            }
            else
            {
                return 0d;
            }

            return Clamp100(score * 100d);
        }

        /// <summary>
        /// 某条条文的权重之和（单测用它保证量纲恒等于 0..100）。
        /// 未知条文返回 0。
        /// </summary>
        public static double TotalWeight(string articleId)
        {
            if (string.Equals(articleId, FinancialLawCatalog.ExcessiveTrading, StringComparison.Ordinal))
            {
                return kTradingWealthWeight + kTradingVolumeWeight;
            }

            if (string.Equals(articleId, FinancialLawCatalog.ExcessiveLeverage, StringComparison.Ordinal))
            {
                return kLeverageWealthWeight + kLeverageVolatilityWeight + kLeverageVolumeWeight;
            }

            if (string.Equals(articleId, FinancialLawCatalog.MarketManipulation, StringComparison.Ordinal))
            {
                return kManipulationAlertWeight + kManipulationVolumeWeight
                    + kManipulationEducationWeight + kManipulationConcentrationWeight;
            }

            if (string.Equals(articleId, FinancialLawCatalog.Hoarding, StringComparison.Ordinal))
            {
                return kHoardingConcentrationWeight + kHoardingWealthWeight + kHoardingVolatilityWeight;
            }

            if (string.Equals(articleId, FinancialLawCatalog.InsiderTrading, StringComparison.Ordinal))
            {
                return kInsiderDeviationWeight + kInsiderEducationWeight + kInsiderWealthWeight;
            }

            return 0d;
        }

        /// <summary>
        /// 综合判决：在**所有启用条文**里取嫌疑度最高的一条，
        /// 再与阈值比较。并列时按目录顺序取靠前者（保证可复现）。
        /// </summary>
        public static LawVerdict Evaluate(FinancialLawState state, SuspicionInputs inputs, string language)
        {
            LawVerdict verdict = new LawVerdict();
            if (state == null)
            {
                return verdict;
            }

            state.EnsureInitialized();

            FinancialLawArticle[] all = FinancialLawCatalog.All();
            for (int i = 0; i < all.Length; i++)
            {
                FinancialLawArticle article = all[i];
                if (!IsArticleEnabled(state, article.Id))
                {
                    continue;
                }

                double suspicion = SuspicionOf(article.Id, inputs);
                if (verdict.ArticleId.Length == 0 || suspicion > verdict.Suspicion)
                {
                    verdict.ArticleId = article.Id;
                    verdict.ArticleName = article.Name(language);
                    verdict.Suspicion = suspicion;
                }
            }

            if (verdict.ArticleId.Length == 0)
            {
                return verdict;
            }

            verdict.Convict = verdict.Suspicion >= NormalizeThreshold(state.SuspicionThreshold);
            return verdict;
        }

        // =====================================================================
        // 六、判决：刑期与没收
        // =====================================================================

        /// <summary>
        /// 刑期按嫌疑度缩放（契约 §5.5 逐字）：
        /// <code>jailDays = round(基准刑期 × (0.5 + 嫌疑度 / 200))</code>
        /// 结果夹在 [1, 720]。
        ///
        /// 注意：<c>Criminal.m_JailTime</c> 是 UInt16（上限 65535），720 远未溢出。
        /// </summary>
        public static int JailDaysFor(int baseJailDays, double suspicion)
        {
            double baseDays = NormalizeJailDays(baseJailDays);
            double ratio = 0.5d + Clamp100(suspicion) / 200d;
            double raw = baseDays * ratio;
            int days = (int)Math.Round(raw, MidpointRounding.AwayFromZero);
            return (int)ExtensionRules.Clamp(
                days, FinancialLawState.kMinImposedJailDays, FinancialLawState.kMaxImposedJailDays);
        }

        /// <summary>
        /// 没收金额 = 家庭财产 × 没收比例（%）。
        /// **保底 0，不可为负**，也不会超过家庭财产本身。
        /// 向下取整（不能凭空多出钱）。
        /// </summary>
        public static int ConfiscationFor(int householdResources, double confiscationPercent)
        {
            int resources = householdResources < 0 ? 0 : householdResources;
            double percent = NormalizeConfiscationPercent(confiscationPercent);
            double amount = resources * percent / 100d;
            int whole = (int)Math.Floor(amount + 0.0000001d);
            if (whole < 0)
            {
                whole = 0;
            }

            return whole > resources ? resources : whole;
        }

        /// <summary>刑期结束的游戏日 = 判决日 + 刑期。</summary>
        public static int SentenceEndDayFor(int dayIndex, int jailDays)
        {
            int days = (int)ExtensionRules.Clamp(
                jailDays, FinancialLawState.kMinImposedJailDays, FinancialLawState.kMaxImposedJailDays);
            return dayIndex + days;
        }

        /// <summary>
        /// 剩余刑期（游戏日），夹在 [1, 720]。
        /// 游戏层用它把 <c>Criminal.m_JailTime</c> 重新对齐到**子项目自己的排期**上
        /// （游戏的 <c>CriminalJob</c> 也会自己递减它，不对齐就可能被提前放走）。
        /// </summary>
        public static int RemainingJailDays(int sentenceEndDay, int dayIndex)
        {
            return (int)ExtensionRules.Clamp(
                sentenceEndDay - dayIndex,
                FinancialLawState.kMinImposedJailDays,
                FinancialLawState.kMaxImposedJailDays);
        }

        // =====================================================================
        // 九、押送进监狱的**纯决策**（供游戏层调用；本身不做任何游戏写入）
        //
        // 口径与游戏一致（IL 已核对）：
        //   * 监狱"床位" = 监狱建筑实体上 Occupant 缓冲区的长度，
        //     容量 = 该建筑 prefab 的 PrisonData.m_PrisonerCapacity
        //     （Game.UI.InGame.PoliceInfoviewUISystem/PrisonJob 就是这么统计的）；
        //   * 押送 = 给市民加一条 TripNeeded { m_Purpose = GoingToPrison(19),
        //     m_TargetAgent = 监狱建筑, m_Priority = 128 } 并移除 TravelPurpose，
        //     剩下的交给游戏自己的出行/抵达系统。
        // =====================================================================

        /// <summary>出行需求里"前往监狱"的目的，与游戏 <c>Purpose.GoingToPrison</c> 逐字一致。</summary>
        public const int kPurposeGoingToPrison = 19;

        /// <summary>押送出行需求的优先级（与游戏 GoToPrison 里写的 128 一致）。</summary>
        public const byte kPrisonTripPriority = 128;

        /// <summary>
        /// 在候选监狱里挑**第一所有空床位**的，返回下标；没有监狱或全部满员返回 -1。
        /// 只按"容量 vs 当前占用"判断，与游戏 PrisonJob 的统计口径完全相同。
        /// </summary>
        public static int SelectPrisonWithSpace(int[] capacities, int[] occupancies)
        {
            if (capacities == null || occupancies == null)
            {
                return -1;
            }

            int count = capacities.Length < occupancies.Length ? capacities.Length : occupancies.Length;
            for (int i = 0; i < count; i++)
            {
                int capacity = capacities[i];
                int occupancy = occupancies[i] < 0 ? 0 : occupancies[i];
                if (capacity > 0 && occupancy < capacity)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// 是否**还需要**补上"抵达监狱"的那一步（本模组当前使用的主机制）。
        ///
        /// 背景（IL 已核对）：只写 <c>TripNeeded{GoingToPrison}</c> 是**不够**的 ——
        /// <c>CitizenArriveJob</c> 的 <c>GoingToPrison</c> 分支要求
        /// <c>CurrentBuilding</c> 此刻已经是监狱，否则只会移除 <c>TravelPurpose</c>。
        /// 因此要把游戏自己在"抵达"时写的两个组件补上
        /// （<c>CurrentBuilding = 监狱</c> + <c>Arrived</c> 置位），
        /// 之后**仍由游戏自己**把市民写进监狱的 <c>Occupant</c>。
        ///
        /// 幂等：已经指向该监狱、且已经是它的占用者 → 不需要再写。
        /// </summary>
        public static bool NeedsArrivalFinalization(bool insidePrisonBuilding, bool alreadyOccupant)
        {
            return !(insidePrisonBuilding && alreadyOccupant);
        }

        /// <summary>
        /// 兜底"直接落位"是否还需要写入 <c>Occupant</c>。
        ///
        /// ⚠️ 这条路径**绕过游戏的行程簿记**（正常只有 <c>ArriveJob</c> 会写 <c>Occupant</c>），
        /// 因此它由**默认关闭**的设置项控制；释放时用
        /// <see cref="NeedsOccupancyCleanup"/> 做对称清理。
        /// </summary>
        public static bool NeedsDirectOccupancy(bool alreadyOccupant)
        {
            return !alreadyOccupant;
        }

        /// <summary>
        /// 是否**还需要**给该市民补一条"前往监狱"的出行需求。
        ///
        /// **注意**：这条"行程方案"单独使用已被 IL 否证（见
        /// <see cref="NeedsArrivalFinalization"/> 的说明）—— 保留它只是为了给
        /// 回归测试与将来可能的"先走路再落位"玩法留一个纯函数入口。
        /// </summary>
        public static bool NeedsPrisonEscort(bool alreadyGoingToPrison, bool alreadyInsidePrison)
        {
            return !alreadyGoingToPrison && !alreadyInsidePrison;
        }

        /// <summary>
        /// 刷新某条判决记录里的**姓名**（公示名单 + 在押登记表同步）。
        ///
        /// **为什么需要它**：姓名是判决那一刻解析出来并存进存档的。
        /// 早期版本的格式化器把「具名占位符」按出现顺序拼接（会把
        /// <c>{LAST_NAME}·{FIRST_NAME}</c> 拼成 <c>FIRST_NAME·阿尔伯特</c>），
        /// 这些**错误姓名已经写进存档**；修好解析器并不会自动改写旧记录，
        /// 所以每天对账时用真名覆盖一次，让老存档里的名单也能自愈。
        /// 返回是否发生了变化。
        /// </summary>
        public static bool UpdateConvictionName(FinancialLawState state, string citizenId, string name)
        {
            if (state == null || string.IsNullOrEmpty(citizenId) || string.IsNullOrEmpty(name))
            {
                return false;
            }

            bool changed = false;

            ConvictionRecord publicRecord = FindConviction(state, citizenId);
            if (publicRecord != null && !string.Equals(publicRecord.Name, name, StringComparison.Ordinal))
            {
                publicRecord.Name = name;
                changed = true;
            }

            ConvictionRecord activeRecord = FindActiveSentence(state, citizenId);
            if (activeRecord != null && !string.Equals(activeRecord.Name, name, StringComparison.Ordinal))
            {
                activeRecord.Name = name;
                changed = true;
            }

            return changed;
        }

        /// <summary>出行需求缓冲里是否已存在一条"前往监狱"（幂等判定的输入）。</summary>
        public static bool ContainsGoingToPrison(int[] purposes)
        {
            if (purposes == null)
            {
                return false;
            }

            for (int i = 0; i < purposes.Length; i++)
            {
                if (purposes[i] == kPurposeGoingToPrison)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 释放时是否要清理监狱的占用记录。
        ///
        /// 注意这与"新增占用"是两回事：新增占用交给游戏自己的抵达逻辑
        /// （我们**不**往 Occupant 里塞人）；这里只是把**已经不该再占用**的那一条清掉
        /// —— 游戏自身的 <c>CriminalJob</c> 在监狱停用时也是这么移除的，
        /// 否则囚犯人数会只增不减。
        /// </summary>
        public static bool NeedsOccupancyCleanup(bool released, bool currentlyInsidePrison)
        {
            return released && currentlyInsidePrison;
        }

        /// <summary>
        /// 押送前提：真的找到了一所有空床位的监狱。
        /// 否则**跳过押送**（仍然照常判决：罪犯身份、幸福感、出行限制与公示记录都不受影响）。
        /// </summary>
        public static bool CanEscort(int prisonIndex)
        {
            return prisonIndex >= 0;
        }

        /// <summary>记录上的刑期结束日（老存档缺字段时按刑期推算）。</summary>
        public static int EndDayOf(ConvictionRecord record)
        {
            if (record == null)
            {
                return 0;
            }

            if (record.SentenceEndDay > record.DayIndex)
            {
                return record.SentenceEndDay;
            }

            return SentenceEndDayFor(record.DayIndex, record.JailDays);
        }

        /// <summary>刑期是否已满（到达或越过结束日即应释放）。</summary>
        public static bool IsSentenceServed(ConvictionRecord record, int dayIndex)
        {
            if (record == null || record.Released)
            {
                return false;
            }

            return dayIndex >= EndDayOf(record);
        }

        // =====================================================================
        // 七、市民标识与年龄/教育解码
        // =====================================================================

        /// <summary>由实体序号生成稳定的 citizenId（同一市民永远得到同一个 id）。</summary>
        public static string CitizenIdFor(int entityIndex)
        {
            int index = entityIndex < 0 ? 0 : entityIndex;
            return kCitizenIdPrefix + index.ToString("D6");
        }

        /// <summary>包含 ECS 版本的市民标识，避免实体序号复用后误判为原市民。</summary>
        public static string CitizenIdFor(int entityIndex, int entityVersion)
        {
            return CitizenIdFor(entityIndex) + ":" + (entityVersion < 0 ? 0 : entityVersion).ToString("X8");
        }

        public static int EntityVersionFromCitizenId(string citizenId)
        {
            if (string.IsNullOrEmpty(citizenId))
            {
                return -1;
            }

            int separator = citizenId.IndexOf(':');
            if (separator < 0 || separator != citizenId.LastIndexOf(':')
                || EntityIndexFromCitizenId(citizenId.Substring(0, separator)) < 0)
            {
                return -1;
            }

            string hex = citizenId.Substring(separator + 1);
            if (hex.Length != 8)
            {
                return -1;
            }

            int version = 0;
            for (int i = 0; i < hex.Length; i++)
            {
                char c = hex[i];
                int digit = c >= '0' && c <= '9' ? c - '0'
                    : c >= 'A' && c <= 'F' ? c - 'A' + 10
                    : c >= 'a' && c <= 'f' ? c - 'a' + 10
                    : -1;
                if (digit < 0)
                {
                    return -1;
                }

                version = (version << 4) | digit;
            }

            return version;
        }

        /// <summary>
        /// 从 citizenId 反解实体序号；解不出来返回 -1。
        /// 游戏层用它重新定位实体（读档后 citizenId 不变）。
        /// </summary>
        public static int EntityIndexFromCitizenId(string citizenId)
        {
            if (string.IsNullOrEmpty(citizenId)
                || !citizenId.StartsWith(kCitizenIdPrefix, StringComparison.Ordinal))
            {
                return -1;
            }

            string digits = citizenId.Substring(kCitizenIdPrefix.Length);
            int separator = digits.IndexOf(':');
            if (separator >= 0)
            {
                digits = digits.Substring(0, separator);
            }

            if (digits.Length == 0)
            {
                return -1;
            }

            int index = 0;
            for (int i = 0; i < digits.Length; i++)
            {
                char c = digits[i];
                if (c < '0' || c > '9')
                {
                    return -1;
                }

                index = index * 10 + (c - '0');
                if (index > 100000000)
                {
                    return -1;
                }
            }

            return index;
        }

        /// <summary>
        /// 教育等级解码，**与游戏 <c>Citizen.GetEducationLevel()</c> 的 IL 完全一致**：
        /// EducationBit3 → 4；否则 (EducationBit1 ? 2 : 0) + (EducationBit2 ? 1 : 0)。
        /// </summary>
        public static int EducationLevel(bool educationBit1, bool educationBit2, bool educationBit3)
        {
            if (educationBit3)
            {
                return 4;
            }

            int level = 0;
            if (educationBit1)
            {
                level += 2;
            }

            if (educationBit2)
            {
                level += 1;
            }

            return level;
        }

        /// <summary>
        /// 年龄组（0 = Child / 1 = Teen / 2 = Adult / 3 = Elderly），
        /// 对应 <c>CitizenAge</c> 的取值，由 CitizenFlags.AgeBit1/AgeBit2 解出。
        /// </summary>
        public static int AgeFromBits(bool ageBit1, bool ageBit2)
        {
            int age = 0;
            if (ageBit1)
            {
                age += 1;
            }

            if (ageBit2)
            {
                age += 2;
            }

            return age;
        }

        /// <summary>是否儿童（两个 AgeBit 都没置位 —— CitizenAge.Child == 0）。</summary>
        public static bool IsChildFromBits(bool ageBit1, bool ageBit2)
        {
            return !ageBit1 && !ageBit2;
        }

        /// <summary>降级姓名：「市民 #N」（取不到真实姓名时用）。</summary>
        public static string FallbackName(int entityIndex)
        {
            int index = entityIndex < 0 ? 0 : entityIndex;
            return "市民 #" + index.ToString();
        }

        // =====================================================================
        // 八、公示名单维护
        // =====================================================================

        /// <summary>该市民是否已有一条**未释放**的判决（用于拒绝重复判决）。</summary>
        public static bool HasUnreleasedConviction(FinancialLawState state, string citizenId)
        {
            return FindActiveSentence(state, citizenId) != null;
        }

        /// <summary>找该市民**最新**的一条判决记录（公示名单按判决日倒序，取第一条命中）。</summary>
        public static ConvictionRecord FindConviction(FinancialLawState state, string citizenId)
        {
            if (state == null || state.Convictions == null || string.IsNullOrEmpty(citizenId))
            {
                return null;
            }

            for (int i = 0; i < state.Convictions.Count; i++)
            {
                ConvictionRecord record = state.Convictions[i];
                if (record != null && string.Equals(record.CitizenId, citizenId, StringComparison.Ordinal))
                {
                    return record;
                }
            }

            return null;
        }

        /// <summary>在**在押登记表**里找该市民（刑期生命周期的权威来源）。</summary>
        public static ConvictionRecord FindActiveSentence(FinancialLawState state, string citizenId)
        {
            if (state == null || state.ActiveSentences == null || string.IsNullOrEmpty(citizenId))
            {
                return null;
            }

            for (int i = 0; i < state.ActiveSentences.Count; i++)
            {
                ConvictionRecord record = state.ActiveSentences[i];
                if (record != null && string.Equals(record.CitizenId, citizenId, StringComparison.Ordinal))
                {
                    return record;
                }
            }

            return null;
        }

        /// <summary>
        /// 记录一条判决：
        /// <list type="bullet">
        /// <item><description>写进**公示名单**（按判决游戏日倒序插入，同日的最新在前，
        /// 超过 <see cref="FinancialLawState.kMaxConvictionRecords"/> 时丢弃最旧的）；</description></item>
        /// <item><description>同时写进**在押登记表**（只有它未释放；`clearConvictions` 不会碰它）；</description></item>
        /// <item><description>累加累计判决人数与累计没收金额。</description></item>
        /// </list>
        ///
        /// 返回 false 表示该市民已有一条未释放的判决（拒绝重复判决）。
        /// </summary>
        public static bool AddConviction(FinancialLawState state, ConvictionRecord record)
        {
            if (state == null || record == null || string.IsNullOrEmpty(record.CitizenId))
            {
                return false;
            }

            state.EnsureInitialized();

            if (HasUnreleasedConviction(state, record.CitizenId))
            {
                return false;
            }

            if (record.SentenceEndDay <= record.DayIndex)
            {
                record.SentenceEndDay = SentenceEndDayFor(record.DayIndex, record.JailDays);
            }

            int insertAt = state.Convictions.Count;
            for (int i = 0; i < state.Convictions.Count; i++)
            {
                ConvictionRecord existing = state.Convictions[i];
                if (existing == null || existing.DayIndex <= record.DayIndex)
                {
                    insertAt = i;
                    break;
                }
            }

            state.Convictions.Insert(insertAt, record);
            TrimConvictions(state);

            // **已死亡的人不进在押登记表**（契约 §7）：他不是囚犯；
            // 进了登记表就会被每天的在押对账当成"该关在监狱里的人"反复处理。
            if (record.Deceased)
            {
                return true;
            }

            // 在押登记表用**独立副本**：不依赖两个列表共享同一个对象引用
            // （Newtonsoft 落盘再读回之后对象引用本来就会断开）。
            state.ActiveSentences.Add(record.Clone());

            state.ConvictedTotal += 1;
            if (record.Confiscated > 0)
            {
                state.ConfiscatedTotal += record.Confiscated;
            }

            return true;
        }

        /// <summary>把名单裁到上限（保留最新的若干条）。</summary>
        public static int TrimConvictions(FinancialLawState state)
        {
            int removed = 0;
            if (state == null || state.Convictions == null)
            {
                return removed;
            }

            while (state.Convictions.Count > FinancialLawState.kMaxConvictionRecords)
            {
                state.Convictions.RemoveAt(state.Convictions.Count - 1);
                removed += 1;
            }

            return removed;
        }

        /// <summary>
        /// 清空**公示名单**记录。**不影响**在押状态、累计判决人数与已没收金额（契约 §4）。
        ///
        /// 在押登记表 <see cref="FinancialLawState.ActiveSentences"/> 不动，
        /// 因此刑期生命周期照常运转（否则清一下名单就会让囚犯永远无法释放）。
        /// </summary>
        public static void ClearConvictions(FinancialLawState state)
        {
            if (state == null)
            {
                return;
            }

            state.EnsureInitialized();
            state.Convictions.Clear();
        }

        /// <summary>
        /// 标记某市民已释放：公示名单里的记录置 <c>Released</c>，
        /// 并从在押登记表移除。返回是否发生了变化（已是释放态返回 false）。
        /// </summary>
        public static bool MarkReleased(FinancialLawState state, string citizenId)
        {
            if (state == null || string.IsNullOrEmpty(citizenId))
            {
                return false;
            }

            state.EnsureInitialized();

            bool changed = false;

            ConvictionRecord record = FindConviction(state, citizenId);
            if (record != null && !record.Released)
            {
                record.Released = true;
                changed = true;
            }

            for (int i = state.ActiveSentences.Count - 1; i >= 0; i--)
            {
                ConvictionRecord active = state.ActiveSentences[i];
                if (active == null)
                {
                    state.ActiveSentences.RemoveAt(i);
                    continue;
                }

                if (string.Equals(active.CitizenId, citizenId, StringComparison.Ordinal))
                {
                    state.ActiveSentences.RemoveAt(i);
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>
        /// 当前在押人数 = **在押登记表**的条目数。
        ///
        /// 注意：这只是"本模组记录在押"的口径。真正的在押判定由游戏层用
        /// `Criminal` 组件对账（见 SpeculationEnforcer）。
        /// </summary>
        public static int JailedCount(FinancialLawState state)
        {
            if (state == null || state.ActiveSentences == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < state.ActiveSentences.Count; i++)
            {
                if (state.ActiveSentences[i] != null)
                {
                    count += 1;
                }
            }

            return count;
        }

        /// <summary>
        /// 刑期已满、应当释放的市民 id（最多 <paramref name="max"/> 个，
        /// 避免一次 tick 内做大批结构性改动）。**只返回，不修改状态**：
        /// 游戏层必须先真的移除 `Criminal` 组件，再调用
        /// <see cref="MarkReleased"/> 标记记录。
        /// </summary>
        public static List<string> DueForRelease(FinancialLawState state, int dayIndex, int max)
        {
            List<string> ids = new List<string>();
            if (state == null || state.ActiveSentences == null || max <= 0)
            {
                return ids;
            }

            for (int i = 0; i < state.ActiveSentences.Count && ids.Count < max; i++)
            {
                ConvictionRecord record = state.ActiveSentences[i];
                if (IsSentenceServed(record, dayIndex))
                {
                    ids.Add(record.CitizenId);
                }
            }

            return ids;
        }

        /// <summary>
        /// 需要做 `Criminal` 组件对账的市民 id（在押登记表，最多 max 个）。
        /// 游戏层用它检查"记录说在押、实体却已经没有 Criminal"的漂移。
        /// </summary>
        public static List<string> UnreleasedIds(FinancialLawState state, int max)
        {
            List<string> ids = new List<string>();
            if (state == null || state.ActiveSentences == null || max <= 0)
            {
                return ids;
            }

            for (int i = 0; i < state.ActiveSentences.Count && ids.Count < max; i++)
            {
                ConvictionRecord record = state.ActiveSentences[i];
                if (record != null && !string.IsNullOrEmpty(record.CitizenId))
                {
                    ids.Add(record.CitizenId);
                }
            }

            return ids;
        }
    }
}
