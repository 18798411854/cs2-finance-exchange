namespace FinanceExchange.Domain
{
    /// <summary>
    /// 「熔断中」的**展示口径**（唯一事实来源，纯函数，可单测）。
    ///
    /// 背景（数据接入审计 0.5.5 §5-R1）：模组里有两套**互不相通**的熔断，而且两套都真的会拦交易：
    ///   * 主模组：`ExchangeStore.SetMarketHalted`（`s_MarketHalted`），拦所有下单，
    ///     以快照 `marketHalted` / `haltReason` 下发；
    ///   * 附加模组：`RegulationEngine` 的指数跌幅熔断（监管视图 `circuitBroken`）。
    /// 如果面板只读其中一套，就会出现"主模组已经熔断、面板显示正常"的自相矛盾
    /// （玩家只能在下单时吃到一句英文拒单串）。
    ///
    /// 因此口径只有一条：**任一为真 ⇒ 面板必须显示"熔断中"并给出原因来源；两者都假 ⇒ 不显示。**
    /// 显示层（附加模组面板）在 C# 侧用本函数算出 `haltActive` 再下发，界面只负责渲染，
    /// 这样"任一为真"这条口径可以被单测逐格钉死（`TestMarketHaltDisplayRules`）。
    /// </summary>
    public static class MarketHaltRules
    {
        /// <summary>
        /// 面板是否需要显示"熔断中"。
        /// 主模组熔断（会拦所有下单）与监管熔断（指数跌幅）**任一为真**即为真。
        /// </summary>
        /// <param name="mainMarketHalted">主模组 `ExchangeStore.IsMarketHalted`。</param>
        /// <param name="regulatorBroken">附加模组 `RegulationEngine` 的 `CircuitBroken`。</param>
        public static bool IsHaltedForDisplay(bool mainMarketHalted, bool regulatorBroken)
        {
            return mainMarketHalted || regulatorBroken;
        }
    }
}
