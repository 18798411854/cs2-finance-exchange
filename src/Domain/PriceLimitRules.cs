using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **涨跌幅规则的唯一事实来源**（含「期货恒 ±30%」）。
    ///
    /// 口径（玩家裁定，不许各算各的）：
    /// <code>
    /// ① 自由市场模式 / 监管把全市场幅度下发为 0   ⇒ 0（= 不限制；期货同样适用）
    /// ② 期货（Kind == Futures）                   ⇒ 恒 ±30%（绝对幅度，不乘任何下发值）
    /// ③ 股票 · 新股上市初期前 5 日 / 退市整理期前 N 日 ⇒ 0（NoPriceLimit，唯一无限制标记）
    /// ④ 股票 · ST / *ST ⇒ 0.5 倍、科创创业板 ⇒ 2 倍、主板 ⇒ 1 倍（× 下发的默认幅度）
    /// </code>
    ///
    /// ⚠️ 为什么期货在**读取端**裁决，而不是在 ST / 板块 / 上市那几条写入口里各加一个 if：
    /// * ST（±5%）、板块倍率（10% / 20%）、新股上市初期（无限制）都是**股票的**制度，
    ///   期货一条都不适用 —— 玩家要求"期货涨跌幅恒为 ±30%，连 ST 都改不动它"；
    /// * 写入口共有三处（`ExchangeStore.SyncRiskPriceLimit` / `ExchangeStore.SetAssetPriceLimitRatio` /
    ///   `MarketEngine.SetBoardLimitRatio`），在读取端收口一次，就**不可能**漏掉任何一处；
    /// * 期货的 30% 是**绝对幅度**，不乘全市场默认值（默认值只用于缩放股票的各板块限制），
    ///   否则监管把默认值改成 20% 就会把期货变成 60%（那不是"恒 ±30%"）。
    ///
    /// ⚠️ 自由市场模式**优先于**期货 30%：关闭交易时段限制 ⇒ `ExchangeStore.ActivePriceLimit`
    /// 下发 0 ⇒ 本方法第一步就返回 0。这与现货共用同一条"**0 = 不限制**"的既有口径，
    /// **不新造第二套无限价机制**（`NoPriceLimit` 仍然是股票那套的唯一标记）；
    /// 恢复交易时段后 30% 立刻回来（30% 是常量，不依赖任何下发值）。
    ///
    /// ⚠️ 期货仍然受**熔断 / 停牌 / 夜盘时段**约束：这三条是下单闸门与撮合层的规则，
    /// 与涨跌幅（本文件只决定"板在哪"）互不影响。
    /// </summary>
    public static class PriceLimitRules
    {
        /// <summary>
        /// 期货涨跌幅（%）：**恒 ±30%**（唯一事实来源；快照 `priceLimitPercent` / 涨停跌停价 /
        /// 引擎夹价 / 下单闸门全部读它，不许在别处再写一个 30）。
        /// </summary>
        public const double kFuturesLimitPercent = 30d;

        /// <summary>
        /// 期货涨跌幅（比例口径 0.30），与 <see cref="MarketAsset.EffectivePriceLimit"/> 同单位。
        /// 由 <see cref="kFuturesLimitPercent"/> 派生 ⇒ 改一处即可。
        /// </summary>
        public const double kFuturesLimitRatio = kFuturesLimitPercent / 100d;

        /// <summary>该标的是否为期货（`Kind == AssetKind.Futures`）。</summary>
        public static bool IsFutures(MarketAsset asset)
        {
            return asset != null && asset.Kind == AssetKind.Futures;
        }

        /// <summary>
        /// 按优先级裁决**生效涨跌停幅度**（比例；**&lt;= 0 表示不限制**）。
        /// 这是 <see cref="MarketAsset.EffectivePriceLimit"/> 的唯一实现，全市场只此一处。
        ///
        /// 参数由调用方（<see cref="MarketAsset"/>）传入，本方法**不读**任何全局状态，
        /// 因此是纯函数：期货分支与 ST / 板块 / 上市日完全解耦。
        /// </summary>
        public static double Resolve(
            AssetKind kind,
            bool noPriceLimit,
            double priceLimitRatio,
            double marketDefaultLimit)
        {
            // ① 自由市场模式（`ActivePriceLimit == 0`）/ 监管显式下发 0 ⇒ 全市场无限制。
            //    **必须放在期货分支之前**：这是"自由市场 > 期货 30%"的唯一实现处。
            if (marketDefaultLimit <= 0d)
            {
                return 0d;
            }

            // ② 期货：恒 ±30%。刻意**不看** noPriceLimit（新股初期 / 整理期）与
            //    priceLimitRatio（ST 的 0.5 / 成长板的 2.0）—— 期货没有这些制度。
            if (kind == AssetKind.Futures)
            {
                return kFuturesLimitRatio;
            }

            // ③ 股票：显式无限制标记（新股上市前 5 个游戏日 / 退市整理期前 N 日）。
            //    不去改 PriceLimitRatio —— 倍率 0 会被下面当成"缺字段退回 1"。
            if (noPriceLimit)
            {
                return 0d;
            }

            // ④ 股票：下发的默认幅度 × 板块 / ST 倍率（倍率 <= 0 视为"缺字段"，退回 1）。
            double ratio = priceLimitRatio > 0d ? priceLimitRatio : 1d;
            return marketDefaultLimit * ratio;
        }

        /// <summary>
        /// 该标的**是否处于"无涨跌幅限制"**（幅度 &lt;= 0）：自由市场 / 期货以外读到 0 时成立。
        /// 仅用于诊断与断言（界面判定仍然只读快照的 `priceLimitPercent`）。
        /// </summary>
        public static bool IsUnlimited(MarketAsset asset, double marketDefaultLimit)
        {
            if (asset == null)
            {
                return true;
            }

            return Resolve(asset.Kind, asset.NoPriceLimit, asset.PriceLimitRatio, marketDefaultLimit) <= 0d;
        }
    }
}
