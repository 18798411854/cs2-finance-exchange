using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    // =========================================================================
    // 股价异动监管（参照 A 股「股票交易异常波动 / 严重异常波动」核查规则）
    //
    // 真实规则（上交所《交易规则》第 4.4 条 / 深交所《交易规则》第 4.3 条，及
    // 各板块《异常波动实施细则》）：
    //   ① 异常波动（一般）：连续 3 个交易日**收盘价涨跌幅偏离值累计**达 ±20%
    //      （偏离值 = 个股涨跌幅 − 对应指数涨跌幅）；
    //   ② 换手率异常：连续 3 个交易日累计换手率达 20%（换手率分母为自由流通股本）；
    //   ③ 严重异常波动（创业板 / 科创板）：连续 10 个交易日累计偏离值达 ±100%；
    //   ④ 处置：一般异动 ⇒ 交易所发布「异常波动公告」并要求公司核查，该股**强制上龙虎榜**；
    //      严重异动 ⇒ **停牌核查**（停牌期间不得交易，复牌后恢复）＋ 公告 ＋ 上龙虎榜。
    //
    // 本文件的职责（与 RiskWarningRules 同风格）：
    //   · **纯函数 + 集中常量**，不读行情、不写状态；
    //   · 每条阈值都写明「真实规则原文 / 游戏换算值 / 换算理由」；
    //   · 落地（改状态 / 公告 / 龙虎榜 / 停牌 / 情绪冲击）全部在 ExchangeStore 与 MarketEngine。
    //
    // ⚠️ 玩家豁免（硬要求，见 ExchangeStore 的闸门注释）：
    //   异动判定**只看价格与换手率结果**，不看是谁买的；
    //   因此"玩家把价格推上去"会触发异动（合理：市场确实异动了），
    //   但**没有任何处置针对玩家**：不停玩家的牌、不冻结持仓、不限制操作；
    //   停牌核查期间 **平仓永远放行**（减风险动作），只禁止开新仓。
    // =========================================================================

    /// <summary>异动等级（存档用整数，旧档缺失 = 0）。</summary>
    [Serializable]
    public enum AbnormalMoveLevel
    {
        /// <summary>正常（无异动）。</summary>
        None = 0,

        /// <summary>一般异常波动（公告 + 强制上龙虎榜）。</summary>
        General = 1,

        /// <summary>严重异常波动（公告 + 强制上龙虎榜 + 停牌核查 1 个游戏日）。</summary>
        Severe = 2,
    }

    /// <summary>异动方向（情绪冲击的符号来源）。</summary>
    public static class AbnormalMoveDirection
    {
        /// <summary>向上异动（涨）：市民追涨（herd &gt; 0），权重提升。</summary>
        public const int Up = 1;

        /// <summary>方向不明（纯换手率异常且价格基本走平）：只公告，不注入情绪冲击。</summary>
        public const int Neutral = 0;

        /// <summary>向下异动（跌）：市民恐慌（panic &gt; 0、herd &lt; 0），权重下降。</summary>
        public const int Down = -1;

        public static int FromDeviation(double deviationPercent, double deadBandPercent)
        {
            if (deviationPercent > deadBandPercent)
            {
                return Up;
            }

            if (deviationPercent < -deadBandPercent)
            {
                return Down;
            }

            return Neutral;
        }
    }

    /// <summary>
    /// **全部阈值常量**（唯一改动点 —— 任何阈值只能在这里改）。
    ///
    /// 换算总原则（"阈值按游戏节奏调整"）：**百分比照抄真实规则，窗口按游戏节奏缩短**。
    /// 理由：真实 A 股一年 ≈ 240 个交易日，本模组一个游戏年 = 12 天（实测 288 拍/日），
    /// 10 个交易日的窗口在游戏里相当于"跨了将近一个游戏年"，异动根本无法在玩家感知窗口内闭环。
    /// 因此严重异动的窗口从 10 日压到 5 日，其余（±20% / ±60% / 换手 20%）保持真值。
    /// </summary>
    public static class AbnormalMoveThresholds
    {
        // =====================================================================
        // ① 异常波动（一般）
        // =====================================================================

        /// <summary>
        /// 一般异动的窗口（单位：**游戏日**）。
        /// 真实规则：连续 3 个**交易日**。
        /// 游戏内采用：3 个游戏日（不换算 —— 3 日窗口本身就是 A 股最有辨识度的口径）。
        /// 理由：窗口过长会让"异动"永远落在玩家已经忘掉的行情里；3 日是"最近一次热搜"的量级。
        /// </summary>
        public const int NormalWindowDays = 3;

        /// <summary>
        /// 一般异动的**相对指数偏离值**阈值（%，正负对称）。
        /// 真实规则：连续 3 个交易日收盘价**涨跌幅偏离值累计**达 ±20%。
        /// 游戏内采用：连续 3 个游戏日「个股涨跌幅 − 大盘指数涨跌幅」累计达 ±20%。
        /// 换算理由：**必须用相对指数**而不是绝对涨幅 —— 大盘整体涨 20% 时
        /// 所有票都涨 20% 并不构成该股的异动（真实规则里"偏离值"的定义就是这个意思）。
        /// </summary>
        public const double NormalDeviationPercent = 20d;

        // =====================================================================
        // ② 换手率异常
        // =====================================================================

        /// <summary>换手率窗口（游戏日）。真实规则：连续 3 个交易日累计换手率达 20%。</summary>
        public const int TurnoverWindowDays = 3;

        /// <summary>
        /// 换手率阈值（%，**分母 = 自由流通股本**）。
        /// 真实规则：连续 3 个交易日累计换手率达 20%。
        /// 游戏内采用：连续 3 个游戏日「日成交量之和 ÷ 自由流通股本」达 20%。
        ///
        /// ⚠️ **精度如实说明**（必须写进报告，不许含糊）：
        ///   · 分子用**日线蜡烛的 Volume**（= 当日全部 tick 的成交量之和），不是 `asset.Volume`
        ///     （那是**每拍**成交量，全市场约 1.2%/拍，用它会得到"永远不触发"的假换手率）；
        ///   · 分母用 `MarketAsset.FreeFloatShares()`（= 总股本 − 限售股）。
        ///     新股限售那条线正在把分母改成"自由流通"，本文件**只读**同一个函数，因此天然共存：
        ///     限售未解禁时换手率按自由流通算（更高的真实换手），解禁后自动与总股本一致。
        ///   · **已知失真**：本模组的合成成交量与股本不成比例（实测 288 拍/日下
        ///     日成交量约 3,300 万股 vs 自由流通 960 万股 ⇒ 单日 ≈346%），
        ///     因此"20%/3 日"这个**绝对**阈值在实际存档里恒为真 ⇒ 规则退化成"每天都公告"。
        ///     为了不让规则失效，本实现额外叠一条**相对门槛**
        ///     （<see cref="TurnoverRelativeMultiple"/> × 市场同期换手率中位数），
        ///     绝对 20% 仍然保留（两个条件同时满足才算异动）。
        ///     把 <see cref="TurnoverRelativeMultiple"/> 设为 0 即回到"纯绝对 20%"的真实规则。
        /// </summary>
        public const double TurnoverPercent = 20d;

        /// <summary>
        /// 换手率异常的**相对门槛倍数**（相对全市场同期换手率中位数）。
        ///
        /// 真实规则：无此条（真实市场的成交量与股本天然成比例，绝对 20% 已经足够区分度）。
        /// 游戏内采用：该股 3 日累计换手率同时 ≥ 市场中位数 × 2.0。
        /// 换算理由：本模组 288 拍/日 ⇒ 日成交量 ≈ 3.4 × 自由流通股本，绝对阈值恒真；
        /// "异动"的本意是**比同类突出**，用 2 倍中位数保留这个内核（实测中位数 ≈346%/日，
        /// 2 倍 ≈ 690%/日，只有真正被扫货的票才越线）。
        /// 设为 0 ⇒ 关闭相对门槛（回到真实规则的纯绝对口径）。
        /// </summary>
        public const double TurnoverRelativeMultiple = 2.0d;

        /// <summary>
        /// 纯换手率异动的**方向死区**（%）：3 日偏离绝对值不超过它 ⇒ 视为"方向不明"。
        /// 真实规则：无（交易所公告只写"换手率异常"，不判方向）。
        /// 游戏内采用：±0.5% 以内不注入情绪冲击（只公告），避免"价格没动却说市民在追涨"。
        /// </summary>
        public const double TurnoverDirectionDeadBandPercent = 0.5d;

        // =====================================================================
        // ③ 严重异常波动
        // =====================================================================

        /// <summary>
        /// 严重异动的窗口（游戏日）。
        /// 真实规则：连续 10 个交易日（创业板 / 科创板累计偏离值 ±100%）。
        /// 游戏内采用：**5 个游戏日**（缩短窗口，因为游戏节奏快）。
        /// 换算理由：10 日 ≈ 一个游戏年的 5/6（12 天/年），玩家几乎不可能在它结束前保持关注；
        /// 5 日既能覆盖一次持续的炒作，又能在半局内闭环"停牌核查 → 复牌"。
        /// </summary>
        public const int SevereWindowDays = 5;

        /// <summary>
        /// 严重异动的偏离值阈值（%，正负对称）。
        /// 真实规则：连续 10 个交易日累计偏离值达 ±100%（创业板 / 科创板）。
        /// 游戏内采用：连续 5 个游戏日累计偏离达 **±60%**。
        /// 换算理由：窗口缩短到 1/2，阈值同比压到 60%（≈ 100% × 5/10 再留一点余量）：
        /// 单一游戏日的涨跌停是 ±10%，5 日理论极限 ±61%（复利），60% 恰好是"连续打满"的量级，
        /// 保留"严重异动 ≈ 连续涨停/跌停"的可辨识性。
        /// </summary>
        public const double SevereDeviationPercent = 60d;

        // =====================================================================
        // ④ 处置措施
        // =====================================================================

        /// <summary>
        /// 严重异动的停牌核查天数（游戏日）。
        /// 真实规则：停牌核查（无固定天数，由公司披露核查结果后复牌，通常 1–5 个交易日）。
        /// 游戏内采用：**1 个游戏日**（次日全天停牌）。
        /// 换算理由：游戏里"停牌一整天"已经是极强的处置（288 拍不能开仓）；
        /// 更长会让玩家持仓被锁死太久，违背"给玩家离场通道"的产品口径。
        /// ⚠️ 停牌期间**平仓放行**（见 ExchangeStore.ClosePosition 的注释）。
        /// </summary>
        public const int SevereHaltDays = 1;

        /// <summary>
        /// 同一标的的**冷却期**（游戏日）：刚被公告过的标的在冷却期内不再重复公告。
        /// 真实规则：无明文冷却，但交易所对同一情形短期内不重复公示（"已核查"状态）。
        /// 游戏内采用：3 个游戏日（= 一般异动一个完整窗口）。
        /// 换算理由：滚动窗口会让同一个"连续 3 日达标"连续多天命中，
        /// 没有冷却就会出现"同一只票连着 3 天各发一条公告"的刷屏。
        /// 设为 0 ⇒ 关闭冷却（每条命中都公告）。
        /// </summary>
        public const int CooldownDays = 3;

        // =====================================================================
        // ⑤ 情绪接入（市民 herd / panic 冲击）
        // =====================================================================
        //
        // ⚠️ 与 ST/退市那条线的边界：那边用 MarketAsset.RiskPanicImpulse / RiskHerdImpulse
        //    （RiskWarningRules.PanicImpulseFor / HerdImpulseFor）。本文件**另立自己的常量**，
        //    冲击写进 MarketAsset.AbnormalPanicImpulse / AbnormalHerdImpulse，
        //    两条通道互不覆盖（MarketEngine 里分别衰减、分别消费）。

        /// <summary>
        /// 向上异动的**从众冲击**（herd，0..1）：市民追涨 ⇒ CitizenWeight 提升。
        /// 真实规则：无（真实市场没有可调的 herd 参数）。
        /// 游戏内采用：+0.35（一般异动）。
        /// 换算理由：0.35 在 CitizenWeight 里等价于"目标权重 ×(1 + kHerdWeightBoost × 0.35)"，
        /// 是可观测但不会立刻把市民持仓翻倍的中等强度；严重异动再乘 1.8。
        /// </summary>
        public const double UpHerdShock = 0.35d;

        /// <summary>
        /// 向下异动的**从众冲击**（herd，负值）：市民跟着卖 ⇒ CitizenWeight 下降。
        /// 真实规则：无。游戏内采用：−0.30（比上涨略小：恐慌已经由 panic 那一档额外扣一次）。
        /// </summary>
        public const double DownHerdShock = 0.30d;

        /// <summary>
        /// 向下异动的**恐慌冲击**（panic，0..1）：市民恐慌撤离 ⇒ CitizenWeight 按恐慌降权。
        /// 真实规则：无。游戏内采用：+0.30。
        /// 换算理由：MarketEngine 的恐慌死区是"近端累计跌 3.75%"，一次异动（±20% 以上）
        /// 本身就已经远超死区，这里给 0.30 是为了让**权重**也同步走低（不只是价格）。
        /// </summary>
        public const double DownPanicShock = 0.30d;

        /// <summary>
        /// 严重异动的冲击倍率（要求 ③：严重 ×1.8）。
        /// 真实规则：无（真实处置是停牌，不量化情绪）。
        /// 游戏内采用：1.8（一般异动的 1.8 倍，夹到 [−1, 1] / [0, 1]）。
        /// 换算理由：1.8 × 0.35 = 0.63，仍在 1.0 以内 ⇒ 不会顶格锁死，
        /// 但明显强于一般异动（断言⑬要求可量化比较）。
        /// </summary>
        public const double SevereShockMultiplier = 1.8d;

        /// <summary>
        /// 异动冲击对**该标的自身收益**的权重（每拍）：`totalReturn += PriceGain × (herd − panic)`。
        /// 真实规则：无。游戏内采用：0.02。
        /// 换算理由（关键）：本模组里 per-asset 情绪只改 CitizenWeight（持仓占比），
        /// **不直接改价格**；若不加这一项，"异动有情绪影响"就只是字段游戏（玩家实测无感）。
        /// 0.02 × 0.35 = 0.7%/拍（一般）、0.02 × 0.63 = 1.26%/拍（严重），
        /// 单拍收益上限是 4%，因此它是"明显的额外推力"但不越权。
        /// 冲击按 0.88/拍衰减 ⇒ 40 拍后只剩 0.6%（断言⑮），不会永久抬高价格。
        /// </summary>
        public const double PriceGain = 0.02d;

        /// <summary>
        /// 冲击衰减率（每拍）。**复用 MarketEngine 的 panic 记忆衰减值**（0.88），
        /// 不另造一套衰减曲线：异动与 ST 冲击应当按同一节奏退潮。
        /// </summary>
        public const double DecayPerTick = 0.88d;

        /// <summary>衰减到该值以下视为 0（避免 1e-9 级别的残值长期挂在存档外）。</summary>
        public const double ImpulseEpsilon = 0.0001d;

        // =====================================================================
        // ⑥ 异动预告（"再涨 X% / 再跌 Y% 就触发"）
        // =====================================================================
        //
        // 用途（玩家玩法）：市民/机构据此**规避监管**（临界时降低买入/卖出意愿），
        // 玩家也可以据此**故意顶价/砸盘**把某只票顶成异动，从而锁住机构与市民的卖出。
        //
        // 语义约定（重要，别用 0 当"没有"）：
        //   · 距离 &gt; 0        = 还需这么多百分点；
        //   · <see cref="ForecastNoData"/> = **数据不足，无法预告**（不编造，断言⑲）；
        //   · <see cref="ForecastAlreadyAbnormal"/> = **已处于异动**（不再是数字，断言⑱）。

        /// <summary>预告哨兵：数据不足（历史序列不够），无法预告。</summary>
        public const double ForecastNoData = -1d;

        /// <summary>预告哨兵：已处于异动状态（一般或严重）。</summary>
        public const double ForecastAlreadyAbnormal = -2d;

        /// <summary>
        /// "临界"判定（百分点）：距离阈值小于它 ⇒ 市民/机构开始**规避监管**。
        /// 真实规则：无（真实市场没有交易所预告机制）。
        /// 游戏内采用：3.0 个百分点。
        /// 换算理由：一般异动阈值是 20%，3% 相当于"窗口已经用掉 85%" ——
        /// 再有一根中等阳线/阴线就会越线，是理性主体真正会开始收手的区间。
        /// </summary>
        public const double ForecastNearPercent = 3.0d;

        /// <summary>
        /// 临界时对市民**目标权重**的削减系数（0..1）：越接近触发削减越多。
        /// 真实规则：无。游戏内采用：0.45（临近触发时目标权重最多 ×0.55）。
        /// 换算理由：必须**显著小于** herd/panic 的冲击力度（0.55 倍权重 vs 恐慌最大 0.75 折），
        /// 否则"规避监管"会盖过"真实情绪"，本末倒置 ⇒ 上限 0.45。
        /// </summary>
        public const double ForecastCautionWeight = 0.45d;

        // =====================================================================
        // ⑦ 异动触发后：市民/机构**卖出锁定**（玩家完全豁免）
        // =====================================================================

        /// <summary>
        /// 严重异动触发后，该股**大户桶**（Affluent）的**卖出锁定期**（游戏日）。
        /// 真实规则：无（真实 A 股没有"异动后锁机构持仓"的制度）。
        /// 游戏内采用：10 个游戏日（与 5% 举牌锁定的 10 日同量级）。
        /// 换算理由：这是玩家要求的**玩法**：玩家可以故意把某只票顶成异动 ⇒
        /// 该股机构/市民被锁住不能卖 ⇒ 玩家获得操作空间。10 日 ≈ 一局的中等周期：
        /// 足够形成"锁仓 → 拉升/砸盘"的博弈窗口，又不至于永久锁死流动性。
        /// ⚠️ **玩家不受任何影响**（玩家的开仓/平仓/卖出全部照常）。
        /// ⚠️ 与 BlockHolderLockRules 的 5% 举牌锁定是**两套独立机制**：
        ///    那边锁的是"桶的减持"（起因不同、常量不同、字段不同）；
        ///    本锁只拦"市民/机构把持仓**减少**"这一个方向，两者**叠加生效**（谁先到期看谁）。
        /// </summary>
        public const int SevereLockDays = 10;

        /// <summary>
        /// 锁定门槛（游戏币）：大户桶在该股的**持仓市值** ≥ 它才锁。
        /// 真实规则：无（真实 A 股没有"异动后锁大户"的制度）。
        /// 游戏内采用：5,000,000。
        /// 换算理由（玩家指定）：500 万是本模组"大户"的现实量级（与市民贷款单笔上限、
        /// 5% 举牌锁定的仓位量级同阶）；低于它的持仓锁了也没有博弈价值。
        /// ⚠️ 简化说明（"以桶代主体"）：本模组没有逐人账本，只有**三个聚合桶**，
        ///    因此这里的"大户持仓市值" = 该股市民总持仓 × 大户桶权重。
        ///    阈值判定的是**大户桶整体**是否达标，不是逐个大户是否达标 —— 这是当前模型能做到的粒度。
        /// </summary>
        public const double AffluentLockThreshold = 5000000d;

        /// <summary>
        /// 复牌抛盘的**恐慌冲击**（0..1）：严重异动停牌核查结束时，未被限制的散户负面情绪爆发。
        /// 真实规则：无（真实停牌复牌后的补跌是市场行为，不是制度）。
        /// 游戏内采用：0.40（比一次一般异动的 0.30 更强，弱于严重异动本身 0.54）。
        /// 换算理由：复牌补跌通常是"一根中阴线"的量级；0.40 经 0.02 价压权重换算约 −0.8%/拍起，
        /// 40 拍后按 0.88 衰减到 0.6%，**不会变成永久暴跌**。
        /// </summary>
        public const double ResumePanicBurst = 0.40d;

        /// <summary>
        /// 复牌抛盘的**散户目标权重下调**初值（0..1，只作用于散户桶）。
        /// 真实规则：无。游戏内采用：0.50（散户目标持仓先砍一半，再按 0.88/拍恢复）。
        /// 换算理由：这是"散户比大户更容易被吓跑"的量化表达；上限 <see cref="ResumeRetailSelloffMax"/>，
        /// 保证散户持仓不会被清零（否则等于把散户踢出该股）。
        /// </summary>
        public const double ResumeRetailSelloff = 0.50d;

        /// <summary>散户抛盘的**下调上限**（0..1）：任何情况下散户目标持仓至少保留 1-该值。</summary>
        public const double ResumeRetailSelloffMax = 0.60d;

        // =====================================================================
        // 序列与记录容量
        // =====================================================================

        /// <summary>
        /// 每标的保留的日收盘样本数。必须 ≥ <see cref="SevereWindowDays"/> + 1（= 6），
        /// 留 12 个点给诊断/界面看趋势。
        /// </summary>
        public const int MaxSeriesPoints = 12;

        /// <summary>公告记录最多保留条数（旧 → 新，超出丢最旧）。</summary>
        public const int MaxRecords = 60;

        /// <summary>停牌核查的停牌原因文案前缀（写进 MarketAsset.SuspendReason）。</summary>
        public const string HaltReasonPrefix = "严重异常波动停牌核查";

        /// <summary>
        /// 强制上龙虎榜的"上榜原因"文案。
        /// ⚠️ 刻意用**中文可读文案**而不是英文代码：主界面的
        /// `LEADERBOARD_REASON_TEXT[reason] || reason` 会原样显示它，
        /// 因此不需要改 UI 就能让玩家看到"异常波动强制上榜"（不碰监管 UI 那条线）。
        /// </summary>
        public const string LeaderboardReason = "异常波动强制上榜";
    }

    /// <summary>异动触发原因代码（固定文案，日志 / 存档 / 断言共用）。</summary>
    public static class AbnormalMoveReason
    {
        /// <summary>相对指数偏离值达标（涨）。</summary>
        public const string DeviationUp = "deviationUp";

        /// <summary>相对指数偏离值达标（跌）。</summary>
        public const string DeviationDown = "deviationDown";

        /// <summary>换手率异常（方向由 3 日偏离决定）。</summary>
        public const string Turnover = "turnover";
    }

    /// <summary>
    /// 规则判定输入：**单支标的**的可观测序列。纯数据、无副作用，便于单测直接构造。
    /// 序列约定：**旧 → 新**（末尾是最近一个游戏日）。
    /// </summary>
    [Serializable]
    public sealed class AbnormalMoveInput
    {
        /// <summary>标的 id（诊断 / 日志）。</summary>
        public string AssetId;

        /// <summary>交易代码。</summary>
        public string Symbol;

        /// <summary>日收盘价序列（旧 → 新，与 <see cref="IndexCloses"/> **同日对齐**）。</summary>
        public List<double> Closes;

        /// <summary>大盘指数日收盘序列（旧 → 新，与 <see cref="Closes"/> 同日对齐）。</summary>
        public List<double> IndexCloses;

        /// <summary>已完成游戏日的日成交量序列（旧 → 新，单位：股）。</summary>
        public List<double> DailyVolumes;

        /// <summary>自由流通股本（换手率分母）。</summary>
        public double FreeFloatShares;

        /// <summary>
        /// 总股本（新股期的换手率分母）。
        ///
        /// 新股上市初期限售股未解禁 ⇒ 自由流通股本很小，用自由流通做分母会算出**虚高**换手率，
        /// 进而误触换手率异动监管（真实交易所对新股另有口径）。&lt;= 0 ⇒ 退回自由流通股本。
        /// </summary>
        public double TotalShares;

        /// <summary>是否处于新股期（由 <see cref="ListingRules.IsNewListing"/> 判定）。</summary>
        public bool NewListing;

        /// <summary>全市场同期换手率中位数（%）；&lt;= 0 ⇒ 不做相对门槛。</summary>
        public double MarketMedianTurnoverPercent;

        public AbnormalMoveInput()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Closes = new List<double>();
            IndexCloses = new List<double>();
            DailyVolumes = new List<double>();
        }
    }

    /// <summary>一次异动判定的结果。**纯数据**，由 <see cref="AbnormalMoveRules.Evaluate"/> 填出。</summary>
    [Serializable]
    public sealed class AbnormalMoveDecision
    {
        /// <summary>判定等级（None = 无异动）。</summary>
        public AbnormalMoveLevel Level;

        /// <summary>方向（见 <see cref="AbnormalMoveDirection"/>）。</summary>
        public int Direction;

        /// <summary>触发原因代码（见 <see cref="AbnormalMoveReason"/>）。</summary>
        public string ReasonCode;

        /// <summary>触发原因文案（中文，供公告 / 界面）。</summary>
        public string ReasonText;

        /// <summary>窗口内相对指数偏离值（%，正 = 跑赢大盘）。</summary>
        public double DeviationPercent;

        /// <summary>窗口内累计换手率（%）。</summary>
        public double TurnoverPercent;

        /// <summary>实际使用的窗口天数。</summary>
        public int WindowDays;

        /// <summary>是否应停牌核查（仅严重异动为 true）。</summary>
        public bool ShouldHalt;

        public AbnormalMoveDecision()
        {
            Level = AbnormalMoveLevel.None;
            Direction = AbnormalMoveDirection.Neutral;
            ReasonCode = string.Empty;
            ReasonText = string.Empty;
        }
    }

    /// <summary>
    /// **异动规则**（纯函数）：窗口偏离值、累计换手率、等级判定、情绪冲击换算。
    /// 所有函数都不抛异常；输入不足一律返回"无法判定"（fail-safe：宁可不触发，不猜历史）。
    /// </summary>
    public static class AbnormalMoveRules
    {
        /// <summary>
        /// 窗口内**相对指数偏离值**（%）：`(个股累计涨跌幅 − 指数累计涨跌幅) × 100`。
        ///
        /// 返回 false 的条件（"算不出来"）：
        ///   · 序列 null / 长度不足 window+1（**不拿现有天数凑**，更不造历史）；
        ///   · 起点价或起点指数 &lt;= 0（坏数据）；
        ///   · 任一值非有限。
        /// 只有返回 true 的结果才允许参与判定 —— 这是"指数日收盘刚上线那几天不误报"的保证。
        /// </summary>
        public static bool TryCumulativeRelativeDeviation(
            IList<double> closes,
            IList<double> indexCloses,
            int windowDays,
            out double deviationPercent)
        {
            deviationPercent = 0d;
            if (closes == null || indexCloses == null || windowDays <= 0)
            {
                return false;
            }

            if (closes.Count < windowDays + 1 || indexCloses.Count < windowDays + 1)
            {
                return false;
            }

            double closeStart = closes[closes.Count - 1 - windowDays];
            double closeEnd = closes[closes.Count - 1];
            double indexStart = indexCloses[indexCloses.Count - 1 - windowDays];
            double indexEnd = indexCloses[indexCloses.Count - 1];
            if (!IsGood(closeStart) || !IsGood(closeEnd) || !IsGood(indexStart) || !IsGood(indexEnd))
            {
                return false;
            }

            double assetReturn = closeEnd / closeStart - 1d;
            double indexReturn = indexEnd / indexStart - 1d;
            deviationPercent = (assetReturn - indexReturn) * 100d;
            return !double.IsNaN(deviationPercent) && !double.IsInfinity(deviationPercent);
        }

        /// <summary>
        /// 窗口内**累计换手率**（%）= Σ(最近 windowDays 个**已完成**游戏日的日成交量) ÷ 自由流通股本 × 100。
        ///
        /// 算不出来（返回 0）的条件：自由流通股本 &lt;= 0、序列不足、含非有限值。
        /// ⚠️ 返回值 0 与"真的 0"在判定里等价 —— 换手率异常要求 &gt; 0，因此安全。
        /// </summary>
        public static double CumulativeTurnoverPercent(
            IList<double> dailyVolumes,
            int windowDays,
            double freeFloatShares)
        {
            return CumulativeTurnoverPercent(dailyVolumes, windowDays, freeFloatShares, freeFloatShares, false);
        }

        /// <summary>
        /// 换手率的**分母口径**（玩法建议书第一批 ⑤）。
        ///
        /// 事故：新股前 5 个游戏日限售未解禁 ⇒ 自由流通股本分母很小 ⇒ 换手率虚高
        /// ⇒ 「看起来异常活跃」，既误导玩家判断流动性，也可能误触换手率异动监管。
        /// 真实交易所对新股另有口径；这里对齐：**新股期用总股本**，解禁后自动回到自由流通。
        /// </summary>
        public static double TurnoverDenominator(double freeFloatShares, double totalShares, bool newListing)
        {
            if (newListing && IsGood(totalShares) && totalShares > freeFloatShares)
            {
                return totalShares;
            }

            return freeFloatShares;
        }

        /// <summary>
        /// 窗口内**累计换手率**（%），分母按 <paramref name="newListing"/> 选口径
        /// （见 <see cref="TurnoverDenominator"/>）。
        /// </summary>
        public static double CumulativeTurnoverPercent(
            IList<double> dailyVolumes,
            int windowDays,
            double freeFloatShares,
            double totalShares,
            bool newListing)
        {
            double freeFloat = freeFloatShares;
            if (dailyVolumes == null || windowDays <= 0 || !IsGood(freeFloat))
            {
                return 0d;
            }

            if (dailyVolumes.Count < windowDays)
            {
                return 0d;
            }

            double denominator = TurnoverDenominator(freeFloat, totalShares, newListing);
            if (!IsGood(denominator) || denominator <= 0d)
            {
                return 0d;
            }

            double sum = 0d;
            for (int i = dailyVolumes.Count - windowDays; i < dailyVolumes.Count; i++)
            {
                double volume = dailyVolumes[i];
                if (!IsGood(volume) || volume < 0d)
                {
                    return 0d;
                }

                sum += volume;
            }

            double percent = sum / denominator * 100d;
            return !double.IsNaN(percent) && !double.IsInfinity(percent) ? percent : 0d;
        }

        /// <summary>按相对门槛算出生效的换手率阈值（%）。</summary>
        public static double EffectiveTurnoverThreshold(double marketMedianTurnoverPercent)
        {
            double floor = AbnormalMoveThresholds.TurnoverPercent;
            if (IsGood(marketMedianTurnoverPercent) && marketMedianTurnoverPercent > 0d
                && AbnormalMoveThresholds.TurnoverRelativeMultiple > 0d)
            {
                double relative = marketMedianTurnoverPercent * AbnormalMoveThresholds.TurnoverRelativeMultiple;
                if (relative > floor)
                {
                    floor = relative;
                }
            }

            return floor;
        }

        /// <summary>
        /// **等级判定**。顺序：严重异动（5 日 ±60%）→ 一般异动（3 日 ±20%）→ 换手率异常。
        /// 先判严重：一个 5 日窗口同时满足 ±20% 与 ±60% 时，结论必须是"严重"。
        /// </summary>
        public static AbnormalMoveDecision Evaluate(AbnormalMoveInput input)
        {
            AbnormalMoveDecision decision = new AbnormalMoveDecision();
            if (input == null)
            {
                return decision;
            }

            double severeDeviation;
            if (TryCumulativeRelativeDeviation(
                    input.Closes,
                    input.IndexCloses,
                    AbnormalMoveThresholds.SevereWindowDays,
                    out severeDeviation)
                && Math.Abs(severeDeviation) >= AbnormalMoveThresholds.SevereDeviationPercent)
            {
                decision.Level = AbnormalMoveLevel.Severe;
                decision.Direction = severeDeviation >= 0d ? AbnormalMoveDirection.Up : AbnormalMoveDirection.Down;
                decision.DeviationPercent = severeDeviation;
                decision.WindowDays = AbnormalMoveThresholds.SevereWindowDays;
                decision.ShouldHalt = true;
                decision.ReasonCode = decision.Direction == AbnormalMoveDirection.Up
                    ? AbnormalMoveReason.DeviationUp
                    : AbnormalMoveReason.DeviationDown;
                decision.ReasonText = BuildDeviationText(decision.WindowDays, severeDeviation, true);
                // 换手率也填上（公告里两行都显示；换手率算不出来就是 0，不影响等级）。
                decision.TurnoverPercent = CumulativeTurnoverPercent(
                    input.DailyVolumes,
                    AbnormalMoveThresholds.TurnoverWindowDays,
                    input.FreeFloatShares,
                    input.TotalShares,
                    input.NewListing);
                return decision;
            }

            double deviation;
            bool hasDeviation = TryCumulativeRelativeDeviation(
                input.Closes,
                input.IndexCloses,
                AbnormalMoveThresholds.NormalWindowDays,
                out deviation);
            if (hasDeviation && Math.Abs(deviation) >= AbnormalMoveThresholds.NormalDeviationPercent)
            {
                decision.Level = AbnormalMoveLevel.General;
                decision.Direction = deviation >= 0d ? AbnormalMoveDirection.Up : AbnormalMoveDirection.Down;
                decision.DeviationPercent = deviation;
                decision.WindowDays = AbnormalMoveThresholds.NormalWindowDays;
                decision.ShouldHalt = false;
                decision.ReasonCode = decision.Direction == AbnormalMoveDirection.Up
                    ? AbnormalMoveReason.DeviationUp
                    : AbnormalMoveReason.DeviationDown;
                decision.ReasonText = BuildDeviationText(decision.WindowDays, deviation, false);
                decision.TurnoverPercent = CumulativeTurnoverPercent(
                    input.DailyVolumes,
                    AbnormalMoveThresholds.TurnoverWindowDays,
                    input.FreeFloatShares,
                    input.TotalShares,
                    input.NewListing);
                return decision;
            }

            double turnoverPercent = CumulativeTurnoverPercent(
                input.DailyVolumes,
                AbnormalMoveThresholds.TurnoverWindowDays,
                input.FreeFloatShares,
                input.TotalShares,
                input.NewListing);
            double turnoverFloor = EffectiveTurnoverThreshold(input.MarketMedianTurnoverPercent);
            if (turnoverPercent > 0d && turnoverPercent >= turnoverFloor)
            {
                decision.Level = AbnormalMoveLevel.General;
                decision.TurnoverPercent = turnoverPercent;
                decision.WindowDays = AbnormalMoveThresholds.TurnoverWindowDays;
                decision.DeviationPercent = hasDeviation ? deviation : 0d;
                decision.Direction = hasDeviation
                    ? AbnormalMoveDirection.FromDeviation(
                        deviation, AbnormalMoveThresholds.TurnoverDirectionDeadBandPercent)
                    : AbnormalMoveDirection.Neutral;
                decision.ShouldHalt = false;
                decision.ReasonCode = AbnormalMoveReason.Turnover;
                decision.ReasonText = string.Format(
                    "连续 {0} 个游戏日累计换手率 {1:0.##}%（阈值 {2:0.##}%）",
                    decision.WindowDays,
                    turnoverPercent,
                    turnoverFloor);
                return decision;
            }

            return decision;
        }

        /// <summary>从众冲击（herd，−1..+1）：向上追涨 / 向下跟卖 / 方向不明为 0。</summary>
        public static double HerdShockFor(AbnormalMoveLevel level, int direction)
        {
            double multiplier = ShockMultiplier(level);
            if (multiplier <= 0d)
            {
                return 0d;
            }

            if (direction == AbnormalMoveDirection.Up)
            {
                return Clamp(AbnormalMoveThresholds.UpHerdShock * multiplier, -1d, 1d);
            }

            if (direction == AbnormalMoveDirection.Down)
            {
                return Clamp(-AbnormalMoveThresholds.DownHerdShock * multiplier, -1d, 1d);
            }

            return 0d;
        }

        /// <summary>恐慌冲击（panic，0..1）：只有向下异动才注入。</summary>
        public static double PanicShockFor(AbnormalMoveLevel level, int direction)
        {
            double multiplier = ShockMultiplier(level);
            if (multiplier <= 0d || direction != AbnormalMoveDirection.Down)
            {
                return 0d;
            }

            return Clamp(AbnormalMoveThresholds.DownPanicShock * multiplier, 0d, 1d);
        }

        /// <summary>等级 → 冲击倍率（None / 一般 = 1，严重 = 1.8）。</summary>
        public static double ShockMultiplier(AbnormalMoveLevel level)
        {
            if (level == AbnormalMoveLevel.None)
            {
                return 0d;
            }

            return level == AbnormalMoveLevel.Severe
                ? AbnormalMoveThresholds.SevereShockMultiplier
                : 1d;
        }

        /// <summary>等级中文名（公告 / 界面 / 断言文案共用）。</summary>
        public static string Describe(AbnormalMoveLevel level)
        {
            switch (level)
            {
                case AbnormalMoveLevel.Severe:
                    return "严重异常波动";
                case AbnormalMoveLevel.General:
                    return "异常波动";
                default:
                    return "正常";
            }
        }

        /// <summary>公告标题文案（例：「严重异常波动（连续 5 个游戏日偏离 +61.2%）」）。</summary>
        public static string BuildAnnouncementTitle(AbnormalMoveDecision decision)
        {
            if (decision == null || decision.Level == AbnormalMoveLevel.None)
            {
                return string.Empty;
            }

            if (string.Equals(decision.ReasonCode, AbnormalMoveReason.Turnover, StringComparison.Ordinal))
            {
                return Describe(decision.Level) + "：" + decision.ReasonText;
            }

            return Describe(decision.Level) + "：" + decision.ReasonText;
        }

        private static string BuildDeviationText(int windowDays, double deviationPercent, bool severe)
        {
            return string.Format(
                "连续 {0} 个游戏日相对大盘偏离 {1}{2:0.##}%（阈值 ±{3:0.##}%）{4}",
                windowDays,
                deviationPercent >= 0d ? "+" : string.Empty,
                deviationPercent,
                severe
                    ? AbnormalMoveThresholds.SevereDeviationPercent
                    : AbnormalMoveThresholds.NormalDeviationPercent,
                severe ? "，触发停牌核查" : string.Empty);
        }

        private static bool IsGood(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0000001d;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return 0d;
            }

            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }

    /// <summary>一条「异常波动公告」（进公告列表，随存档往返）。</summary>
    [Serializable]
    public sealed class AbnormalMoveRecord
    {
        /// <summary>发布时的游戏日。</summary>
        public int DayIndex;

        /// <summary>发布时的市场 revision（与 RiskActionRecord 同口径，便于排查"公告与行情不一致"）。</summary>
        public int Revision;

        public string AssetId;
        public string Symbol;

        /// <summary>等级（<see cref="AbnormalMoveLevel"/> 的整数值）。</summary>
        public int Level;

        /// <summary>方向（<see cref="AbnormalMoveDirection"/>）。</summary>
        public int Direction;

        /// <summary>触发原因代码（<see cref="AbnormalMoveReason"/>）。</summary>
        public string Reason;

        /// <summary>公告正文（中文，可直接显示）。</summary>
        public string Text;

        /// <summary>窗口相对偏离值（%）。</summary>
        public double DeviationPercent;

        /// <summary>窗口累计换手率（%）。</summary>
        public double TurnoverPercent;

        /// <summary>窗口天数。</summary>
        public int WindowDays;

        /// <summary>是否同时停牌核查。</summary>
        public bool Suspended;

        public AbnormalMoveRecord()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Reason = string.Empty;
            Text = string.Empty;
        }
    }

    /// <summary>
    /// 单个标的的异动**状态**（随存档往返：断言⑨「异动状态 / 停牌日 / 公告记录保留」）。
    /// </summary>
    [Serializable]
    public sealed class AbnormalMoveAssetStateData
    {
        public string AssetId;
        public string Symbol;

        /// <summary>当前等级（<see cref="AbnormalMoveLevel"/>）。</summary>
        public int Level;

        /// <summary>最近一次触发的方向。</summary>
        public int Direction;

        /// <summary>最近一次触发的游戏日（-1 = 从未触发）。</summary>
        public int SinceDay = -1;

        /// <summary>本次停牌核查的**停牌日**（-1 = 未停牌核查中）。</summary>
        public int HaltDay = -1;

        /// <summary>累计停牌核查次数。</summary>
        public int HaltCount;

        /// <summary>冷却截止日（含）：该日之前不再重复公告。</summary>
        public int CooldownUntilDay = -1;

        /// <summary>最近一次判定的相对偏离值（%，诊断用）。</summary>
        public double DeviationPercent;

        /// <summary>最近一次判定的累计换手率（%，诊断用）。</summary>
        public double TurnoverPercent;

        /// <summary>最近一次判定的窗口天数（3 = 一般口径 / 5 = 严重口径）。</summary>
        public int WindowDays;

        /// <summary>最近一次判定的触发原因代码（见 <see cref="AbnormalMoveReason"/>）。</summary>
        public string ReasonCode;

        /// <summary>日收盘序列采样（旧 → 新，与市场指数序列**同日对齐**）。</summary>
        public List<double> Closes;

        public AbnormalMoveAssetStateData()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Closes = new List<double>();
        }
    }

    /// <summary>
    /// 异动监管的**整块存档状态**（挂在 <see cref="ExchangeStateData"/> 上）。
    /// 旧档缺失 ⇒ null ⇒ 读档回落空状态（不需要升 schema，与 Merger / CitizenLoans 同口径）。
    /// </summary>
    [Serializable]
    public sealed class AbnormalMoveStateData
    {
        /// <summary>大盘指数**日收盘**序列（旧 → 新）。</summary>
        /// <remarks>
        /// ⚠️ 为什么必须新增这条序列：现有 <c>MarketEngine.m_IndexHistory</c> 是**每拍**采样
        /// （只留 90 个点 ≈ 一天的 1/3），拿它当"3 个游戏日的指数收盘"会算出荒谬的偏离值。
        /// 这里每游戏日前向记录 1 个点（不回溯、不造历史）：序列不足时规则**不触发**。
        /// </remarks>
        public List<double> IndexCloses;

        /// <summary>最近一次已完成结算的游戏日（-1 = 从未结算）。</summary>
        public int LastSettledDay = -1;

        /// <summary>每标的的异动状态。</summary>
        public List<AbnormalMoveAssetStateData> Assets;

        /// <summary>公告记录（旧 → 新）。</summary>
        public List<AbnormalMoveRecord> Records;

        public AbnormalMoveStateData()
        {
            IndexCloses = new List<double>();
            Assets = new List<AbnormalMoveAssetStateData>();
            Records = new List<AbnormalMoveRecord>();
        }

        public void EnsureInitialized()
        {
            if (IndexCloses == null)
            {
                IndexCloses = new List<double>();
            }

            if (Assets == null)
            {
                Assets = new List<AbnormalMoveAssetStateData>();
            }

            if (Records == null)
            {
                Records = new List<AbnormalMoveRecord>();
            }
        }

        /// <summary>取某标的的状态（不存在则创建并返回；调用方需持锁）。</summary>
        public AbnormalMoveAssetStateData EnsureAsset(string assetId, string symbol)
        {
            EnsureInitialized();
            string id = assetId ?? string.Empty;
            for (int i = 0; i < Assets.Count; i++)
            {
                AbnormalMoveAssetStateData entry = Assets[i];
                if (entry != null && string.Equals(entry.AssetId, id, StringComparison.Ordinal))
                {
                    if (!string.IsNullOrEmpty(symbol))
                    {
                        entry.Symbol = symbol;
                    }

                    if (entry.Closes == null)
                    {
                        entry.Closes = new List<double>();
                    }

                    return entry;
                }
            }

            AbnormalMoveAssetStateData fresh = new AbnormalMoveAssetStateData();
            fresh.AssetId = id;
            fresh.Symbol = symbol ?? string.Empty;
            Assets.Add(fresh);
            return fresh;
        }

        /// <summary>追加一个序列样本并截断到 <see cref="AbnormalMoveThresholds.MaxSeriesPoints"/>。</summary>
        public static void AppendSample(List<double> series, double value)
        {
            if (series == null)
            {
                return;
            }

            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0d)
            {
                return;
            }

            series.Add(value);
            while (series.Count > AbnormalMoveThresholds.MaxSeriesPoints)
            {
                series.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// **异动锁定的分桶算法**（纯函数；"以桶代主体"的唯一实现点）。
    ///
    /// 玩家裁定（最终口径）：
    ///   · **机构桶（Institution）**：严重异动 ⇒ **无论大小一律锁 10 日不得卖出**（无门槛）；
    ///   · **大户桶（Affluent）**：持仓市值 ≥ 5,000,000 才锁（门槛只对大户）；
    ///   · **散户桶（Retail）**：不受锁；复牌抛盘期间目标值额外乘 (1 − retailSelloff)；
    ///   · **玩家**：永远不经过这里（玩家的下单/平仓走 ExchangeStore）。
    ///
    /// 为什么用"粘住当前值"而不是"禁止成交"：本模组的市民持仓是**聚合量**，
    /// 没有逐人订单；把桶的目标值夹回当前值，等价于"这一桶一分钱都不卖"。
    /// ⚠️ 简化：桶是聚合体，所以"机构全部锁"= 机构桶整体不得减仓（不是逐个机构判断）。
    /// </summary>
    public static class AbnormalMoveLockRules
    {
        /// <summary>
        /// 计算三桶的**目标持仓值**（元）。
        ///
        /// 参数：
        ///   · <paramref name="aggregateTarget"/>：不锁时该标的的市民/机构聚合目标；
        ///   · <paramref name="currentRetail"/> / <paramref name="currentAffluent"/> /
        ///     <paramref name="currentInstitution"/>：当前三桶持仓（"粘住"的基准，
        ///     由调用方从分桶账本读，未初始化时退回聚合 × 权重）；
        ///   · <paramref name="affluentLocked"/>：大户桶是否锁定（调用方已判过 500 万门槛）；
        ///   · <paramref name="institutionLocked"/>：机构桶是否锁定（无门槛）；
        ///   · <paramref name="retailSelloff"/>：散户抛盘强度（0..1）。
        /// </summary>
        public static void SplitTargets(
            double aggregateTarget,
            double currentRetail,
            double currentAffluent,
            double currentInstitution,
            double retailWeight,
            double affluentWeight,
            double institutionWeight,
            bool affluentLocked,
            bool institutionLocked,
            double retailSelloff,
            out double targetRetail,
            out double targetAffluent,
            out double targetInstitution)
        {
            targetRetail = 0d;
            targetAffluent = 0d;
            targetInstitution = 0d;
            if (double.IsNaN(aggregateTarget) || double.IsInfinity(aggregateTarget) || aggregateTarget < 0d)
            {
                aggregateTarget = 0d;
            }

            double selloff = retailSelloff;
            if (double.IsNaN(selloff) || selloff < 0d)
            {
                selloff = 0d;
            }

            if (selloff > AbnormalMoveThresholds.ResumeRetailSelloffMax)
            {
                selloff = AbnormalMoveThresholds.ResumeRetailSelloffMax;
            }

            targetRetail = aggregateTarget * retailWeight * (1d - selloff);
            targetAffluent = aggregateTarget * affluentWeight;
            targetInstitution = aggregateTarget * institutionWeight;

            // 大户：锁定且持仓已达门槛 ⇒ 目标值不得低于当前值（只准持有或买）。
            if (affluentLocked && SafeValue(currentAffluent) > targetAffluent)
            {
                targetAffluent = SafeValue(currentAffluent);
            }

            // 机构：锁定即恒锁（无门槛）⇒ 目标值不得低于当前值。
            if (institutionLocked && SafeValue(currentInstitution) > targetInstitution)
            {
                targetInstitution = SafeValue(currentInstitution);
            }
        }

        /// <summary>
        /// 大户桶持仓市值是否达到锁定门槛（纯函数，便于"480 万不锁 / 520 万锁"成对断言）。
        /// **机构不适用**（机构无门槛，恒锁）。
        /// </summary>
        public static bool AffluentLockApplies(double affluentHoldingValue)
        {
            if (double.IsNaN(affluentHoldingValue) || double.IsInfinity(affluentHoldingValue))
            {
                return false;
            }

            return affluentHoldingValue >= AbnormalMoveThresholds.AffluentLockThreshold;
        }

        private static double SafeValue(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d)
            {
                return 0d;
            }

            return value;
        }
    }

    /// <summary>预告的触发类型（快照字符串）。</summary>
    public static class AbnormalMoveForecastKind
    {
        /// <summary>无法预告（数据不足）。</summary>
        public const string None = "none";

        /// <summary>距离「偏离值」阈值最近。</summary>
        public const string Deviation = "deviation";

        /// <summary>距离「换手率」阈值最近。</summary>
        public const string Turnover = "turnover";

        /// <summary>已处于异动。</summary>
        public const string Triggered = "triggered";
    }

    /// <summary>一次异动预告（纯数据）。</summary>
    [Serializable]
    public sealed class AbnormalMoveForecast
    {
        /// <summary>还需上涨多少**百分点**才会触发（&gt;0）；哨兵见 ForecastNoData / ForecastAlreadyAbnormal。</summary>
        public double PercentToUpTrigger = AbnormalMoveThresholds.ForecastNoData;

        /// <summary>还需下跌多少**百分点**才会触发（&gt;0）；哨兵同上。</summary>
        public double PercentToDownTrigger = AbnormalMoveThresholds.ForecastNoData;

        /// <summary>触发类型（见 <see cref="AbnormalMoveForecastKind"/>）。</summary>
        public string TriggerKind = AbnormalMoveForecastKind.None;

        /// <summary>是否已处于异动。</summary>
        public bool AlreadyAbnormal;

        /// <summary>当前窗口偏离值（%，诊断用）。</summary>
        public double DeviationPercent;

        /// <summary>当前窗口累计换手率（%，诊断用）。</summary>
        public double TurnoverPercent;
    }

    /// <summary>
    /// **异动预告**（纯函数）：算出"今天再涨 X% / 再跌 Y% 就触发"。
    ///
    /// 口径说明（如实）：
    ///   · 两个数字都是**价格距离**（百分点），来自「3 日一般窗口 / 5 日严重窗口」里
    ///     **最接近**触发的那一个；
    ///   · <see cref="AbnormalMoveForecast.TriggerKind"/> 表示"最接近的条件是哪一类"
    ///     （偏离值 / 换手率 / 已触发 / 无数据）——
    ///     因为换手率阈值是"成交量占股本比例"，不能换算成价格百分点，
    ///     所以触发类型是 turnover 时两个价格数字仍然是偏离值口径（**不混算**）。
    ///   · 历史不足 ⇒ 返回 -1（不编造，断言⑲）。
    /// </summary>
    public static class AbnormalMoveForecastRules
    {
        public static AbnormalMoveForecast Forecast(AbnormalMoveInput input, AbnormalMoveLevel current)
        {
            AbnormalMoveForecast forecast = new AbnormalMoveForecast();
            if (current != AbnormalMoveLevel.None)
            {
                forecast.AlreadyAbnormal = true;
                forecast.TriggerKind = AbnormalMoveForecastKind.Triggered;
                forecast.PercentToUpTrigger = AbnormalMoveThresholds.ForecastAlreadyAbnormal;
                forecast.PercentToDownTrigger = AbnormalMoveThresholds.ForecastAlreadyAbnormal;
                return forecast;
            }

            if (input == null)
            {
                return forecast;
            }

            // ---- 偏离值口径（3 日一般 / 5 日严重，取最接近的那一个）----
            bool hasAny = false;
            double up = double.MaxValue;
            double down = double.MaxValue;
            double deviationForDisplay = 0d;

            double dev3;
            if (AbnormalMoveRules.TryCumulativeRelativeDeviation(
                    input.Closes, input.IndexCloses, AbnormalMoveThresholds.NormalWindowDays, out dev3))
            {
                hasAny = true;
                deviationForDisplay = dev3;
                double up3 = AbnormalMoveThresholds.NormalDeviationPercent - dev3;
                double down3 = AbnormalMoveThresholds.NormalDeviationPercent + dev3;
                if (up3 < up) { up = up3; }
                if (down3 < down) { down = down3; }
            }

            double dev5;
            if (AbnormalMoveRules.TryCumulativeRelativeDeviation(
                    input.Closes, input.IndexCloses, AbnormalMoveThresholds.SevereWindowDays, out dev5))
            {
                hasAny = true;
                if (!AbnormalMoveRules.TryCumulativeRelativeDeviation(
                        input.Closes, input.IndexCloses, AbnormalMoveThresholds.NormalWindowDays, out dev3))
                {
                    deviationForDisplay = dev5;
                }

                double up5 = AbnormalMoveThresholds.SevereDeviationPercent - dev5;
                double down5 = AbnormalMoveThresholds.SevereDeviationPercent + dev5;
                if (up5 < up) { up = up5; }
                if (down5 < down) { down = down5; }
            }

            if (!hasAny)
            {
                // 历史不足：两个数字都保持 -1（不编造），类型保持 none。
                return forecast;
            }

            forecast.DeviationPercent = deviationForDisplay;
            forecast.PercentToUpTrigger = up < 0d ? 0d : up;
            forecast.PercentToDownTrigger = down < 0d ? 0d : down;
            forecast.TriggerKind = AbnormalMoveForecastKind.Deviation;

            // ---- 换手率口径：如果它比偏离值更"接近触发"，把类型改成 turnover ----
            double turnover = AbnormalMoveRules.CumulativeTurnoverPercent(
                input.DailyVolumes,
                AbnormalMoveThresholds.TurnoverWindowDays,
                input.FreeFloatShares,
                input.TotalShares,
                input.NewListing);
            forecast.TurnoverPercent = turnover;
            if (turnover > 0d)
            {
                double floor = AbnormalMoveRules.EffectiveTurnoverThreshold(input.MarketMedianTurnoverPercent);
                double remaining = floor - turnover;
                if (remaining < 0d)
                {
                    remaining = 0d;
                }

                // 归一化后比较"谁更接近"：偏离值用 20%，换手率用它自己的生效阈值。
                double deviationRatio = (up < down ? up : down) / AbnormalMoveThresholds.NormalDeviationPercent;
                double turnoverRatio = floor > 0.0001d ? remaining / floor : 1d;
                if (turnoverRatio < deviationRatio)
                {
                    forecast.TriggerKind = AbnormalMoveForecastKind.Turnover;
                }
            }

            return forecast;
        }

        /// <summary>
        /// 预告 → 市民**目标权重**的规避系数（1 = 不规避，越接近触发越小）。
        ///
        /// 语义（与玩家要求一一对应）：
        ///   · 再涨 X% 就触发且 X 很小 ⇒ 抑制**追涨**（不再加仓）；
        ///   · 再跌 Y% 就触发且 Y 很小 ⇒ 抑制**抛售**（不自己砸出异动）。
        /// 两者在聚合持仓上同向 ⇒ 统一表现为"目标权重下降"（临界时不加仓并小幅减仓），
        /// 净流入因此**明显低于**自由波动状态（断言⑳）。
        /// 无预告 / 离触发很远 ⇒ 恒等 1（乘法不改变任何位 ⇒ 断言⑩）。
        /// </summary>
        public static double CautionFactor(AbnormalMoveForecast forecast)
        {
            if (forecast == null || forecast.AlreadyAbnormal)
            {
                return 1d;
            }

            double up = forecast.PercentToUpTrigger;
            double down = forecast.PercentToDownTrigger;
            double nearest;
            if (up < 0d && down < 0d)
            {
                return 1d;
            }

            if (up < 0d)
            {
                nearest = down;
            }
            else if (down < 0d)
            {
                nearest = up;
            }
            else
            {
                nearest = up < down ? up : down;
            }

            if (nearest >= AbnormalMoveThresholds.ForecastNearPercent)
            {
                return 1d;
            }

            double proximity = 1d - nearest / AbnormalMoveThresholds.ForecastNearPercent;
            if (proximity < 0d) { proximity = 0d; }
            if (proximity > 1d) { proximity = 1d; }
            double factor = 1d - AbnormalMoveThresholds.ForecastCautionWeight * proximity;
            return factor < 0.0001d ? 0.0001d : factor;
        }
    }
}
