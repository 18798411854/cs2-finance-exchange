using System;
using System.Collections.Generic;

namespace FinanceExchange.CitizenFinance
{
    internal sealed class BridgeAsset
    {
        public string Id;
        public string Symbol;
        public string DisplayName;
        public CitizenAssetKind Kind;
        public double Price;
        public double Bid;
        public double Ask;
        public double Multiplier;
        public double MarginRate;
        public double Volatility;
    }

    internal sealed class BridgeSnapshot
    {
        public double CitizenParticipation;
        public int ActiveCitizenTraders;
        public List<BridgeAsset> Assets = new List<BridgeAsset>();
    }

    /// <summary>
    /// 与主模组 FinanceExchange 的桥接。
    ///
    /// 历史：本模组原本是独立模组，要靠反射去找主模组的 `ExchangeStore`，
    /// 以便「主模组没装也能自己跑」（找不到就把快照当空）。
    /// 合并进同一程序集之后（`src\CitizenFinance\` 现在由 FinanceExchange.Mod.csproj 一起编译），
    /// 类型在编译期即可绑定，反射唯一的理由消失了：
    /// 运行期类型解析、按名字找成员、按名字读写字段、各类 `s_*Type` 缓存全部删除，
    /// 改为直调 `FinanceExchange.Domain.*`。
    ///
    /// 对外契约零变更：BridgeAsset / BridgeSnapshot 字段、
    /// GetSnapshot / SetCitizenFlow / AddCitizenServiceFee / GetCitizenFeeFraction 的签名与返回类型全部保留。
    /// 仍然保留防御：所有跨模块调用都吞掉异常，绝不把异常抛进游戏循环。
    /// </summary>
    internal static class ExchangeBridge
    {
        public static BridgeSnapshot GetSnapshot()
        {
            BridgeSnapshot result = new BridgeSnapshot();

            // Contract 26 v1.0 (merge P2c): same assembly now -- direct call, no reflection.
            // FinanceExchange.Domain.ExchangeStore.BuildSnapshot() => ExchangeSnapshot
            //   .CitizenParticipation : double / .ActiveCitizenTraders : int / .Assets : List<AssetQuote>
            try
            {
                FinanceExchange.Domain.ExchangeSnapshot snapshot =
                    FinanceExchange.Domain.ExchangeStore.BuildSnapshot();
                if (snapshot == null)
                {
                    return result;
                }

                result.CitizenParticipation = snapshot.CitizenParticipation;
                result.ActiveCitizenTraders = snapshot.ActiveCitizenTraders;

                List<FinanceExchange.Domain.AssetQuote> assets = snapshot.Assets;
                if (assets == null)
                {
                    return result;
                }

                for (int i = 0; i < assets.Count; i++)
                {
                    FinanceExchange.Domain.AssetQuote asset = assets[i];
                    if (asset == null)
                    {
                        continue;
                    }

                    BridgeAsset bridgeAsset = new BridgeAsset();
                    bridgeAsset.Id = asset.Id == null ? string.Empty : asset.Id;
                    bridgeAsset.Symbol = asset.Symbol == null ? string.Empty : asset.Symbol;
                    bridgeAsset.DisplayName = asset.DisplayName == null ? string.Empty : asset.DisplayName;
                    bridgeAsset.Kind = asset.Kind == FinanceExchange.Domain.AssetKind.Futures
                        ? CitizenAssetKind.Futures
                        : CitizenAssetKind.Stock;
                    bridgeAsset.Price = asset.Price;
                    bridgeAsset.Bid = asset.Bid;
                    bridgeAsset.Ask = asset.Ask;
                    bridgeAsset.Multiplier = Math.Max(0.01d, asset.Multiplier);
                    bridgeAsset.MarginRate = Math.Max(0.01d, asset.MarginRate);
                    bridgeAsset.Volatility = Math.Max(0.01d, asset.Volatility);
                    result.Assets.Add(bridgeAsset);
                }
            }
            catch
            {
                // 主模组数据不可用时返回当前已填好的部分，绝不把异常抛进游戏循环。
            }

            return result;
        }

        public static void SetCitizenFlow(
            double participationRate,
            double netFlow,
            int activeTraders,
            double tradingVolume,
            double awarenessIndex,
            double serviceFeesPaid,
            double citizenHoldingsValue,
            int revision)
        {
            // Contract 25 v1.0 (merge P1b): same assembly now, so call directly -- no reflection.
            FinanceExchange.Domain.CitizenFlowSummary flow = new FinanceExchange.Domain.CitizenFlowSummary();
            flow.ParticipationRate = participationRate;
            flow.NetFlow = netFlow;
            flow.ActiveTraders = activeTraders;
            flow.TradingVolume = tradingVolume;
            flow.AwarenessIndex = awarenessIndex;
            flow.ServiceFeesPaid = serviceFeesPaid;
            flow.CitizenHoldingsValue = citizenHoldingsValue;
            flow.Revision = revision;
            FinanceExchange.Domain.ExchangeStore.SetCitizenFlow(flow);
        }

        public static void AddCitizenServiceFee(double amount)
        {
            if (amount <= 0d)
            {
                return;
            }

            // Contract 26 v1.0 (merge P2c): direct call.
            // FinanceExchange.Domain.ExchangeStore.AddServiceFeeIncome(double amount, bool citizenFee)
            try
            {
                FinanceExchange.Domain.ExchangeStore.AddServiceFeeIncome(amount, true);
            }
            catch
            {
                // The player still receives the currency even if the main ledger
                // is not available during the current frame.
            }
        }

        /// <summary>
        /// 读主模组设置里的市民交易手续费率，返回**小数比例**（例如 0.0005 表示万分之五）。
        /// 主模组以百分数存放（0.05 表示 0.05%），这里除以 100 后返回。
        /// 读取失败时回退到 0.0005（万分之五），与原硬编码行为一致。
        /// </summary>
        public static double GetCitizenFeeFraction()
        {
            // Contract 26 v1.0 (merge P2c): direct call.
            // FinanceExchange.Domain.ExchangeStore.CitizenFeePercent : double（百分数）
            try
            {
                double percent = FinanceExchange.Domain.ExchangeStore.CitizenFeePercent;
                return percent < 0d ? 0d : percent / 100d;
            }
            catch
            {
                // 主模组尚未完成初始化时沿用默认费率。
                return kDefaultCitizenFeeFraction;
            }
        }

        private const double kDefaultCitizenFeeFraction = 0.0005d;
    }
}
