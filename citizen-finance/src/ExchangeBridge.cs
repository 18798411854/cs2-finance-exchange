using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace CitizenFinance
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

    internal static class ExchangeBridge
    {
        private static bool s_TypesResolved;
        private static Type s_StoreType;
        private static Type s_SnapshotType;
        private static Type s_AssetType;
        private static Type s_FlowType;

        public static BridgeSnapshot GetSnapshot()
        {
            ResolveTypes();
            BridgeSnapshot result = new BridgeSnapshot();
            if (s_StoreType == null || s_SnapshotType == null || s_AssetType == null)
            {
                return result;
            }

            object snapshot;
            try
            {
                snapshot = s_StoreType
                    .GetMethod("BuildSnapshot", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, null);
            }
            catch
            {
                return result;
            }

            result.CitizenParticipation = ReadDouble(snapshot, "CitizenParticipation");
            result.ActiveCitizenTraders = (int)ReadDouble(snapshot, "ActiveCitizenTraders");

            object assetsObject = ReadValue(snapshot, "Assets");
            IEnumerable assets = assetsObject as IEnumerable;
            if (assets == null)
            {
                return result;
            }

            foreach (object asset in assets)
            {
                BridgeAsset bridgeAsset = new BridgeAsset();
                bridgeAsset.Id = ReadString(asset, "Id");
                bridgeAsset.Symbol = ReadString(asset, "Symbol");
                bridgeAsset.DisplayName = ReadString(asset, "DisplayName");
                bridgeAsset.Kind = ReadString(asset, "Kind") == "Futures"
                    ? CitizenAssetKind.Futures
                    : CitizenAssetKind.Stock;
                bridgeAsset.Price = ReadDouble(asset, "Price");
                bridgeAsset.Bid = ReadDouble(asset, "Bid");
                bridgeAsset.Ask = ReadDouble(asset, "Ask");
                bridgeAsset.Multiplier = Math.Max(0.01d, ReadDouble(asset, "Multiplier"));
                bridgeAsset.MarginRate = Math.Max(0.01d, ReadDouble(asset, "MarginRate"));
                bridgeAsset.Volatility = Math.Max(0.01d, ReadDouble(asset, "Volatility"));
                result.Assets.Add(bridgeAsset);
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
            ResolveTypes();
            if (s_StoreType == null || s_FlowType == null)
            {
                return;
            }

            try
            {
                object flow = Activator.CreateInstance(s_FlowType);
                Write(flow, "ParticipationRate", participationRate);
                Write(flow, "NetFlow", netFlow);
                Write(flow, "ActiveTraders", activeTraders);
                Write(flow, "TradingVolume", tradingVolume);
                Write(flow, "AwarenessIndex", awarenessIndex);
                Write(flow, "ServiceFeesPaid", serviceFeesPaid);
                Write(flow, "CitizenHoldingsValue", citizenHoldingsValue);
                Write(flow, "Revision", revision);
                s_StoreType
                    .GetMethod("SetCitizenFlow", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { flow });
            }
            catch
            {
                // The add-on remains usable when the main market mod is not loaded yet.
            }
        }

        public static void AddCitizenServiceFee(double amount)
        {
            ResolveTypes();
            if (s_StoreType == null || amount <= 0d)
            {
                return;
            }

            try
            {
                s_StoreType
                    .GetMethod("AddServiceFeeIncome", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { amount, true });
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
        /// 主模组未加载或读取失败时回退到 0.0005（万分之五），与原硬编码行为一致。
        /// </summary>
        public static double GetCitizenFeeFraction()
        {
            ResolveTypes();
            if (s_StoreType == null)
            {
                return kDefaultCitizenFeeFraction;
            }

            try
            {
                PropertyInfo property = s_StoreType.GetProperty(
                    "CitizenFeePercent",
                    BindingFlags.Public | BindingFlags.Static);
                if (property != null)
                {
                    double percent = Convert.ToDouble(property.GetValue(null));
                    return percent < 0d ? 0d : percent / 100d;
                }
            }
            catch
            {
                // 主模组尚未完成初始化时沿用默认费率。
            }

            return kDefaultCitizenFeeFraction;
        }

        private const double kDefaultCitizenFeeFraction = 0.0005d;

        private static void ResolveTypes()
        {
            if (s_TypesResolved)
            {
                return;
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly assembly = assemblies[i];
                if (!string.Equals(assembly.GetName().Name, "FinanceExchange", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                s_StoreType = assembly.GetType("FinanceExchange.Domain.ExchangeStore", false);
                s_SnapshotType = assembly.GetType("FinanceExchange.Domain.ExchangeSnapshot", false);
                s_AssetType = assembly.GetType("FinanceExchange.Domain.AssetQuote", false);
                s_FlowType = assembly.GetType("FinanceExchange.Domain.CitizenFlowSummary", false);
                s_TypesResolved = s_StoreType != null && s_SnapshotType != null && s_AssetType != null && s_FlowType != null;
                return;
            }
        }

        private static object ReadValue(object target, string fieldName)
        {
            if (target == null)
            {
                return null;
            }

            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            return field == null ? null : field.GetValue(target);
        }

        private static double ReadDouble(object target, string fieldName)
        {
            object value = ReadValue(target, fieldName);
            if (value == null)
            {
                return 0d;
            }

            try
            {
                return Convert.ToDouble(value);
            }
            catch
            {
                return 0d;
            }
        }

        private static string ReadString(object target, string fieldName)
        {
            object value = ReadValue(target, fieldName);
            return value == null ? string.Empty : value.ToString();
        }

        private static void Write(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            if (field != null)
            {
                field.SetValue(target, Convert.ChangeType(value, field.FieldType));
            }
        }
    }
}
