using System;
using System.Collections.Generic;

namespace ExchangeBuilding.Domain
{
    /// <summary>本模组的持久状态（进存档文件；建筑本身在游戏存档里，这里只存"我们改过的设置基线"）。</summary>
    [Serializable]
    public sealed class BuildingState
    {
        public string CityName;

        /// <summary>选中的模板真实 prefab 名（日志/界面用；不参与判定）。</summary>
        public string TemplateName;

        /// <summary>是否已经成功登记过 prefab（会话内）。</summary>
        public bool PrefabReady;

        // ===== 手续费基线 =====
        public bool HasFeeBase;
        public double FeeBase;
        public double FeeLastApplied;

        // ===== 授信系数基线 =====
        public bool HasCreditBase;
        public double CreditBase;
        public double CreditLastApplied;

        /// <summary>累计：我们拆除过的多余交易中心数量。</summary>
        public int ExtrasRemovedTotal;

        public BuildingState()
        {
            CityName = "New City";
            TemplateName = string.Empty;
        }

        public BuildingState Clone()
        {
            return (BuildingState)MemberwiseClone();
        }
    }

    /// <summary>界面 / 面板看到的只读视图（**所有格式化在 C# 侧做完**）。</summary>
    public sealed class BuildingSnapshot
    {
        public int revision;
        public string statusMessage;
        public string cityName;

        // ===== prefab =====
        public bool prefabReady;
        public string prefabName;
        public string templateName;
        public string templateLotText;
        public double templateHeight;

        /// <summary>派生 prefab 是否可手动放置（false ⇒ 建造菜单里找不到，这是已知故障）。</summary>
        public bool prefabPlaceable;

        /// <summary>建造菜单分类名（"去哪儿找"的那句话就用它）。</summary>
        public string menuGroupName;

        // ===== 每城一个 =====
        public int buildingCount;
        public bool hasBuilding;
        public bool menuLocked;
        public int extrasRemovedTotal;

        // ===== 等级与效果 =====
        public int exchangeLevel;
        public int buildingLevel;
        public string levelNameZh;
        public string levelNameEn;
        public double feeDiscountPercent;
        public double creditBonusPercent;

        // ===== 主模组里的真实值（只读回显）=====
        public bool bridgeReady;
        public double tradingFeePercent;
        public double feeBasePercent;
        public double bankCreditLimitFactor;
        public double creditBaseFactor;
        public string effectNoteZh;
        public string effectNoteEn;

        /// <summary>面板用来渲染"由交易中心 Lv.N 提供"的一句话。</summary>
        public string levelSourceText;

        public BuildingSnapshot()
        {
            statusMessage = string.Empty;
            cityName = string.Empty;
            prefabName = BuildingCatalog.kPrefabName;
            templateName = string.Empty;
            templateLotText = string.Empty;
            levelNameZh = string.Empty;
            levelNameEn = string.Empty;
            effectNoteZh = string.Empty;
            effectNoteEn = string.Empty;
            levelSourceText = string.Empty;
        }
    }

    /// <summary>
    /// 领域层唯一的状态容器（界面线程 ↔ 模拟线程的交界）。
    /// 所有访问都在同一把锁下；**绝不把异常抛给调用方**。
    /// </summary>
    public static class BuildingStore
    {
        private static readonly object s_Lock = new object();

        private static BuildingState s_State = new BuildingState();
        private static int s_Revision = 1;
        private static string s_StatusMessage = string.Empty;

        // ===== 运行时观测（不持久化）=====
        private static int s_BuildingCount;
        private static int s_ExchangeLevel;
        private static bool s_BridgeReady;
        private static double s_TradingFeePercent;
        private static double s_BankCreditLimitFactor;
        private static bool s_MenuLocked;
        private static string s_TemplateLotText = string.Empty;
        private static double s_TemplateHeight;
        private static bool s_PrefabPlaceable;
        private static string s_MenuGroupName = string.Empty;

        // ===== 请求队列 =====
        private static bool s_RescanRequested;

        public static int Revision
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Revision;
                }
            }
        }

        public static void Reset(string cityName)
        {
            lock (s_Lock)
            {
                s_State = new BuildingState();
                s_State.CityName = string.IsNullOrEmpty(cityName) ? "New City" : cityName;
                s_StatusMessage = string.Empty;
                s_BuildingCount = 0;
                s_ExchangeLevel = 0;
                s_MenuLocked = false;
                s_Revision += 1;
            }

            ModDiagnostics.Reset();
        }

        public static void SetCityName(string cityName)
        {
            if (string.IsNullOrEmpty(cityName))
            {
                return;
            }

            lock (s_Lock)
            {
                if (string.Equals(s_State.CityName, cityName, StringComparison.Ordinal))
                {
                    return;
                }

                s_State.CityName = cityName;
                s_Revision += 1;
            }
        }

        public static void ReportMessage(string message)
        {
            lock (s_Lock)
            {
                s_StatusMessage = message == null ? string.Empty : message;
                s_Revision += 1;
            }
        }

        public static void SetPrefabInfo(bool ready, string templateName, string templateLotText, double templateHeight)
        {
            SetPrefabInfo(ready, templateName, templateLotText, templateHeight, true, string.Empty);
        }

        public static void SetPrefabInfo(bool ready, string templateName, string templateLotText, double templateHeight,
            bool placeable, string menuGroupName)
        {
            lock (s_Lock)
            {
                bool changed = s_State.PrefabReady != ready
                    || !string.Equals(s_State.TemplateName, templateName, StringComparison.Ordinal)
                    || !string.Equals(s_TemplateLotText, templateLotText, StringComparison.Ordinal)
                    || s_PrefabPlaceable != placeable
                    || !string.Equals(s_MenuGroupName, menuGroupName, StringComparison.Ordinal);

                s_State.PrefabReady = ready;
                s_State.TemplateName = templateName == null ? string.Empty : templateName;
                s_TemplateLotText = templateLotText == null ? string.Empty : templateLotText;
                s_TemplateHeight = templateHeight;
                s_PrefabPlaceable = placeable;
                s_MenuGroupName = menuGroupName == null ? string.Empty : menuGroupName;

                if (changed)
                {
                    s_Revision += 1;
                }
            }
        }

        public static void SetRuntime(int buildingCount, int exchangeLevel, bool menuLocked, bool bridgeReady,
            double tradingFeePercent, double bankCreditLimitFactor)
        {
            lock (s_Lock)
            {
                bool changed = s_BuildingCount != buildingCount
                    || s_ExchangeLevel != exchangeLevel
                    || s_MenuLocked != menuLocked
                    || s_BridgeReady != bridgeReady
                    || !BuildingRules.NearlyEqual(s_TradingFeePercent, tradingFeePercent)
                    || !BuildingRules.NearlyEqual(s_BankCreditLimitFactor, bankCreditLimitFactor);

                s_BuildingCount = buildingCount;
                s_ExchangeLevel = exchangeLevel;
                s_MenuLocked = menuLocked;
                s_BridgeReady = bridgeReady;
                s_TradingFeePercent = tradingFeePercent;
                s_BankCreditLimitFactor = bankCreditLimitFactor;

                if (changed)
                {
                    s_Revision += 1;
                }
            }
        }

        public static void CountExtraRemoved()
        {
            lock (s_Lock)
            {
                s_State.ExtrasRemovedTotal += 1;
                s_Revision += 1;
            }
        }

        /// <summary>记录"我们写回主模组的值"，供下一次采用基线时区分"玩家改过"。</summary>
        public static void RecordAppliedFees(double baseFee, double applied)
        {
            lock (s_Lock)
            {
                if (!s_State.HasFeeBase || !BuildingRules.NearlyEqual(s_State.FeeBase, baseFee))
                {
                    s_Revision += 1;
                }

                s_State.HasFeeBase = true;
                s_State.FeeBase = baseFee;
                s_State.FeeLastApplied = applied;
            }
        }

        public static void RecordAppliedCredit(double baseFactor, double applied)
        {
            lock (s_Lock)
            {
                if (!s_State.HasCreditBase || !BuildingRules.NearlyEqual(s_State.CreditBase, baseFactor))
                {
                    s_Revision += 1;
                }

                s_State.HasCreditBase = true;
                s_State.CreditBase = baseFactor;
                s_State.CreditLastApplied = applied;
            }
        }

        public static void RequestRescan()
        {
            lock (s_Lock)
            {
                s_RescanRequested = true;
                s_Revision += 1;
            }
        }

        public static bool ConsumeRescan()
        {
            lock (s_Lock)
            {
                if (!s_RescanRequested)
                {
                    return false;
                }

                s_RescanRequested = false;
                s_Revision += 1;
                return true;
            }
        }

        // ===== 存档 =====

        public static BuildingState ExportState()
        {
            lock (s_Lock)
            {
                return s_State.Clone();
            }
        }

        public static void ImportState(BuildingState state)
        {
            lock (s_Lock)
            {
                s_State = state == null ? new BuildingState() : state.Clone();
                if (string.IsNullOrEmpty(s_State.TemplateName))
                {
                    s_State.TemplateName = string.Empty;
                }

                s_Revision += 1;
            }
        }

        /// <summary>当前基线（供游戏层决定要不要写回主模组）。</summary>
        public static void ReadBaselines(out bool hasFeeBase, out double feeBase, out double feeLastApplied,
            out bool hasCreditBase, out double creditBase, out double creditLastApplied)
        {
            lock (s_Lock)
            {
                hasFeeBase = s_State.HasFeeBase;
                feeBase = s_State.FeeBase;
                feeLastApplied = s_State.FeeLastApplied;
                hasCreditBase = s_State.HasCreditBase;
                creditBase = s_State.CreditBase;
                creditLastApplied = s_State.CreditLastApplied;
            }
        }

        public static BuildingSnapshot BuildSnapshot()
        {
            lock (s_Lock)
            {
                BuildingSnapshot snapshot = new BuildingSnapshot();
                snapshot.revision = s_Revision;
                snapshot.statusMessage = s_StatusMessage;
                snapshot.cityName = s_State.CityName;

                snapshot.prefabReady = s_State.PrefabReady;
                snapshot.prefabName = BuildingCatalog.kPrefabName;
                snapshot.templateName = s_State.TemplateName;
                snapshot.templateLotText = s_TemplateLotText;
                snapshot.templateHeight = s_TemplateHeight;
                snapshot.prefabPlaceable = s_PrefabPlaceable;
                snapshot.menuGroupName = s_MenuGroupName;

                snapshot.buildingCount = s_BuildingCount;
                snapshot.hasBuilding = s_BuildingCount > 0;
                snapshot.menuLocked = s_MenuLocked;
                snapshot.extrasRemovedTotal = s_State.ExtrasRemovedTotal;

                int level = BuildingRules.LevelFor(s_ExchangeLevel);
                // 没有建筑 ⇒ 等级视为 0（效果也必须是 0）。
                if (s_BuildingCount <= 0)
                {
                    level = 0;
                }

                LevelEffect effect = BuildingCatalog.EffectFor(level);
                snapshot.exchangeLevel = s_ExchangeLevel;
                snapshot.buildingLevel = level;
                snapshot.levelNameZh = effect.NameZh;
                snapshot.levelNameEn = effect.NameEn;
                snapshot.feeDiscountPercent = effect.FeeDiscountPercent;
                snapshot.creditBonusPercent = effect.CreditBonusPercent;

                snapshot.bridgeReady = s_BridgeReady;
                snapshot.tradingFeePercent = s_TradingFeePercent;
                snapshot.feeBasePercent = s_State.HasFeeBase ? s_State.FeeBase : s_TradingFeePercent;
                snapshot.bankCreditLimitFactor = s_BankCreditLimitFactor;
                snapshot.creditBaseFactor = s_State.HasCreditBase ? s_State.CreditBase : s_BankCreditLimitFactor;

                if (!s_State.PrefabReady)
                {
                    snapshot.effectNoteZh = s_State.PrefabReady || !string.IsNullOrEmpty(s_StatusMessage)
                        ? "交易中心 prefab 尚未登记成功，效果不生效。"
                        : "交易中心 prefab 尚未登记成功，效果不生效。";
                    snapshot.effectNoteEn = "The trading centre prefab is not registered yet; no effect.";
                }
                else if (s_BuildingCount <= 0)
                {
                    snapshot.effectNoteZh = "城里还没有交易中心：两项效果都是 0。";
                    snapshot.effectNoteEn = "No trading centre in this city: both effects are 0.";
                }
                else if (level <= 0)
                {
                    snapshot.effectNoteZh = "交易中心已建成，但交易所等级为 0：两项效果都是 0。";
                    snapshot.effectNoteEn = "The trading centre exists but the exchange level is 0: both effects are 0.";
                }
                else if (!s_BridgeReady)
                {
                    snapshot.effectNoteZh = "主模组（天际线金融交易所）未连接：效果无法下发。";
                    snapshot.effectNoteEn = "The main mod is not connected, so the effects cannot be applied.";
                }
                else if (legacyZeroBase())
                {
                    snapshot.effectNoteZh = "主模组的交易手续费率为 0，折扣暂时看不出差别（改动会在你设了费率后生效）。";
                    snapshot.effectNoteEn = "The main mod's trading fee is 0, so the discount has no visible effect yet.";
                }
                else
                {
                    snapshot.effectNoteZh = string.Empty;
                    snapshot.effectNoteEn = string.Empty;
                }

                snapshot.levelSourceText = level <= 0
                    ? string.Empty
                    : "由交易中心 Lv." + level + " 提供：手续费折扣 " + snapshot.feeDiscountPercent.ToString("0.##")
                        + "%，市银行授信 +" + snapshot.creditBonusPercent.ToString("0.##") + "%";

                return snapshot;
            }
        }

        private static bool legacyZeroBase()
        {
            return s_State.HasFeeBase && s_State.FeeBase <= 0.000001d;
        }
    }
}
