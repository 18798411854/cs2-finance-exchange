using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>突发事件作用域（契约 §十 v1.4）。</summary>
    public static class MarketEventScope
    {
        /// <summary>全市场（所有标的）。</summary>
        public const string Market = "market";

        /// <summary>单个标的。</summary>
        public const string Asset = "asset";

        /// <summary>行业 / 板块（按标的的 Board 归属）。</summary>
        public const string Sector = "sector";
    }

    /// <summary>突发事件模式（契约 §十 v1.4，三态）。</summary>
    public static class MarketEventMode
    {
        /// <summary>关闭：完全不产生事件。</summary>
        public const string Off = "off";

        /// <summary>随机发生：按间隔与每日上限自动触发（默认）。</summary>
        public const string Random = "random";

        /// <summary>玩家控制：只能手动触发。</summary>
        public const string Manual = "manual";

        public static string Normalize(string mode)
        {
            if (string.Equals(mode, Off, StringComparison.OrdinalIgnoreCase))
            {
                return Off;
            }

            if (string.Equals(mode, Manual, StringComparison.OrdinalIgnoreCase))
            {
                return Manual;
            }

            return Random;
        }
    }

    /// <summary>一个突发事件的静态定义（目录项）。</summary>
    [Serializable]
    public sealed class MarketEventDefinition
    {
        public string Id;
        public string NameZh;
        public string NameEn;
        /// <summary>作用域：market / asset / sector（见 <see cref="MarketEventScope"/>）。</summary>
        public string Scope;
        /// <summary>方向：+1 = 利好（涨），-1 = 利空（跌）。</summary>
        public int Direction;
        /// <summary>
        /// **标称**幅度（%）：实际施加到价格上的那个值 = 声明区间的**中值**。
        /// **按市值归一**后施加，并且仍然受涨跌停与绝对估值上界兜底。
        /// </summary>
        public double MagnitudePercent;
        /// <summary>
        /// 声明幅度区间的**下界**（%）。与 <see cref="MagnitudeMaxPercent"/> 一起构成
        /// 「这类事件的强度带」（例如金融危机 6%~10%），仅用于声明与验收口径；
        /// 施加值恒为区间中值 <see cref="MagnitudePercent"/>（确定性：同一条事件每次触发的强度一致，
        /// 不与随机调度纠缠，因此读档不会刷出不同强度的同一条事件）。
        /// </summary>
        public double MagnitudeMinPercent;
        /// <summary>声明幅度区间的**上界**（%）。</summary>
        public double MagnitudeMaxPercent;
        /// <summary>持续时长（游戏日）。到期后影响**自然消退**。</summary>
        public int DurationDays;
        /// <summary>行业作用域的目标板块（<see cref="Board"/> 的名字），仅 sector 用。</summary>
        public string Sector;
        /// <summary>
        /// **选标规则**（仅 asset 作用域）：只从该行业板块的可交易标的里挑目标，
        /// 不再"全市场随机"。空 = 不过滤（兜底为整个可交易股票池）。
        /// </summary>
        public string TargetSector;
        /// <summary>
        /// 随机调度的**抽取权重**（相对值，&lt;= 0 视为 1）。
        /// 作用域越窄的事件越常发生（个股 &gt; 板块 &gt; 大盘），见 <see cref="MarketEventRules.PickDefinition"/>。
        /// </summary>
        public double Weight;
        public string SummaryZh;
        public string SummaryEn;

        public MarketEventDefinition()
        {
            Id = string.Empty;
            NameZh = string.Empty;
            NameEn = string.Empty;
            Scope = MarketEventScope.Market;
            Sector = string.Empty;
            TargetSector = string.Empty;
            Weight = 1d;
            SummaryZh = string.Empty;
            SummaryEn = string.Empty;
        }

        public string Name(string language)
        {
            return string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? NameEn : NameZh;
        }

        public string Summary(string language)
        {
            return string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? SummaryEn : SummaryZh;
        }
    }

    /// <summary>
    /// 突发事件目录（契约 §十 v1.4；v0.5.4 内容扩展）：**29 条**事件覆盖三种作用域，
    /// 每类 ≥ 5 条且利好/利空双向均衡（大盘 4+/4-、板块 5+/5-、个股 5+/6-）。
    ///
    /// 每条事件的字段含义（验收口径就是这套字段）：
    /// * <see cref="MarketEventDefinition.Id"/> —— **唯一** id（存档 / 界面 / 外部模组都按它引用）；
    /// * <see cref="MarketEventDefinition.Direction"/> —— +1 利好 / -1 利空（施加时乘到幅度上）；
    /// * <see cref="MarketEventDefinition.MagnitudeMinPercent"/> ~
    ///   <see cref="MarketEventDefinition.MagnitudeMaxPercent"/> —— 声明强度带；
    ///   施加值 = 区间**中值** <see cref="MarketEventDefinition.MagnitudePercent"/>；
    /// * <see cref="MarketEventDefinition.DurationDays"/> —— 持续游戏日，
    ///   幅度**按天均分**施加（见 `ExchangeStore.ApplyEventToMarket`）；
    /// * <see cref="MarketEventDefinition.Scope"/> —— market / sector / asset；
    /// * <see cref="MarketEventDefinition.TargetSector"/> —— 个股级事件的**选标规则**
    ///   （只打该行业的可交易标的，见 <see cref="MarketEventRules.SelectAssetTarget"/>）；
    /// * <see cref="MarketEventDefinition.Weight"/> —— 随机调度的抽取权重
    ///   （个股 4 &gt; 板块 2 &gt; 大盘 1：作用域越窄越常发生）。
    ///
    /// 幅度一律按百分比给出，施加时**按声明幅度直接改价**
    /// （`MarketEngine.ApplyEventPercent`：涨跌停 + 绝对估值上界两道护栏，与玩家下单共用同一套约束）。
    ///
    /// ⚠️ 幅度与天数的取值不是随手写的：`tests/EventProbeTests.cs` 对**每一条**事件跑
    /// 「事件轨 vs 对照轨」的受控实验（价格/市民/资金/成交量/大盘/可恢复/去重 七项），
    /// 跑不过的事件必须修参数或下线 —— 所以这里的数字都是被探针钉住的。
    /// </summary>
    public static class MarketEventCatalog
    {
        private static MarketEventDefinition[] s_All;

        /// <summary>自动调度目录缓存（= <see cref="All"/> 去掉大盘级；见 <see cref="AutoSchedule"/>）。</summary>
        private static MarketEventDefinition[] s_AutoSchedule;

        /// <summary>大盘级目录缓存（8 条；见 <see cref="MarketWide"/>）。</summary>
        private static MarketEventDefinition[] s_MarketWide;

        /// <summary>个股级事件的抽取权重（相对值）：窄作用域更常见。</summary>
        public const double kAssetScopeWeight = 4d;

        /// <summary>板块级事件的抽取权重（相对值）。</summary>
        public const double kSectorScopeWeight = 2d;

        /// <summary>大盘级事件的抽取权重（相对值）：影响面最大 ⇒ 最罕见。</summary>
        public const double kMarketScopeWeight = 1d;

        public static MarketEventDefinition[] All()
        {
            if (s_All == null)
            {
                MarketEventDefinition[] all = new MarketEventDefinition[29];

                // ══ 全市场级（8 条：4 利好 / 4 利空）══════════════════════════
                // 大盘级事件对**所有**标的施加同样比例，因此幅度必须够大：幅度被
                // 8%/tick 的事件冲击消退 + 1.8%/tick 的均值回归吃掉，2 天的 5% 只剩约 3.5%。
                all[0] = Make("financial_crisis", "金融危机", "Financial crisis",
                    MarketEventScope.Market, -1, 6d, 10d, 3, string.Empty, string.Empty, kMarketScopeWeight,
                    "全球流动性骤紧，全市场承压", "Liquidity dries up market-wide");

                all[1] = Make("rate_cut", "央行降息", "Rate cut",
                    MarketEventScope.Market, 1, 4d, 6d, 2, string.Empty, string.Empty, kMarketScopeWeight,
                    "融资成本下降，全市场风险偏好上升", "Cheaper funding lifts the whole market");

                all[2] = Make("broad_rally", "全面利好", "Broad rally",
                    MarketEventScope.Market, 1, 3d, 5d, 2, string.Empty, string.Empty, kMarketScopeWeight,
                    "多项经济数据超预期，全市场普涨", "Better-than-expected data lifts everything");

                all[3] = Make("reserve_cut", "降准放水", "Reserve ratio cut",
                    MarketEventScope.Market, 1, 4d, 6d, 2, string.Empty, string.Empty, kMarketScopeWeight,
                    "存款准备金率下调，流动性宽松", "A reserve ratio cut floods the system with liquidity");

                all[4] = Make("foreign_inflow", "外资大举流入", "Foreign inflow",
                    MarketEventScope.Market, 1, 5d, 7d, 3, string.Empty, string.Empty, kMarketScopeWeight,
                    "外资持续净买入，蓝筹被抢筹", "Foreign money keeps buying local blue chips");

                all[5] = Make("rate_hike", "央行加息", "Rate hike",
                    MarketEventScope.Market, -1, 5d, 7d, 2, string.Empty, string.Empty, kMarketScopeWeight,
                    "加息抬升无风险利率，估值受压", "A rate hike compresses equity valuations");

                all[6] = Make("fx_turmoil", "汇率剧烈波动", "Currency turmoil",
                    MarketEventScope.Market, -1, 5d, 7d, 3, string.Empty, string.Empty, kMarketScopeWeight,
                    "本币汇率剧烈震荡，风险溢价上升", "A violent currency swing lifts the risk premium");

                all[7] = Make("foreign_outflow", "外资大举撤离", "Foreign outflow",
                    MarketEventScope.Market, -1, 6d, 8d, 3, string.Empty, string.Empty, kMarketScopeWeight,
                    "外资集中撤出，全市场承压", "Foreign money exits in a rush");

                // ══ 板块级（10 条：5 利好 / 5 利空；4 个行业各双向都有）════════
                all[8] = Make("raw_material_spike", "原料暴涨", "Raw material spike",
                    MarketEventScope.Sector, -1, 8d, 10d, 2, "Industry", string.Empty, kSectorScopeWeight,
                    "原料暴涨，加工业毛利被挤压", "Input costs crush manufacturing margins");

                all[9] = Make("export_ban", "出口禁令", "Export ban",
                    MarketEventScope.Sector, -1, 7d, 9d, 2, "Industry", string.Empty, kSectorScopeWeight,
                    "主要市场设出口禁令，订单作废", "An export ban wipes out overseas orders");

                all[10] = Make("sector_subsidy", "行业补贴", "Sector subsidy",
                    MarketEventScope.Sector, 1, 5d, 7d, 3, "Industry", string.Empty, kSectorScopeWeight,
                    "财政补贴落地，行业盈利预期改善", "Subsidies lift the sector's earnings outlook");

                all[11] = Make("tech_breakthrough", "技术突破", "Tech breakthrough",
                    MarketEventScope.Sector, 1, 6d, 8d, 3, "Industry", string.Empty, kSectorScopeWeight,
                    "关键技术突破，行业成本曲线下移", "A tech breakthrough lowers the industry's cost curve");

                all[12] = Make("tourism_boom", "旅游旺季", "Tourism boom",
                    MarketEventScope.Sector, 1, 6d, 8d, 2, "Commerce", string.Empty, kSectorScopeWeight,
                    "旅游旺季来临，商业板块客流爆发", "High season floods the commerce sector with visitors");

                all[13] = Make("commerce_slowdown", "消费萎缩", "Consumption slump",
                    MarketEventScope.Sector, -1, 7d, 9d, 2, "Commerce", string.Empty, kSectorScopeWeight,
                    "居民消费收缩，商业板块营收下滑", "Households cut spending and commerce revenues slide");

                all[14] = Make("regulatory_crackdown", "监管收紧", "Regulatory crackdown",
                    MarketEventScope.Sector, -1, 8d, 10d, 2, "Finance", string.Empty, kSectorScopeWeight,
                    "监管专项检查，金融板块被罚", "A regulatory sweep fines the finance sector");

                all[15] = Make("finance_boom", "金融景气", "Finance boom",
                    MarketEventScope.Sector, 1, 8d, 10d, 3, "Finance", string.Empty, kSectorScopeWeight,
                    "牌照放开 + 交易放量，金融板块受益", "New licences and heavy turnover boost finance");

                all[16] = Make("public_incident", "公共服务事故", "Public service incident",
                    MarketEventScope.Sector, -1, 7d, 9d, 2, "Services", string.Empty, kSectorScopeWeight,
                    "公共服务事故引发整改与索赔", "A public service incident triggers claims and audits");

                all[17] = Make("services_boom", "服务需求爆发", "Services boom",
                    MarketEventScope.Sector, 1, 5d, 7d, 3, "Services", string.Empty, kSectorScopeWeight,
                    "服务消费升级，板块订单饱满", "Service demand surges across the sector");

                // ══ 个股级（11 条：5 利好 / 6 利空；选标规则 = 指定行业的可交易标的）════
                all[18] = Make("order_surge", "订单暴增", "Order surge",
                    MarketEventScope.Asset, 1, 8d, 12d, 2, string.Empty, "Industry", kAssetScopeWeight,
                    "接到大额订单，产线排到明年", "A large order fills the production line");

                all[19] = Make("mine_disaster", "矿难事故", "Mine disaster",
                    MarketEventScope.Asset, -1, 14d, 18d, 2, string.Empty, "Industry", kAssetScopeWeight,
                    "矿井事故导致停产与赔偿", "A mine accident halts output and triggers claims");

                all[20] = Make("major_contract", "重大合同", "Major contract",
                    MarketEventScope.Asset, 1, 10d, 14d, 3, string.Empty, "Industry", kAssetScopeWeight,
                    "签下多年期重大合同", "A multi-year contract is signed");

                all[21] = Make("product_recall", "产品召回", "Product recall",
                    MarketEventScope.Asset, -1, 10d, 14d, 2, string.Empty, "Industry", kAssetScopeWeight,
                    "产品缺陷召回，直接吃掉利润", "A defect recall eats straight into profit");

                all[22] = Make("company_scandal", "公司丑闻", "Company scandal",
                    MarketEventScope.Asset, -1, 9d, 13d, 2, string.Empty, "Services", kAssetScopeWeight,
                    "曝出丑闻，客户流失", "A scandal drives customers away");

                all[23] = Make("major_holder_reduction", "大股东减持", "Major holder reduction",
                    MarketEventScope.Asset, -1, 8d, 12d, 2, string.Empty, "Services", kAssetScopeWeight,
                    "大股东公告减持，抛压集中释放", "The controlling holder announces a stake sale");

                all[24] = Make("patent_win", "专利胜诉", "Patent win",
                    MarketEventScope.Asset, 1, 10d, 14d, 2, string.Empty, "Services", kAssetScopeWeight,
                    "专利诉讼胜诉，获得赔偿与独占期", "A patent lawsuit is won, adding royalties");

                all[25] = Make("earnings_miss", "业绩暴雷", "Earnings miss",
                    MarketEventScope.Asset, -1, 11d, 15d, 2, string.Empty, "Commerce", kAssetScopeWeight,
                    "财报大幅低于预期，机构下调评级", "Results badly miss and brokers downgrade");

                all[26] = Make("acquisition_rumor", "收购传闻", "Acquisition rumor",
                    MarketEventScope.Asset, 1, 12d, 16d, 2, string.Empty, "Commerce", kAssetScopeWeight,
                    "传被同业溢价收购，资金抢筹", "A premium takeover rumor draws buyers");

                all[27] = Make("share_buyback", "回购增持", "Share buyback",
                    MarketEventScope.Asset, 1, 7d, 11d, 2, string.Empty, "Finance", kAssetScopeWeight,
                    "公司公告回购并注销股本", "The company announces a buyback");

                all[28] = Make("secondary_offering", "增发抽血", "Secondary offering",
                    MarketEventScope.Asset, -1, 8d, 12d, 2, string.Empty, "Finance", kAssetScopeWeight,
                    "高位增发稀释每股收益", "A secondary offering dilutes per-share earnings");

                s_All = all;
            }

            return s_All;
        }

        public static MarketEventDefinition Find(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            MarketEventDefinition[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Id, id, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }

            return null;
        }

        /// <summary>
        /// **自动调度**可用的目录：全部条目 **减去大盘级**（v0.6.3 玩家要求）。
        ///
        /// 玩家要求原话：「大盘（全市场）级事件改为只由玩家触发，不再自动触发。」
        /// 因此自动调度（<see cref="MarketEventRules.TryRollRandom"/> 抽中之后的那一步）
        /// **只能**从本目录里挑 —— 个股 / 板块仍按原概率自动发生，大盘级 8 条一条都不会自动出现。
        ///
        /// ⚠️ 不能"照旧从 29 条里抽，抽到大盘就丢掉"：那样每一天都会白白消耗掉约 11% 的抽取机会
        /// （8/72 的权重），个股 / 板块的实际触发频率会莫名下降。这里改成**先滤目录再抽**，
        /// 权重归一化交给 <see cref="MarketEventRules.PickDefinition"/> 自己算，分布不受影响。
        /// </summary>
        public static MarketEventDefinition[] AutoSchedule()
        {
            if (s_AutoSchedule == null)
            {
                MarketEventDefinition[] all = All();
                List<MarketEventDefinition> list = new List<MarketEventDefinition>(all.Length);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null
                        && !string.Equals(all[i].Scope, MarketEventScope.Market, StringComparison.Ordinal))
                    {
                        list.Add(all[i]);
                    }
                }

                s_AutoSchedule = list.ToArray();
            }

            return s_AutoSchedule;
        }

        /// <summary>
        /// **大盘级**目录（8 条：4 利好 / 4 利空），v0.6.3 起是**玩家手动触发**的唯一入口池。
        ///
        /// 玩家点一次「触发大盘事件」⇒ 从这 8 条里按 <see cref="MarketEventDefinition.Weight"/>
        /// （每条 1）抽一条 ⇒ 立刻施加到全市场。顺序与 <see cref="All"/> 一致（确定性）。
        /// </summary>
        public static MarketEventDefinition[] MarketWide()
        {
            if (s_MarketWide == null)
            {
                MarketEventDefinition[] all = All();
                List<MarketEventDefinition> list = new List<MarketEventDefinition>(8);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null
                        && string.Equals(all[i].Scope, MarketEventScope.Market, StringComparison.Ordinal))
                    {
                        list.Add(all[i]);
                    }
                }

                s_MarketWide = list.ToArray();
            }

            return s_MarketWide;
        }

        /// <summary>某作用域可用的事件（界面按作用域分组用）。</summary>
        public static List<MarketEventDefinition> ForScope(string scope)
        {
            List<MarketEventDefinition> list = new List<MarketEventDefinition>();
            MarketEventDefinition[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Scope, scope, StringComparison.Ordinal))
                {
                    list.Add(all[i]);
                }
            }

            return list;
        }

        private static MarketEventDefinition Make(
            string id, string nameZh, string nameEn, string scope, int direction,
            double magnitudeMinPercent, double magnitudeMaxPercent, int durationDays,
            string sector, string targetSector, double weight, string summaryZh, string summaryEn)
        {
            double min = MarketEventRules.NormalizeMagnitude(magnitudeMinPercent);
            double max = MarketEventRules.NormalizeMagnitude(magnitudeMaxPercent);
            if (min < 0d)
            {
                min = -min;
            }

            if (max < 0d)
            {
                max = -max;
            }

            if (max < min)
            {
                double swap = min;
                min = max;
                max = swap;
            }

            MarketEventDefinition definition = new MarketEventDefinition();
            definition.Id = id;
            definition.NameZh = nameZh;
            definition.NameEn = nameEn;
            definition.Scope = scope;
            definition.Direction = direction >= 0 ? 1 : -1;
            definition.MagnitudeMinPercent = min;
            definition.MagnitudeMaxPercent = max;
            // 标称幅度 = 声明区间的中值（确定性：同一条事件每次触发的强度一致）。
            definition.MagnitudePercent = MarketEventRules.NormalizeMagnitude((min + max) / 2d);
            definition.DurationDays = durationDays;
            definition.Sector = sector;
            definition.TargetSector = targetSector;
            definition.Weight = weight > 0d ? weight : 1d;
            definition.SummaryZh = summaryZh;
            definition.SummaryEn = summaryEn;
            return definition;
        }
    }

    /// <summary>一次**正在生效**的突发事件（进存档，读档后继续）。</summary>
    [Serializable]
    public sealed class ActiveMarketEvent
    {
        public string DefinitionId;
        public string Name;
        /// <summary>作用域。</summary>
        public string Scope;
        /// <summary>目标（asset 作用域为标的 id；sector 为板块名；market 为空）。</summary>
        public string TargetId;
        public int Direction;
        public double MagnitudePercent;
        public int StartDay;
        /// <summary>结束游戏日（含）。</summary>
        public int EndDay;
        /// <summary>当前已经"计入价格"的相对冲击（用于到期回归与界面显示）。</summary>
        public double AppliedImpact;

        /// <summary>
        /// 已经**真正落到价格上**的日份额数（契约 §十 v1.13）。
        ///
        /// 为什么需要它：休市 / 熔断期间价格冻结（契约 §八 v1.2），事件份额不能改价；
        /// 旧实现直接 `continue` 跳过 ⇒ 那一份份额**被静默吞掉、永不补发** ⇒
        /// 玩家实测"事件命中 6 个标的但平均冲击 0%、个股完全不动"✗。
        /// 现在改成"没落地就不计数"，下一次能改价的 tick 自动补发（开盘跳空）。
        /// </summary>
        public int AppliedShares;

        /// <summary>本事件一共有几个日份额（= 声明时长，最小 1）。</summary>
        public int ShareCount
        {
            get
            {
                int span = EndDay - StartDay + 1;
                return span < 1 ? 1 : span;
            }
        }

        public ActiveMarketEvent()
        {
            DefinitionId = string.Empty;
            Name = string.Empty;
            Scope = MarketEventScope.Market;
            TargetId = string.Empty;
        }

        /// <summary>剩余时长（游戏日，含当天；已到期返回 0）。</summary>
        public int RemainingDays(int dayIndex)
        {
            if (EndDay < dayIndex)
            {
                return 0;
            }

            return EndDay - dayIndex + 1;
        }

        public bool IsExpired(int dayIndex)
        {
            return dayIndex > EndDay;
        }

        public ActiveMarketEvent Clone()
        {
            return (ActiveMarketEvent)MemberwiseClone();
        }
    }

    /// <summary>突发事件的持久状态（进存档；**确定性种子**避免读档刷事件）。</summary>
    [Serializable]
    public sealed class MarketEventState
    {
        /// <summary>模式：off / random / manual。</summary>
        public string Mode;

        /// <summary>正在生效的事件。</summary>
        public List<ActiveMarketEvent> Active;

        /// <summary>随机调度的确定性种子（存档保存；读档后不会重置 ⇒ 不能靠读档刷事件）。</summary>
        public int Seed;

        /// <summary>**最近一次成功触发**随机事件的游戏日（用于间隔下限）。</summary>
        public int LastRollDay;

        /// <summary>当天计数所属的游戏日（跨天清零的游标，与 LastRollDay 分开）。</summary>
        public int CurrentDay;

        /// <summary>当天已触发次数（跨天清零）。</summary>
        public int TriggersToday;

        /// <summary>随机调度计数器（用于从种子派生不同掷骰）。</summary>
        public int RollCounter;

        /// <summary>累计触发次数（统计用）。</summary>
        public int TriggersTotal;

        /// <summary>
        /// 最近一次「大盘级抽取」的游戏日（-1 = 从未）。
        ///
        /// ⚠️ **v0.6.3 起已无写入方**（玩家要求：大盘事件只由玩家触发，不再自动触发）。
        /// v0.6.2 曾用它给"每天一次大盘级无条件抽取"记账；该抽取已删除，
        /// `<see cref="MarketEventRules.TryRollMarketTier"/>` 也已停用（恒返回 false）。
        /// 字段本身**保留**只为不打断旧存档的反序列化（存档里可能带着这个键）。
        /// </summary>
        public int LastMarketEventDay;

        /// <summary>
        /// 同时生效事件数的**安全上限**（只防失控，**不是**业务门槛）。
        ///
        /// v0.6.2：玩家要求解除「最多 6 个活动事件」限制 ⇒ 原值 6 已删除，改为 64。
        /// 平时远达不到（一局的活动事件通常个位数），因此**实质等于无限制**；
        /// 保留 64 只为避免极端情况（外部模组 / 脚本狂刷）下活动列表无界增长拖慢每拍。
        /// </summary>
        public const int kMaxActive = 64;

        public MarketEventState()
        {
            Mode = MarketEventMode.Random;
            Active = new List<ActiveMarketEvent>();
            Seed = 20261013;
            LastMarketEventDay = -1;
        }

        public void EnsureInitialized()
        {
            Mode = MarketEventMode.Normalize(Mode);
            if (Active == null)
            {
                Active = new List<ActiveMarketEvent>();
            }

            if (Seed == 0)
            {
                Seed = 20261013;
            }

            if (TriggersToday < 0)
            {
                TriggersToday = 0;
            }

            if (RollCounter < 0)
            {
                RollCounter = 0;
            }
        }

        /// <summary>跨天把当天计数清零。</summary>
        public void RollDay(int dayIndex)
        {
            EnsureInitialized();
            if (CurrentDay != dayIndex)
            {
                CurrentDay = dayIndex;
                TriggersToday = 0;
            }
        }

        /// <summary>
        /// 移除已到期的事件（价格影响由引擎的自然消退负责）。
        ///
        /// 契约 §十 v1.13：**份额没发完的事件不能删**。休市 / 熔断会把整个事件期冻掉
        /// （周末两天 + 收盘时段），旧实现到期就删 ⇒ 一次周五收盘后触发的 2 日事件
        /// 一份份额都发不出去、价格 0% 变动 ✗。
        /// 现在：份额发完（<see cref="ActiveMarketEvent.AppliedShares"/> ≥ 份额数）才删；
        /// 没发完则最多宽限 <see cref="MarketEventRules.kEventCarryoverDays"/> 天补发，
        /// 之后仍然删除（不留僵尸事件，也不占 kMaxActive 名额）。
        /// </summary>
        public int PruneExpired(int dayIndex)
        {
            EnsureInitialized();
            int removed = 0;
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                ActiveMarketEvent active = Active[i];
                if (active == null)
                {
                    Active.RemoveAt(i);
                    removed += 1;
                    continue;
                }

                if (!active.IsExpired(dayIndex))
                {
                    continue;
                }

                bool sharesDone = active.AppliedShares >= active.ShareCount;
                bool carryoverOver = dayIndex > active.EndDay + MarketEventRules.kEventCarryoverDays;
                if (sharesDone || carryoverOver)
                {
                    Active.RemoveAt(i);
                    removed += 1;
                }
            }

            return removed;
        }
    }

    /// <summary>
    /// 突发事件的**纯规则**：调度上限/间隔、确定性掷骰、冲击换算。
    /// 不引用 ECS 与游戏类型，写完立刻能在单测里验证。
    /// </summary>
    public static class MarketEventRules
    {
        /// <summary>随机触发的最小间隔（游戏日）：**间隔下限**，避免连续炸。</summary>
        public const int kMinIntervalDays = 2;

        /// <summary>每天最多随机触发几个事件（**上界**，避免一天砸一堆）。</summary>
        public const int kMaxTriggersPerDay = 1;

        /// <summary>单次幅度上限（%）：防止目录被改坏后出现极端冲击。</summary>
        public const double kMaxMagnitudePercent = 30d;

        /// <summary>
        /// 「自由市场模式」下**利空**事件的冲击倍数（契约 §三十三）：×2。
        ///
        /// 只乘**利空**（direction &lt; 0），利好不变；且必须在幅度归一化
        /// （<see cref="NormalizeMagnitude"/> 的 ±30%）与引擎的 ±30% 日幅度上限**之前**生效，
        /// 否则倍数会被上限吞掉。
        /// </summary>
        public const double kFreeMarketBearishShockMultiplier = 2d;

        /// <summary>已计入价格的冲击每 tick 回归比例（到期自然消退）。</summary>
        public const double kEventImpactDecayPerTick = 0.08d;

        /// <summary>
        /// 单次施加的最小步进（%）：与 <see cref="MarketEngine.ApplyEventPercent"/> 内部的
        /// 「太小的幅度看不出 ⇒ 至少 0.1%」保持一致。<see cref="ClampStackedShare"/> 用它判断
        /// 「剩余额度是否已经小到不值得再施加」。
        /// </summary>
        public const double kMinEventStepPercent = 0.1d;

        /// <summary>
        /// **同一标的累计事件冲击的物理上限**（相对价格，绝对值）：0.5 = ±50%。
        ///
        /// 玩家要求解除「同一类型 / 同一标的不得重复」之后，同一个标的可以同时挂多个事件
        /// （利好 + 利空并存的叠加、同类型重复叠加都合法）。若每个事件都 −18%，10 个叠起来
        /// 就是 −180% ⇒ 价格直接穿透 0（引擎里只能兜到 0.1 元），属于**数值爆炸**。
        ///
        /// ⚠️ 这条**不是**业务限制：它不拦任何事件、不拦任何重复、不改事件列表；
        /// 它只是给价格一个物理夹子 —— <see cref="ActiveMarketEvent"/> 计到标的上的
        /// 累计 <see cref="MarketAsset.EventImpact"/> 永远落在 ±kMaxStackedImpact 以内。
        /// 到顶之后多出来的份额没有物理空间，按"已排期"处理（不再逐拍重试）。
        /// </summary>
        public const double kMaxStackedImpact = 0.5d;

        /// <summary>
        /// 到期后最多再宽限几天补发**尚未落地**的日份额（契约 §十 v1.13）。
        ///
        /// 休市 / 熔断把份额挡下来时不能丢（玩家实测"事件命中 6 个标的、平均冲击 0%"），
        /// 但也不能无限挂着一个到期事件占名额：一周内必须补完，否则删除。
        /// </summary>
        public const int kEventCarryoverDays = 7;

        /// <summary>
        /// 事件存续期间的**成交量放大系数**（玩法建议书第一批 ①）。
        ///
        /// 事故/缺口：事件只推价格、不推量 ⇒「利空放量下跌」在成交明细里看不出来，
        /// 玩家无法用成交量分辨「真恐慌」还是「虚跌」，盘面的量价语言缺一半。
        ///
        /// 口径：按**已计入价格的冲击** <c>EventImpact</c>（相对价格，如 −0.10 = −10%）缩放。
        /// - 利空比利好更能放量（真实市场的不对称性），故利空额外乘 1.15
        /// - 冲击每 tick 按 <see cref="kEventImpactDecayPerTick"/> 消退 ⇒ 系数自然回归 1，
        ///   不需要在事件到期时额外复位
        /// - 用**双曲饱和**而不是硬夹：旧口径 1 + m×6 在 m≈0.27 就顶到 3 倍，
        ///   −30% 与 −50% 的利空放量同档，量价语言在最需要分辨的极端区失去分层。
        ///   现在改成 1 + maxExtra × m/(m + halfSat)，单调递增、永不撞墙，
        ///   只在 m 超过 <see cref="kEventVolumeSoftMaxImpact"/> 后按该值计算，
        ///   上限 <see cref="kEventVolumeFactorMax"/> 仅作安全网（正常数值走不到）
        /// </summary>
        public static double EventVolumeFactor(double eventImpact)
        {
            if (double.IsNaN(eventImpact))
            {
                return 1d;
            }

            double magnitude = Math.Abs(eventImpact);
            if (magnitude < kEventVolumeMinImpact)
            {
                return 1d;
            }

            if (magnitude > kEventVolumeSoftMaxImpact)
            {
                magnitude = kEventVolumeSoftMaxImpact;
            }

            double factor = 1d + kEventVolumeMaxExtra * magnitude / (magnitude + kEventVolumeHalfSaturation);
            if (eventImpact < 0d)
            {
                factor *= kEventVolumeBearishExtra;
            }

            return factor > kEventVolumeFactorMax ? kEventVolumeFactorMax : factor;
        }

        /// <summary>低于这个冲击幅度视为「没有事件」，成交量系数恰好 1（逐位不变）。</summary>
        public const double kEventVolumeMinImpact = 0.005d;

        /// <summary>参与放量的冲击幅度上界（超过按此值算，避免极端值把量放大到失真）。</summary>
        public const double kEventVolumeSoftMaxImpact = 1d;

        /// <summary>饱和后的最大额外倍数（m→∞ 时系数趋近 1 + 此值）。</summary>
        public const double kEventVolumeMaxExtra = 5d;

        /// <summary>半饱和点：冲击达到这个幅度时，额外倍数走完一半。</summary>
        public const double kEventVolumeHalfSaturation = 0.25d;

        /// <summary>利空额外倍数（利空放量比利好更明显）。</summary>
        public const double kEventVolumeBearishExtra = 1.15d;

        /// <summary>成交量放大系数上限（安全网，正常数值走不到）。</summary>
        public const double kEventVolumeFactorMax = 6d;

        /// <summary>幅度归一化：夹在 [-30, 30]，NaN 归 0。</summary>
        public static double NormalizeMagnitude(double percent)
        {
            if (double.IsNaN(percent))
            {
                return 0d;
            }

            if (percent > kMaxMagnitudePercent)
            {
                return kMaxMagnitudePercent;
            }

            if (percent < -kMaxMagnitudePercent)
            {
                return -kMaxMagnitudePercent;
            }

            return percent;
        }

        /// <summary>
        /// **叠加冲击的物理夹子**：按"剩余额度"夹取**一份日份额**，保证标的的累计
        /// <see cref="MarketAsset.EventImpact"/> 不会越过 ±<see cref="kMaxStackedImpact"/>。
        ///
        /// 解除「同一标的不得重复」后的安全阀（不是限制：不拦事件、不拦重复）：
        /// * 还有空间 ⇒ 原样返回 `percentPerDay`；
        /// * 空间不足 ⇒ 只施加剩余额度（<paramref name="capped"/> = true）；
        /// * 完全没有空间 / 剩余额度小于最小步进（0.1%）⇒ 返回 0（这份份额没有物理空间）。
        ///
        /// 纯函数、只读，可以在单测里逐条钉死。
        /// </summary>
        public static double ClampStackedShare(double currentImpact, double percentPerDay, out bool capped)
        {
            capped = false;
            if (double.IsNaN(percentPerDay) || double.IsInfinity(percentPerDay)
                || Math.Abs(percentPerDay) < 1e-9d)
            {
                return 0d;
            }

            // 已经坏掉的累计值不许被"修好"，也不许再放大：按"顶到同向天花板"处理。
            if (double.IsNaN(currentImpact) || double.IsInfinity(currentImpact))
            {
                capped = true;
                return 0d;
            }

            // 「还能往这个方向走多远」：同向额度 = 上限 − 当前冲击（当前冲击在反方向时额度更大）。
            // 例：冲击 0、想跌 ⇒ 0.5；已跌 0.4、还想跌 ⇒ 0.1；已涨 0.4、想跌 ⇒ 0.9。
            double room = kMaxStackedImpact - (percentPerDay > 0d ? currentImpact : -currentImpact);
            if (!(room > 0d))
            {
                capped = true;
                return 0d;
            }

            double wanted = Math.Abs(percentPerDay) / 100d;
            if (wanted <= room)
            {
                return percentPerDay;
            }

            capped = true;
            double clampedPercent = room * 100d;
            // 剩余额度比最小步进还小（≈ 已经贴在夹子上）⇒ 不再施加，否则 0.1% 的步进会越界。
            if (clampedPercent < kMinEventStepPercent)
            {
                return 0d;
            }

            return percentPerDay > 0d ? clampedPercent : -clampedPercent;
        }

        /// <summary>
        /// **确定性掷骰**：由存档里的种子 + 游戏日 + 计数器派生，落在 [0,1)。
        /// 读档不会重置种子 ⇒ **不能靠反复读档刷事件**。
        /// </summary>
        public static double RollDeterministic(int seed, int dayIndex, int counter)
        {
            unchecked
            {
                uint hash = (uint)seed;
                hash = hash * 16777619u ^ (uint)dayIndex;
                hash = hash * 16777619u ^ (uint)counter;
                hash ^= hash >> 13;
                hash *= 2654435761u;
                hash ^= hash >> 16;
                return (hash % 100000u) / 100000d;
            }
        }

        /// <summary>随机模式是否允许在**今天**掷一次骰子（间隔下限 + 每日上界）。</summary>
        public static bool CanRollRandom(MarketEventState state, int dayIndex)
        {
            if (state == null)
            {
                return false;
            }

            state.EnsureInitialized();
            if (!string.Equals(state.Mode, MarketEventMode.Random, StringComparison.Ordinal))
            {
                return false;
            }

            state.RollDay(dayIndex);

            if (state.TriggersToday >= kMaxTriggersPerDay)
            {
                return false;
            }

            if (state.Active.Count >= MarketEventState.kMaxActive)
            {
                return false;
            }

            // 间隔下限：距上一次**成功触发**至少 kMinIntervalDays 天。
            // ⚠️ 这里**不能**再叠加 TriggersToday 条件：RollDay 在跨天时会把当天计数清零，
            // 叠加后间隔下限在新的一天会永远失效（写完立刻被单测抓到过）。
            if (state.LastRollDay >= 0 && dayIndex - state.LastRollDay < kMinIntervalDays)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// 掷一次骰子：返回 true 表示应当触发（并把计数器/计数推进）。
        /// <paramref name="probability"/> 为当日触发概率（0..1）。
        /// </summary>
        public static bool TryRollRandom(MarketEventState state, int dayIndex, double probability, out double roll)
        {
            roll = 1d;
            if (!CanRollRandom(state, dayIndex))
            {
                return false;
            }

            double chance = probability < 0d ? 0d : (probability > 1d ? 1d : probability);
            state.RollCounter += 1;
            roll = RollDeterministic(state.Seed, dayIndex, state.RollCounter);

            if (roll >= chance)
            {
                return false;
            }

            state.TriggersToday += 1;
            state.LastRollDay = dayIndex;
            state.TriggersTotal += 1;
            return true;
        }

        /// <summary>
        /// **已停用**（v0.6.3 玩家要求）：「大盘（全市场）级事件只由玩家触发，不再自动触发。」
        ///
        /// v0.6.2 曾用它做「每天一次大盘级无条件抽取」的记账（只看模式、不看概率 / 冷却 /
        /// 次数 / 活动数量）—— 那正是现在要删掉的行为。自动调度已改为
        /// 只从 <see cref="MarketEventCatalog.AutoSchedule"/>（**不含大盘级**）里抽取，
        /// 大盘级 8 条只能经 `ExchangeStore.TriggerMarketWideEvent` 由玩家显式触发。
        ///
        /// 保留签名与参数（不删方法、不改 <see cref="MarketEventState.LastMarketEventDay"/> 字段）
        /// 只为不打断既有调用方 / 探针的编译；**恒返回 false 且不改任何状态**，
        /// 因此谁再调用它也不会让大盘事件自动冒出来（原本的"无条件"行为已被彻底关掉）。
        /// </summary>
        public static bool TryRollMarketTier(MarketEventState state, int dayIndex, out double roll)
        {
            roll = 0d;
            return false;
        }

        /// <summary>该目录项是不是**大盘级**事件（`scope == market`）。</summary>
        public static bool IsMarketScope(MarketEventDefinition definition)
        {
            return definition != null
                && string.Equals(definition.Scope, MarketEventScope.Market, StringComparison.Ordinal);
        }

        /// <summary>
        /// 按掷骰值从目录里挑一个事件（确定性、**按权重**）。
        ///
        /// v0.5.4：目录从 8 条扩到 29 条后，均匀抽取会让"大盘级"事件占到 8/29 ≈ 28% ——
        /// 一个影响面最大、最该罕见的事件反而成了常态。现在按
        /// <see cref="MarketEventDefinition.Weight"/> 加权（个股 4 / 板块 2 / 大盘 1），
        /// 实际占比约 61% / 28% / 11%。权重全为 0 时退化为均匀，且**仍然确定**：
        /// 同一 <paramref name="roll"/> 永远给同一个结果（读档不能刷事件）。
        /// </summary>
        public static MarketEventDefinition PickDefinition(double roll, MarketEventDefinition[] catalog)
        {
            if (catalog == null || catalog.Length == 0)
            {
                return null;
            }

            double normalized = roll < 0d ? 0d : (roll >= 1d ? 0.999999d : roll);

            double total = 0d;
            for (int i = 0; i < catalog.Length; i++)
            {
                total += WeightOf(catalog[i]);
            }

            if (!(total > 0d) || double.IsNaN(total) || double.IsInfinity(total))
            {
                int plain = (int)(normalized * catalog.Length);
                if (plain < 0)
                {
                    plain = 0;
                }

                if (plain >= catalog.Length)
                {
                    plain = catalog.Length - 1;
                }

                return catalog[plain];
            }

            double target = normalized * total;
            double accumulated = 0d;
            for (int i = 0; i < catalog.Length; i++)
            {
                accumulated += WeightOf(catalog[i]);
                if (target < accumulated)
                {
                    return catalog[i];
                }
            }

            return catalog[catalog.Length - 1];
        }

        /// <summary>目录项的抽取权重（&lt;= 0 / 非有限 ⇒ 1，绝不让一条坏数据饿死整个目录）。</summary>
        public static double WeightOf(MarketEventDefinition definition)
        {
            if (definition == null)
            {
                return 1d;
            }

            double weight = definition.Weight;
            if (!(weight > 0d) || double.IsNaN(weight) || double.IsInfinity(weight))
            {
                return 1d;
            }

            return weight;
        }

        /// <summary>
        /// **个股级事件的选标规则**（契约 §十 v1.4 / v0.5.4 内容扩展）：
        /// 只从 <see cref="MarketEventDefinition.TargetSector"/> 指定的行业里挑，不再"全市场随机"。
        ///
        /// 挑选是**确定性**的：同一 <paramref name="roll"/> 永远给同一个标的（读档不能换目标）。
        /// 候选池 = 该行业的股票（排除已退市 / 停牌）；行业池为空（例如城里还没有该行业的标的）
        /// 时退化为**整个可交易股票池**，永不给出一条打空的事件。
        /// </summary>
        public static string SelectAssetTarget(MarketEventDefinition definition, IList<MarketAsset> assets, double roll)
        {
            if (assets == null || assets.Count == 0)
            {
                return string.Empty;
            }

            string sector = definition == null || definition.TargetSector == null
                ? string.Empty
                : definition.TargetSector;

            List<MarketAsset> sectorPool = new List<MarketAsset>();
            List<MarketAsset> allPool = new List<MarketAsset>();
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null || string.IsNullOrEmpty(asset.Id) || asset.Delisted || asset.Suspended)
                {
                    continue;
                }

                // 个股级事件只打**股票**：让"业绩暴雷"去打一张期货合约是说不通的。
                if (asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                allPool.Add(asset);
                if (!string.IsNullOrEmpty(sector)
                    && string.Equals(asset.SectorName, sector, StringComparison.OrdinalIgnoreCase))
                {
                    sectorPool.Add(asset);
                }
            }

            List<MarketAsset> pool = sectorPool.Count > 0 ? sectorPool : allPool;
            if (pool.Count == 0)
            {
                return string.Empty;
            }

            double normalized = roll < 0d ? 0d : (roll >= 1d ? 0.999999d : roll);
            int index = (int)(normalized * pool.Count);
            if (index < 0)
            {
                index = 0;
            }

            if (index >= pool.Count)
            {
                index = pool.Count - 1;
            }

            return pool[index].Id;
        }

        /// <summary>
        /// **恒不冲突**（玩家要求，v0.6.2 事件系统改造：解除「同一类型 / 同一标的不得重复」）。
        ///
        /// 原实现（探针第 ⑦ 项）：大盘事件与任何事件互斥、板块级同板块互斥、个股级同标的互斥。
        /// 玩家现在明确要求放开，允许：
        /// * 同一标的同期叠加多个事件（利好 + 利空同时存在）；
        /// * 同一类型事件同时作用在多个标的；
        /// * 同一类型事件**重复**作用在同一标的。
        ///
        /// 因此这里恒返回 false / null。保留签名只是为了不打断既有调用方与探针的编译；
        /// 叠加的安全性改由 <see cref="kMaxStackedImpact"/> 的**物理夹子**保证（不是业务限制）。
        /// </summary>
        public static bool ConflictsWithActive(IList<ActiveMarketEvent> active, string scope, string targetId)
        {
            return false;
        }

        /// <summary>同上，恒返回 null（不再有"冲突的那个事件"）。</summary>
        public static ActiveMarketEvent FindConflict(IList<ActiveMarketEvent> active, string scope, string targetId)
        {
            return null;
        }

        /// <summary>
        /// 同上（<paramref name="marketScopeStacks"/> 已无意义，保留只为源码兼容）：
        /// 恒返回 null —— 大盘 × 大盘、大盘 × 定向、同标的重复**一律允许**。
        /// </summary>
        public static ActiveMarketEvent FindConflict(
            IList<ActiveMarketEvent> active, string scope, string targetId, bool marketScopeStacks)
        {
            return null;
        }

        /// <summary>该事件是否作用于给定标的（作用域匹配）。</summary>
        public static bool AppliesTo(ActiveMarketEvent active, string assetId, string board)
        {
            if (active == null)
            {
                return false;
            }

            if (string.Equals(active.Scope, MarketEventScope.Market, StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(active.Scope, MarketEventScope.Asset, StringComparison.Ordinal))
            {
                return string.Equals(active.TargetId, assetId, StringComparison.Ordinal);
            }

            if (string.Equals(active.Scope, MarketEventScope.Sector, StringComparison.Ordinal))
            {
                return string.Equals(active.TargetId, board, StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        /// <summary>
        /// 把事件幅度换算成**等值名义订单金额**：`幅度% × 市值`。
        ///
        /// **这就是"按市值归一"的落点**：随后走引擎的 `ComputeImpactRate`
        /// （`depth = max(Depth, 市值 × DepthFraction)`），与玩家下单**完全同一条路径**，
        /// 因此不可能绕过总股本机制的体量约束。
        /// </summary>
        public static double EquivalentNotional(double magnitudePercent, double marketCap)
        {
            double percent = NormalizeMagnitude(magnitudePercent);
            if (marketCap <= 0d || Math.Abs(percent) < 0.0000001d)
            {
                return 0d;
            }

            return marketCap * (percent / 100d);
        }
    }
}
