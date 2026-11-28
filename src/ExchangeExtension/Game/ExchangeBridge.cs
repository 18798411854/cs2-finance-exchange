using FinanceExchange.ExchangeExtension.Domain;
using System;
using System.Collections.Generic;

// 别名而不是 `using FinanceExchange.Domain;`：
// 两个命名空间都有 `ModDiagnostics`，直接 using 会让本文件的每一个
// ModDiagnostics.InfoThrottled(...) 变成歧义引用（编译错误）。
using FxDomain = FinanceExchange.Domain;

namespace FinanceExchange.ExchangeExtension
{
    /// <summary>
    /// 与主模组 FinanceExchange 的桥接（契约 §1 + §6）。
    ///
    /// 历史：ExchangeExtension 原本是独立模组，要靠反射去找主模组，
    /// 以便「主模组没装也能自己跑」（找不到就安全降级、界面显示"未连接"）。
    /// 合并成同一个程序集之后，全部改为编译期直调：
    ///   * 契约 §1 的 13 个方法/属性（P3c-1，契约 26 v1.0）；
    ///   * 快照的 17 个顶层字段 + <c>AssetQuote</c> 的 8 个字段（P3c-2）。
    /// 字段名已逐个在 `src\Domain\Models.cs` 核对，两处与早期清单不同（以 Models.cs 为准）：
    ///   * 熔断态：快照上是 <c>MarketHalted</c>（Models.cs:1066），**不是** <c>IsMarketHalted</c>；
    ///   * 指数：快照上是 <c>MarketIndex.Value</c> / <c>MarketIndex.ChangePercent</c>
    ///     （Models.cs:1144/1150），**不是**顶层 <c>IndexValue</c> / <c>IndexChangePercent</c>。
    ///
    /// **本文件现在零反射**（P3c-3）：通用通道 InvokeBool / InvokeVoid 与 Resolve 空壳已删除，
    /// `using System.Reflection;` 也已移除。
    ///
    /// 全项目 `src\` 里唯一剩下的反射在 `LocalizationResolver.cs`，它反射的是**游戏本体**的
    /// `Game.UI.NameSystem.Name`（三个 private 字段 m_NameType / m_NameID / m_NameArgs），
    /// 不是跨模组桥接，属于正当用途。
    ///
    /// 所有调用仍然捕获异常并安全降级，**绝不把异常抛进游戏循环**。
    /// </summary>
    internal static class ExchangeBridge
    {
        /// <summary>
        /// 主模组是否已就绪。
        /// 合并后快照与方法都是编译期直调 ⇒ 恒为可用；保留成员是为了冻结对外契约。
        /// </summary>
        public static bool IsReady
        {
            get { return true; }
        }

        /// <summary>契约 §1 的 7 个方法里可用的有几个（诊断用）。</summary>
        public static int ReadyMethodCount()
        {
            int count = 0;
            if (Supports("SuspendAsset")) { count += 1; }
            if (Supports("ResumeAsset")) { count += 1; }
            if (Supports("SetMarketHalted")) { count += 1; }
            if (Supports("SetPriceLimitPercent")) { count += 1; }
            if (Supports("SetRegulatorStampDutyPercent")) { count += 1; }
            if (Supports("SetRegulatorLeverageCap")) { count += 1; }
            if (Supports("RegisterListedCompany")) { count += 1; }
            return count;
        }

        /// <summary>
        /// 读取主模组的大盘指数。读取失败时返回 false，
        /// 调用方应据此显示"未连接"而不是把 0 当成真实数据。
        /// </summary>
        public static bool TryReadMarketIndex(out double value, out double changePercent)
        {
            value = 0d;
            changePercent = 0d;

            FxDomain.ExchangeSnapshot snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            try
            {
                // Contract 26 v1.0 (merge P3c-2): 强类型直读。
                // snapshot.MarketIndex : MarketIndexView（Models.cs:882）
                //   .Value : double（:1144） / .ChangePercent : double（:1150）
                FxDomain.MarketIndexView index = snapshot.MarketIndex;
                if (index == null)
                {
                    return false;
                }

                value = index.Value;
                changePercent = index.ChangePercent;
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: market index read failed: " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 契约 §6：一次性读取通胀所需的全部量。
        /// 三个流入来源逐字对应主模组字段。全部强类型直读（P3c-2）。
        /// </summary>
        public static bool TryReadRegulatorData(out RegulatorData data)
        {
            data = new RegulatorData();

            FxDomain.ExchangeSnapshot snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            try
            {
                // 行情盈亏累计（流入①）——**累计已实现盈亏，可能为负**。
                // snapshot.Account : ExchangeAccount（Models.cs:866）→ .RealizedPnl（:579）
                FxDomain.ExchangeAccount account = snapshot.Account;
                if (account != null)
                {
                    data.RealizedPnl = account.RealizedPnl;
                }

                // 税率加成累计（流入②）。
                // snapshot.Exchange : ExchangeProgressView（Models.cs:878）→ .TotalTaxBonus（:619）
                FxDomain.ExchangeProgressView exchange = snapshot.Exchange;
                if (exchange != null)
                {
                    data.TaxBonus = exchange.TotalTaxBonus;
                }

                // 市民服务费累计（流入③，顶层 double，Models.cs:865）。
                data.ServiceFees = snapshot.CitizenServiceFees;

                // 监管税收累计（回笼，Models.cs:886）。
                data.CollectedTotal = snapshot.RegulatorCollectedTotal;

                // 已上市本地公司数（Models.cs:888）。
                data.ListedCompanyCount = snapshot.ListedCompanyCount;

                // 契约 §八：交易时段状态（Models.cs:1043/1046/1049/1061/1064）。
                data.TradingSessionState = snapshot.TradingSessionState;
                data.TradingSessionLabel = snapshot.TradingSessionLabel;
                data.TradingSessionNextOpen = snapshot.TradingSessionNextOpen;
                data.TradingSessionEnabled = snapshot.TradingSessionEnabled;
                data.CloseOnWeekends = snapshot.CloseOnWeekends;

                data.Ready = true;
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: regulator data read failed: " + exception.Message);
                data = new RegulatorData();
                return false;
            }
        }

        /// <summary>
        /// 契约 §八 v1.1：调用主模组的「一键切换交易时段」写入口。
        ///
        /// **唯一事实来源仍是主模组的 `Setting.Current.EnableTradingHours`** ——
        /// 主模组内部负责写设置 + `ApplyAndSave()` 持久化 + 立即推进闸门，
        /// 子项目只负责"按一下"。
        /// </summary>
        public static bool TrySetTradingHoursEnabled(bool enabled)
        {
            // Contract 26 v1.0 (merge P3c-1): direct call.
            // FinanceExchange.Domain.ExchangeStore.SetTradingHoursEnabled(bool enabled) => bool
            try
            {
                return FxDomain.ExchangeStore.SetTradingHoursEnabled(enabled);
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled(
                    "Bridge: setTradingHoursEnabled failed: " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 契约 §1（v1.2）：读取主模组的**爆仓聚合统计**。
        ///
        /// ⚠️ 这是**全市场聚合量**（累计次数 / 累计亏损 / 最近爆仓日），
        /// **没有逐市民记录**；"由谁承担后果"由子项目的代理模型决定（见 DebtDeathRules）。
        /// </summary>
        public static bool TryReadLiquidationStats(out LiquidationStats stats)
        {
            stats = new LiquidationStats();

            // Contract 26 v1.0 (merge P3c-1): direct calls.
            // LiquidationCount : int (ExchangeStore.cs:1509)
            // LiquidationLoss  : double (ExchangeStore.cs:1521)
            // LastLiquidationDay : int (ExchangeStore.cs:1533)
            try
            {
                stats.Count = FxDomain.ExchangeStore.LiquidationCount;
                stats.Loss = FxDomain.ExchangeStore.LiquidationLoss;
                stats.LastDay = FxDomain.ExchangeStore.LastLiquidationDay;
                stats.Ready = true;
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: liquidation stats read failed: " + exception.Message);
                stats = new LiquidationStats();
                return false;
            }
        }

        /// <summary>爆仓聚合统计（契约 §1 v1.2）。</summary>
        public struct LiquidationStats
        {
            /// <summary>累计爆仓（强制平仓）次数。</summary>
            public int Count;

            /// <summary>累计爆仓已实现亏损（正数）。</summary>
            public double Loss;

            /// <summary>最近一次爆仓的游戏日；从未爆仓为 -1。</summary>
            public int LastDay;

            /// <summary>是否成功读到（false 表示读取失败）。</summary>
            public bool Ready;
        }

        /// <summary>
        /// 契约 §6：把已上市公司的现价从主模组行情里回填（P3c-2：强类型直读）。
        /// </summary>
        public static void RefreshListedQuotes()
        {
            FxDomain.ExchangeSnapshot snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return;
            }

            try
            {
                // snapshot.Assets : List<AssetQuote>（Models.cs:867）
                List<FxDomain.AssetQuote> assets = snapshot.Assets;
                if (assets == null)
                {
                    return;
                }

                for (int i = 0; i < assets.Count; i++)
                {
                    FxDomain.AssetQuote quote = assets[i];
                    if (quote == null)
                    {
                        continue;
                    }

                    // 只认本地上市公司（AssetQuote.IsLocalListing，Models.cs:691）。
                    if (!quote.IsLocalListing)
                    {
                        continue;
                    }

                    // ⚠️ 必须用 **ListedCompanyId**（公司 id，形如 COMP000123），
                    // 不能用 AssetQuote.Id（标的 id，形如 LC_COMP000123）：
                    // 本地标的的 Id = "LC_" + companyId（MarketEngine.BuildListedAssetId），
                    // 而 ListingSystem.FindListed 是按 companyId 比对的 ⇒ 用 Id 永远查不到，
                    // 面板上的「现价」就永远停在发行价。这是本次修复的根因。
                    string companyId = quote.ListedCompanyId;
                    if (string.IsNullOrEmpty(companyId))
                    {
                        continue;
                    }

                    ExtensionStore.UpdateListedQuote(companyId, quote.Price, true);
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: quote refresh failed: " + exception.Message);
            }
        }

        /// <summary>查某标的当前是否已被主模组标记为停牌（P3c-2：强类型直读）。</summary>
        public static bool TryReadAssetState(string assetId, out string symbol, out bool suspended, out string reason)
        {
            symbol = string.Empty;
            suspended = false;
            reason = string.Empty;

            FxDomain.ExchangeSnapshot snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            try
            {
                List<FxDomain.AssetQuote> assets = snapshot.Assets;
                if (assets == null)
                {
                    return false;
                }

                for (int i = 0; i < assets.Count; i++)
                {
                    FxDomain.AssetQuote quote = assets[i];
                    if (quote == null)
                    {
                        continue;
                    }

                    if (!string.Equals(quote.Id, assetId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    symbol = quote.Symbol == null ? string.Empty : quote.Symbol;   // :636
                    suspended = quote.Suspended;                                   // :681
                    return true;
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: asset lookup failed: " + exception.Message);
            }

            return false;
        }

        /// <summary>取某标的的代码；取不到时回退成 assetId（界面仍可读）。</summary>
        public static string TryReadSymbol(string assetId)
        {
            string symbol;
            bool suspended;
            string reason;
            if (TryReadAssetState(assetId, out symbol, out suspended, out reason) && !string.IsNullOrEmpty(symbol))
            {
                return symbol;
            }

            return assetId;
        }

        /// <summary>
        /// 读取金融法规嫌疑度模型所需的**市场侧强度代理**（契约 §1 第 3 条，P3c-2：强类型直读）：
        /// <list type="bullet">
        /// <item><description>成交量 = 所有标的 <c>AssetQuote.Volume</c> 之和（Models.cs:645）</description></item>
        /// <item><description>波动 = 所有标的 <c>AssetQuote.Volatility</c> 的均值（:647）</description></item>
        /// <item><description>市民持仓集中度 = 最高的单一标的 <c>CitizenSharePercent</c> / 100（:705）
        /// （该字段是"占全部市民持仓市值的百分比"，最高值越大说明持仓越集中）</description></item>
        /// </list>
        ///
        /// 读取失败时返回 false 并保持全 0 —— 安全降级，
        /// 此时嫌疑度只由家庭财产与教育程度决定，**不会**凭空放大。
        /// </summary>
        public static bool TryReadLawMarketSignals(out LawMarketSignals signals)
        {
            signals = new LawMarketSignals();

            FxDomain.ExchangeSnapshot snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            try
            {
                List<FxDomain.AssetQuote> assets = snapshot.Assets;
                if (assets == null)
                {
                    return false;
                }

                double volumeTotal = 0d;
                double volatilityTotal = 0d;
                double maxSharePercent = 0d;
                int counted = 0;

                for (int i = 0; i < assets.Count; i++)
                {
                    FxDomain.AssetQuote quote = assets[i];
                    if (quote == null)
                    {
                        continue;
                    }

                    counted += 1;
                    volumeTotal += quote.Volume;
                    volatilityTotal += quote.Volatility;

                    double sharePercent = quote.CitizenSharePercent;
                    if (sharePercent > maxSharePercent)
                    {
                        maxSharePercent = sharePercent;
                    }

                    // 标的数量有限（几十个），这里只是兜底防止异常膨胀。
                    if (counted >= 512)
                    {
                        break;
                    }
                }

                signals.Volume = volumeTotal <= 0d ? 0d : volumeTotal;
                signals.Volatility = counted <= 0 ? 0d : volatilityTotal / counted;
                signals.Concentration = maxSharePercent <= 0d ? 0d : maxSharePercent / 100d;
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: law market signals read failed: " + exception.Message);
                signals = new LawMarketSignals();
                return false;
            }
        }

        // =====================================================================
        // 契约 §1：写入主模组（Contract 26 v1.0 / merge P3c-1：全部直调）
        // =====================================================================

        /// <summary>停牌。失败时通过 error 返回原因。</summary>
        public static bool TrySuspendAsset(string assetId, out string error)
        {
            error = string.Empty;

            // FinanceExchange.Domain.ExchangeStore.SuspendAsset(string assetId, string reason) => bool
            try
            {
                bool ok = FxDomain.ExchangeStore.SuspendAsset(assetId, "监管决定");
                if (!ok)
                {
                    error = "主模组返回 false（可能状态已一致）";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "SuspendAsset 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>复牌。</summary>
        public static bool TryResumeAsset(string assetId, out string error)
        {
            error = string.Empty;

            // FinanceExchange.Domain.ExchangeStore.ResumeAsset(string assetId) => bool
            try
            {
                bool ok = FxDomain.ExchangeStore.ResumeAsset(assetId);
                if (!ok)
                {
                    error = "主模组返回 false（可能状态已一致）";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "ResumeAsset 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 熔断执行（契约 §1 v1.1）：<c>SetMarketHalted(bool halted, string reason)</c>。
        ///
        /// **判定仍然由子项目负责**，主模组只是执行方；这里只负责把决策下发。
        /// 失败（调用抛异常）时返回 false，但**不清空本地的熔断状态**。
        /// </summary>
        public static bool TrySetMarketHalted(bool halted, string reason, out string error)
        {
            error = string.Empty;

            // FinanceExchange.Domain.ExchangeStore.SetMarketHalted(bool halted, string reason) => void
            try
            {
                FxDomain.ExchangeStore.SetMarketHalted(
                    halted,
                    halted ? (string.IsNullOrEmpty(reason) ? "大盘跌幅触发熔断" : reason) : string.Empty);
                return true;
            }
            catch (Exception exception)
            {
                error = "SetMarketHalted 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 只读回读主模组的熔断状态（契约 §1 的 <c>IsMarketHalted</c> 属性）。
        /// 仅用于**诊断/对账**。
        /// 取不到时返回 false，并置 <paramref name="available"/> = false，
        /// 调用方据此区分"未连接"与"确实未熔断"。
        /// </summary>
        public static bool TryReadMarketHalted(out bool available)
        {
            available = false;

            // FinanceExchange.Domain.ExchangeStore.IsMarketHalted => bool（只读属性，ExchangeStore.cs:1326）
            try
            {
                available = true;
                return FxDomain.ExchangeStore.IsMarketHalted;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: IsMarketHalted read failed: " + RootMessage(exception));
            }

            // 兜底：属性直调异常时退回快照同名字段。
            // ⚠️ 快照上的真实字段名是 **MarketHalted**（Models.cs:1066），旧反射找的是
            // "IsMarketHalted" ⇒ 永远取不到，兜底实际从未生效过；P3c-2 顺手修正。
            FxDomain.ExchangeSnapshot snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            available = true;
            return snapshot.MarketHalted;
        }

        /// <summary>
        /// 只读回读主模组的熔断状态**与原因**（契约 §5-R1：两套熔断必须互通）。
        ///
        /// 与 <see cref="TryReadMarketHalted"/> 的区别：这里同时给出 `MarketHaltReason`，
        /// 因为面板要显示"熔断中（主模组：&lt;原因&gt;）"，只给布尔无法解释原因来源。
        /// **只读**：绝不回写、绝不改变主模组或本子项目的判定权。
        /// 取不到时返回 false（调用方沿用上一次已知值，不假报"未熔断"）。
        /// </summary>
        public static bool TryReadMarketHalt(out bool halted, out string reason)
        {
            halted = false;
            reason = string.Empty;

            // FinanceExchange.Domain.ExchangeStore.IsMarketHalted / MarketHaltReason（只读属性）
            try
            {
                halted = FxDomain.ExchangeStore.IsMarketHalted;
                reason = halted
                    ? (FxDomain.ExchangeStore.MarketHaltReason ?? string.Empty)
                    : string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: market halt read failed: " + RootMessage(exception));
                return false;
            }
        }

        /// <summary>
        /// 契约 §1 的 <c>RegisterListedCompany</c>。
        ///
        /// 直调后 <c>out string error</c> 由编译器传递，不再需要"从 args[7] 读回"。
        /// </summary>
        public static bool TryRegisterListedCompany(string companyId, out string error)
        {
            error = string.Empty;

            CompanyCandidate candidate = FindCandidate(companyId);
            if (candidate == null)
            {
                error = "本地没有该公司的登记信息";
                return false;
            }

            // Contract 26 v1.0 (merge P3c-1): 8 参版本（ExchangeStore.cs:1564），最后一个参数是 out string。
            try
            {
                string registerError;
                // **带实体绑定**的入口（8 参签名是冻结契约，只能新增不能改）：
                // 把扫描时拿到的 Entity(Index, Version) 一起交给主模组，
                // 上市公司从此"指向游戏里真实存在的那一家"，而不是只有一个字符串 id。
                bool ok = FxDomain.ExchangeStore.RegisterListedCompanyBound(
                    companyId,
                    candidate.SuggestedSymbol,
                    // 中英文名：CS2 的公司品牌名只有一个显示串（本地化后即当前语言），
                    // 因此这里两栏传同一个名字，主模组按语言取用时都能显示。
                    candidate.Name,
                    candidate.Name,
                    candidate.SuggestedPrice,
                    candidate.SuggestedDepth,
                    candidate.SuggestedVolatility,
                    candidate.EntityIndex,
                    candidate.EntityVersion,
                    candidate.Sector,
                    out registerError);

                if (!string.IsNullOrEmpty(registerError))
                {
                    error = registerError;
                }

                if (!ok && string.IsNullOrEmpty(error))
                {
                    error = "主模组拒绝了上市注册（可能已存在同 id 标的）";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "RegisterListedCompany 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        // ===== 游戏公司实体绑定（玩家核查项追加；只增不改既有成员）=====
        //
        // 这些方法都只是**薄转发**：判定（版本是否变了、连续几天算消失、名字该不该被覆盖）
        // 全部在主模组 ExchangeStore / ListedCompanyLink 里，本层不做任何策略决策 ——
        // 否则"扩展一套口径、主模组另一套口径"迟早分裂。

        /// <summary>
        /// 绑定/复核一家已上市公司的游戏实体 → <c>ExchangeStore.LinkListedCompanyEntity</c>。
        /// <paramref name="entityReplaced"/> = true 表示该实体已被替换（主模组已就地停牌）。
        /// </summary>
        public static bool TryLinkListedCompanyEntity(
            string companyId,
            int entityIndex,
            int entityVersion,
            string entityName,
            string sector,
            out bool entityReplaced,
            out string error)
        {
            entityReplaced = false;
            error = string.Empty;

            try
            {
                bool replaced;
                string linkError;
                bool ok = FxDomain.ExchangeStore.LinkListedCompanyEntity(
                    companyId, entityIndex, entityVersion, entityName, sector, out replaced, out linkError);
                entityReplaced = replaced;
                if (!string.IsNullOrEmpty(linkError))
                {
                    error = linkError;
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "LinkListedCompanyEntity 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 上报**扫描覆盖率**（公司总数 / 单次扫描上限）→
        /// <c>ExchangeStore.ReportCompanyScanCoverage</c>。
        /// 主模组据此把停牌判定窗口从固定 5 天放宽到 <c>ceil(公司数 / 上限) + 1</c> 天，
        /// 避免"轮转还没轮到"被误判成"公司消失"。
        /// </summary>
        public static void ReportCompanyScanCoverage(int companyCount, int perScanCapacity)
        {
            try
            {
                FxDomain.ExchangeStore.ReportCompanyScanCoverage(companyCount, perScanCapacity);
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled(
                    "Bridge: ReportCompanyScanCoverage failed: " + RootMessage(exception));
            }
        }

        /// <summary>把"今天见到这家公司"推给主模组（连续未见计时器清零）。</summary>
        public static bool TryNoteListedCompanySeen(string companyId, int dayIndex, out string error)
        {
            error = string.Empty;

            try
            {
                return FxDomain.ExchangeStore.NoteListedCompanySeen(companyId, dayIndex);
            }
            catch (Exception exception)
            {
                error = "NoteListedCompanySeen 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 游戏内改名 ⇒ 同步显示名（→ <c>ExchangeStore.SyncListedCompanyName</c>）。
        /// 玩家手动改过名的会被主模组**拒绝**（返回 false + 原因），这是设计行为。
        /// </summary>
        public static bool TrySyncListedCompanyName(string companyId, string gameName, out string error)
        {
            error = string.Empty;

            try
            {
                string syncError;
                bool ok = FxDomain.ExchangeStore.SyncListedCompanyName(companyId, gameName, out syncError);
                if (!string.IsNullOrEmpty(syncError))
                {
                    error = syncError;
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "SyncListedCompanyName 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 连续未见 ⇒ 停牌（→ <c>ExchangeStore.SuspendListedCompanyMissing</c>）。
        /// 天数阈值由主模组裁定；未绑定 / 未达阈值都返回 false。**绝不自动退市**。
        /// </summary>
        public static bool TrySuspendListedCompanyMissing(string companyId, int dayIndex, out string error)
        {
            error = string.Empty;

            try
            {
                string suspendError;
                bool ok = FxDomain.ExchangeStore.SuspendListedCompanyMissing(companyId, dayIndex, out suspendError);
                if (!ok && !string.IsNullOrEmpty(suspendError))
                {
                    error = suspendError;
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "SuspendListedCompanyMissing 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// **玩家自设上市公司名称**（契约 §二十四 追加）→ 主模组 <c>ExchangeStore.RenameListedCompany</c>。
        ///
        /// 合并成同一程序集之后是**编译期直调**，<c>out string error</c> 由编译器传递；
        /// 失败原因（空名 / 超长 / 控制字符 / 重名 / 未上市）由主模组给出，界面原样显示在行内。
        /// 异常一律捕获并转成 error 文本，**绝不把异常抛进游戏循环**。
        /// </summary>
        public static bool TryRenameListedCompany(string companyId, string newName, out string error)
        {
            error = string.Empty;

            try
            {
                string renameError;
                bool ok = FxDomain.ExchangeStore.RenameListedCompany(companyId, newName, out renameError);

                if (!string.IsNullOrEmpty(renameError))
                {
                    error = renameError;
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "RenameListedCompany 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 把当前监管参数**全量下发**到主模组（子项目是唯一决策方）。
        /// 每一项独立 try/catch：某一项失败不影响其它项。
        /// </summary>
        public static void PushRegulation(RegulationView view)
        {
            if (view == null)
            {
                return;
            }

            // Contract 26 v1.0 (merge P3c-1): 三个写入都是 void 直调。
            try
            {
                FxDomain.ExchangeStore.SetPriceLimitPercent(view.PriceLimitPercent);
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: SetPriceLimitPercent failed: " + RootMessage(exception));
            }

            try
            {
                FxDomain.ExchangeStore.SetRegulatorStampDutyPercent(view.StampDutyPercent);
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: SetRegulatorStampDutyPercent failed: " + RootMessage(exception));
            }

            try
            {
                FxDomain.ExchangeStore.SetRegulatorLeverageCap(view.LeverageCap);
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: SetRegulatorLeverageCap failed: " + RootMessage(exception));
            }
        }

        /// <summary>主模组是否支持某项监管写入（界面据此显示"未连接"）。</summary>
        public static bool Supports(string memberName)
        {
            // Contract 26 v1.0 (merge P3c-1): 这 13 个成员在同一程序集内都是 public static，
            // 编译期即确定 ⇒ 恒可用。
            if (string.Equals(memberName, "SuspendAsset", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "ResumeAsset", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "SetMarketHalted", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "IsMarketHalted", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "SetPriceLimitPercent", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "SetRegulatorStampDutyPercent", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "SetRegulatorLeverageCap", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "RegisterListedCompany", StringComparison.Ordinal)) { return true; }
            // 契约 §二十四 追加：玩家自设上市公司名称。
            if (string.Equals(memberName, "RenameListedCompany", StringComparison.Ordinal)) { return true; }
            // 契约 §1（v1.2）：爆仓统计的三个只读属性。
            if (string.Equals(memberName, "LiquidationCount", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "LiquidationLoss", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "LastLiquidationDay", StringComparison.Ordinal)) { return true; }
            if (string.Equals(memberName, "SetTradingHoursEnabled", StringComparison.Ordinal)) { return true; }
            return false;
        }

        // =====================================================================
        // 快照入口（P3c-2 起强类型）
        // =====================================================================

        private static bool TryBuildSnapshot(out FxDomain.ExchangeSnapshot snapshot)
        {
            // Contract 26 v1.0 (merge P3c-2): 直接拿到强类型快照，下游全部字段直读。
            try
            {
                snapshot = FxDomain.ExchangeStore.BuildSnapshot();
                return snapshot != null;
            }
            catch (Exception exception)
            {
                // 主模组尚未完成初始化时安全降级。
                ModDiagnostics.InfoThrottled("Bridge: BuildSnapshot failed: " + exception.Message);
                snapshot = null;
                return false;
            }
        }

        private static CompanyCandidate FindCandidate(string companyId)
        {
            RegulationState state = ExtensionStore.SnapshotRegulation();
            return ListingSystem.FindCandidate(state, companyId);
        }

        private static string RootMessage(Exception exception)
        {
            if (exception == null)
            {
                return string.Empty;
            }

            // P3c-3：调用已全部是直调，不会再出现 TargetInvocationException，
            // 因此不再需要拆内层异常（也就不用 System.Reflection）。
            return exception.GetType().Name + ": " + exception.Message;
        }
    }

    /// <summary>一次性读回的主模组监管相关量（契约 §6）。</summary>
    internal struct RegulatorData
    {
        public bool Ready;
        public double RealizedPnl;
        public double TaxBonus;
        public double ServiceFees;
        public double CollectedTotal;
        public int ListedCompanyCount;

        /// <summary>
        /// 契约 §八：交易时段闸门状态（0=不限时段 1=交易中 2=午间休市 3=已收盘 5=尚未开盘）。
        /// **4 = 周末休市 是遗留值**：v0.5.5 起主模组不再下发 4（周末照常交易）。
        /// </summary>
        public int TradingSessionState;

        /// <summary>契约 §八：交易时段状态文案（v0.5.5 起不再有"周末休市"）。</summary>
        public string TradingSessionLabel;

        /// <summary>契约 §八：下一次开盘时间（已开盘为空串）。</summary>
        public string TradingSessionNextOpen;

        /// <summary>契约 §八 v1.1：时段限制开关当前态（用于渲染切换按钮）。</summary>
        public bool TradingSessionEnabled;

        /// <summary>**遗留键**：v0.5.5 起「周末休市」已取消，主模组恒下发 false。</summary>
        public bool CloseOnWeekends;
    }

    /// <summary>
    /// 金融法规嫌疑度模型需要的**市场侧强度代理**（FINANCIAL_LAW-CONTRACT §1）。
    /// 全部来自主模组快照，读不到时保持 0（安全降级）。
    /// </summary>
    internal struct LawMarketSignals
    {
        /// <summary>全市场当日成交量合计。</summary>
        public double Volume;

        /// <summary>全市场平均波动率（0.25 = 25%）。</summary>
        public double Volatility;

        /// <summary>市民持仓集中度 0..1（最高单一标的占市民持仓市值的比例）。</summary>
        public double Concentration;
    }
}
