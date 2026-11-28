using System;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// 本地上市公司的**市值口径（唯一事实来源）**。
    ///
    /// 事故（玩家核查）：本地上市公司在股票指数里几乎看不见 ——
    /// scale=10000 只有 0.078%、scale=1000 只有 0.0078%、scale=100 只有 0.0008%。
    ///
    /// 根因**不在指数算法**（指数已按自由流通市值加权），而在「规模 → 市值」的标定：
    /// · 内置标的的深度 ≈ 现价 × 192000（`price × 120000 × 1.6`）；
    /// · 本地公司原先取 `25 × scale`，比内置标的低 1~2 个数量级；
    /// · 而 `MarketEngine.EnsureShares` 按 `股本 = 深度 ÷ (基价 × 0.02)` 反推股本
    ///   ⇒ **市值 = 50 × 深度**；
    /// · 于是本地公司市值 = 50 × 25 × scale = 1250 × scale（scale=10000 才 1.25e7），
    ///   而 14 只内置标的自由流通市值合计 5.04e9 ⇒ 权重被压到 0.008%~0.25%。
    ///
    /// 修正：把「每单位规模对应的深度」从 25 标定到 <see cref="kDepthPerScale"/> = 800，
    /// 使三档规模的市值与内置标的同量级（新股 70% 限售 ⇒ 指数里只算 30% 自由流通）：
    ///
    ///     scale=100    ⇒ 深度 8.0e4 ⇒ 市值 4.0e6  ⇒ 自由流通 1.2e6 ⇒ 指数权重 ≈ 0.024%
    ///     scale=1000   ⇒ 深度 8.0e5 ⇒ 市值 4.0e7  ⇒ 自由流通 1.2e7 ⇒ 指数权重 ≈ 0.24%
    ///     scale=10000  ⇒ 深度 8.0e6 ⇒ 市值 4.0e8  ⇒ 自由流通 1.2e8 ⇒ 指数权重 ≈ 2.3%
    ///
    /// **K 的推导（为什么是 800）**：
    /// 玩家给的验收区间是「最小档 0.01~0.06%、中间档 0.15~0.6%、最大档 1.5~5%」。
    /// 令 K 为每单位规模的深度，则
    ///     自由流通市值 = 0.30 × 50 × K × scale = 15 × K × scale
    ///     指数权重     ≈ 自由流通市值 ÷ (5.04e9 + 本地合计)
    /// 以 scale=10000 反解最大档：
    ///     K=512  ⇒ 76.8e6  ⇒ 1.50%（区间下沿）
    ///     K=1768 ⇒ 265.2e6 ⇒ 5.00%（区间上沿）
    /// 两端的几何中点 ≈ 951；再按「整数好读 + 三档同时落区间且留余量」取 **800**
    /// （实测 0.0238% / 0.238% / 2.33%，三档都在区间内，且最大的那只离 10% 上限很远）。
    ///
    /// ⚠️ 只标定**深度**这一个口径。股本仍由 `MarketEngine.EnsureShares` 反推，
    ///    限售股 / 换手率分母 / 异动 / 龙虎榜 全部自动跟着市值走，**不另设第二套算式**。
    ///
    /// ⚠️ 本文件刻意**不依赖**主模组领域层（也不依赖 <see cref="ExtensionRules"/>），
    ///    这样它可以直接被 `tests\run-domain-tests.cmd` 编译并断言，
    ///    「口径」与「断言」永远是同一个数，不会出现两处各写 800。
    /// </summary>
    public static class ListingValuation
    {
        /// <summary>
        /// 每 1 单位规模（员工容量）对应的市场深度（名义金额）。
        /// 原口径 = 25（市值仅 1250 × scale）；现标定为 800（市值 40000 × scale）。
        /// </summary>
        public const double kDepthPerScale = 800d;

        /// <summary>深度的工程下限（与原口径一致，避免极小公司深度退化到 0）。</summary>
        public const double kMinDepth = 1000d;

        /// <summary>深度的工程上限（与原口径一致，防止畸形规模把市场冲击算成 0）。</summary>
        public const double kMaxDepth = 100000000d;

        /// <summary>
        /// 市值 = 深度 ÷ 这个系数（与 <c>MarketEngine.DepthFractionOfMarketCap</c> 的默认值 0.02 一致，
        /// 见 <c>MarketEngine.EnsureShares</c>）。仅用于文档与自检，不参与计算。
        /// </summary>
        public const double kDepthFractionOfMarketCap = 0.02d;

        /// <summary>
        /// 按规模推出市场深度 —— 上市规则的**唯一市值口径**。
        /// 纯函数（scale → 深度），可单测；负数与 NaN 一律夹到下限。
        /// </summary>
        public static double DepthFor(int scale)
        {
            double value = scale < 0d ? 0d : scale;
            double depth = value * kDepthPerScale;
            if (double.IsNaN(depth))
            {
                return kMinDepth;
            }

            if (depth < kMinDepth)
            {
                return kMinDepth;
            }

            return depth > kMaxDepth ? kMaxDepth : depth;
        }

        /// <summary>
        /// 按规模推出**市值**（= 深度 ÷ 0.02）—— 供断言与界面诊断使用，
        /// 与 `MarketEngine.EnsureShares` 的 `股本 = 深度 ÷ (基价 × 0.02)` 同口径，
        /// 因此与发行价无关（价格变化只改股本与现价，不改市值标定）。
        /// </summary>
        public static double MarketCapFor(int scale)
        {
            return DepthFor(scale) / kDepthFractionOfMarketCap;
        }
    }
}
