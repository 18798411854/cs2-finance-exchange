using Colossal.UI.Binding;
using ExchangeExtension.Domain;
using Game.UI;
using System;
using System.Collections.Generic;

namespace ExchangeExtension
{
    /// <summary>
    /// 界面系统：向 cohtml 暴露一个只读快照 + 若干触发器。
    ///
    /// **绑定配对约定（必须遵守）**：
    ///   值绑定   C# ValueBinding&lt;T&gt;        ↔ JS bindValue(group, name, default)
    ///   触发器   C# **RawTriggerBinding**      ↔ JS `trigger(group, name, ...args)`
    ///
    /// 千万不要在 JS 侧用 bindTriggerWithArgs —— 那是配对**类型化** TriggerBinding&lt;T1..T3&gt;
    /// 的，与 RawTriggerBinding 错配时调用会被**静默丢弃**，游戏内表现为"按钮点了没反应"
    /// （主模组曾因此所有下单按钮全部失效）。类型化 TriggerBinding 最多 3 个参数。
    ///
    /// 契约 §3 的全部触发器都在这里实现，全部走 RawTriggerBinding。
    /// </summary>
    public sealed class ExtensionUISystem : UISystemBase
    {
        private const string kGroup = "ExchangeExtension";

        private ValueBinding<ExtensionSnapshot> m_SnapshotBinding;
        private int m_LastRevision = -1;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_SnapshotBinding = new ValueBinding<ExtensionSnapshot>(
                kGroup,
                "snapshot",
                ExtensionStore.BuildSnapshot(),
                new ExtensionSnapshotWriter(),
                EqualityComparer<ExtensionSnapshot>.Default);

            AddBinding(m_SnapshotBinding);

            // ===== 契约 §3：界面 → C# 的触发器 =====
            AddBinding(new RawTriggerBinding(kGroup, "approveListing", OnApproveListing));
            AddBinding(new RawTriggerBinding(kGroup, "rejectListing", OnRejectListing));
            AddBinding(new RawTriggerBinding(kGroup, "issuePolicy", OnIssuePolicy));
            AddBinding(new RawTriggerBinding(kGroup, "suspendAsset", OnSuspendAsset));
            AddBinding(new RawTriggerBinding(kGroup, "resumeAsset", OnResumeAsset));

            // ===== 风险警示与退市（参照上交所/深交所规则）=====
            // 五个写操作全部转发给主模组；结果（含失败原因）写回 risk.message。
            AddBinding(new RawTriggerBinding(kGroup, "riskImplementSt", OnRiskImplementSt));
            AddBinding(new RawTriggerBinding(kGroup, "riskImplementStarSt", OnRiskImplementStarSt));
            AddBinding(new RawTriggerBinding(kGroup, "riskForceDelist", OnRiskForceDelist));
            AddBinding(new RawTriggerBinding(kGroup, "riskRemoveWarning", OnRiskRemoveWarning));
            AddBinding(new RawTriggerBinding(kGroup, "riskApproveRestructuring", OnRiskApproveRestructuring));
            AddBinding(new RawTriggerBinding(kGroup, "setPriceLimit", OnSetPriceLimit));
            AddBinding(new RawTriggerBinding(kGroup, "setStampDuty", OnSetStampDuty));
            AddBinding(new RawTriggerBinding(kGroup, "setLeverageCap", OnSetLeverageCap));
            AddBinding(new RawTriggerBinding(kGroup, "resetRegulation", OnResetRegulation));

            // ===== 既有触发器（保留）=====
            AddBinding(new RawTriggerBinding(kGroup, "reset", OnReset));
            AddBinding(new RawTriggerBinding(kGroup, "setEnabled", OnSetEnabled));

            // IPO 门槛调整（附加，方便玩家在不改设置的情况下微调）。
            AddBinding(new RawTriggerBinding(kGroup, "setListingThreshold", OnSetListingThreshold));
            AddBinding(new RawTriggerBinding(kGroup, "setIpoOpen", OnSetIpoOpen));

            // ===== 金融法规与投机倒把执法（FINANCIAL_LAW-CONTRACT §4）=====
            // 全部 RawTriggerBinding ↔ JS 侧 trigger("ExchangeExtension", <name>, ...)。
            AddBinding(new RawTriggerBinding(kGroup, "setLawEnabled", OnSetLawEnabled));
            AddBinding(new RawTriggerBinding(kGroup, "setSuspicionThreshold", OnSetSuspicionThreshold));
            AddBinding(new RawTriggerBinding(kGroup, "setJailDays", OnSetJailDays));
            AddBinding(new RawTriggerBinding(kGroup, "setConfiscationPercent", OnSetConfiscationPercent));
            AddBinding(new RawTriggerBinding(kGroup, "launchCrackdown", OnLaunchCrackdown));
            AddBinding(new RawTriggerBinding(kGroup, "releaseConvict", OnReleaseConvict));
            AddBinding(new RawTriggerBinding(kGroup, "toggleArticle", OnToggleArticle));
            AddBinding(new RawTriggerBinding(kGroup, "clearConvictions", OnClearConvictions));

            // ===== 上架前新增（契约 §4 / §4.1）=====
            // 一键审批所有达标公司（**无参数**）；应用法规参数预设（带 presetId）。
            AddBinding(new RawTriggerBinding(kGroup, "approveAllEligible", OnApproveAllEligible));
            AddBinding(new RawTriggerBinding(kGroup, "applyLawPreset", OnApplyLawPreset));
            // 契约 §八 v1.1：监管页一键切换交易时段（转发给主模组的同一写入口）。
            AddBinding(new RawTriggerBinding(kGroup, "setTradingHours", OnSetTradingHours));
            // 契约 §十六 v2.1：监管面板小窗口模式（立即生效 + 落盘）。
            AddBinding(new RawTriggerBinding(kGroup, "setPanelCompact", OnSetPanelCompact));

            // 契约 §二十四 追加：玩家自设上市公司名称（已上市清单每行的「改名」）。
            AddBinding(new RawTriggerBinding(kGroup, "renameListedCompany", OnRenameListedCompany));

            // T-20261104-364：点击上市公司名字 → 定位其地块。触发器只入队
            //（UI 线程绝不碰 EntityManager），ExtensionRuntimeSystem 每帧消费并回报结果。
            AddBinding(new RawTriggerBinding(kGroup, "locateCompany", OnLocateCompany));

            // 玩法第一批 ③：玩家主动提议回购 / 增发（已上市清单每行的「提议回购」「提议增发」）。
            AddBinding(new RawTriggerBinding(kGroup, "requestCapitalAction", OnRequestCapitalAction));

            // 把「改名」写入口挂到领域层（领域层不能引用 Game 层，用委托转发）。
            // 挂在 UI 系统上而不是 RuntimeSystem 的每 tick 赋值：UI 系统随面板创建、
            // **不依赖扩展开关**，因此玩家临时关掉扩展时改名也照常可用。
            ExtensionStore.ListedCompanyRenameHandler = ExchangeBridge.TryRenameListedCompany;
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();

            int revision = ExtensionStore.Revision;
            if (revision == m_LastRevision)
            {
                return;
            }

            m_LastRevision = revision;
            m_SnapshotBinding.Update(ExtensionStore.BuildSnapshot());
        }

        // =====================================================================
        // 触发器实现
        //
        // 重要：RawTriggerBinding 的回调运行在 UI 线程，
        // **绝不能把异常抛出去**（会中断整个 UI 更新），因此每个入口都包 try/catch。
        // =====================================================================

        private static void OnReset(IJsonReader reader)
        {
            try
            {
                Setting setting = Setting.Current;
                ExtensionStore.Reset(
                    ExtensionStore.CityName,
                    setting == null ? RegulationState.kDefaultPriceLimitPercent : setting.PriceLimitPercent,
                    setting == null ? ListingSystem.kDefaultThreshold : setting.ListingThreshold);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("reset trigger failed: " + exception.Message);
            }
        }

        private static void OnSetEnabled(IJsonReader reader)
        {
            try
            {
                if (reader.GetArgumentsCount() < 1)
                {
                    return;
                }

                bool enabled;
                if (!ReadBool(reader, out enabled))
                {
                    return;
                }
                ExtensionStore.SetEnabled(enabled);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setEnabled trigger failed: " + exception.Message);
            }
        }

        /// <summary>
        /// T-20261104-364：上市公司「点击定位」。
        /// 本回调运行在 UI 线程 ⇒ **只入队**（ExtensionStore.RequestLocate），
        /// 真正的组件遍历由 ExtensionRuntimeSystem 在主线程消费并 ReportMessage。
        /// </summary>
        private static void OnLocateCompany(IJsonReader reader)
        {
            try
            {
                string companyId;
                if (!ReadString(reader, out companyId))
                {
                    return;
                }

                ExtensionStore.RequestLocate(companyId);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("locateCompany trigger failed: " + exception.Message);
            }
        }

        private static void OnApproveListing(IJsonReader reader)
        {
            try
            {
                string companyId;
                if (!ReadString(reader, out companyId))
                {
                    return;
                }

                string error;
                if (!ExtensionStore.ApproveListing(companyId, ExtensionStore.CurrentDayIndex(), out error))
                {
                    ExtensionStore.ReportMessage(error);
                    return;
                }

                // 审批通过 → 立刻调用主模组注册（契约 §1 的 RegisterListedCompany）。
                string registerError;
                bool registered = ExchangeBridge.TryRegisterListedCompany(companyId, out registerError);
                ExtensionStore.MarkCompanyRegistration(companyId, registered, registerError);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("approveListing trigger failed: " + exception.Message);
            }
        }

        /// <summary>
        /// 契约 §二十四 追加：**玩家自设上市公司名称**（已上市清单行内输入框确认时下发）。
        ///
        /// 参数顺序与 JS 侧 `trigger("ExchangeExtension","renameListedCompany", companyId, newName)` 一致。
        /// 校验（空名 / 25 字符 / 换行与控制字符 / 重名）**全部在领域层与主模组**，
        /// 这里只负责把主模组的裁决写回状态文案；界面同时会在**行内**显示自己的校验结果
        /// （不弹 alert，见 ListingTab 的 nameError 槽）。
        /// </summary>
        private static void OnRenameListedCompany(IJsonReader reader)
        {
            try
            {
                if (reader == null || reader.GetArgumentsCount() < 2)
                {
                    return;
                }

                string companyId;
                string newName;
                reader.Read(out companyId);
                reader.Read(out newName);

                string error;
                if (!ExtensionStore.RenameListedCompany(companyId, newName, out error))
                {
                    ExtensionStore.ReportMessage(error);
                }
            }
            catch (Exception exception)
            {
                Mod.log.Warn("renameListedCompany trigger failed: " + exception.Message);
            }
        }

        /// <summary>
        /// 玩法第一批 ③：玩家**提议回购 / 提议增发**（已上市清单行内按钮下发）。
        ///
        /// 参数顺序与 JS 侧 `trigger("ExchangeExtension","requestCapitalAction",
        /// companyId, kind, fractionPercent)` 完全一致：
        /// kind 取 <see cref="CapitalActionKind"/> 的整数（1 = 增发 / 2 = 回购注销），
        /// fractionPercent 是**百分点**（5 表示 5%），与主模组常量同单位。
        ///
        /// ⚠️ 这里**不做任何规则判断**：持仓门槛、比例区间与三道频率闸门全在主模组的
        /// <c>ExchangeStore.RequestCapitalAction</c> 里，子项目只做转发与结果回显。
        /// 被拒原因（例如"只对自己持有的股票提议""今天已经用掉了"）原样写进状态文案，
        /// 否则玩家只会看到"点了没反应"。
        /// </summary>
        private static void OnRequestCapitalAction(IJsonReader reader)
        {
            try
            {
                if (reader == null || reader.GetArgumentsCount() < 3)
                {
                    return;
                }

                string companyId;
                int kind;
                double fractionPercent;
                if (!ReadString(reader, out companyId))
                {
                    // 缺参数是界面 bug，但绝不能静默：给玩家一句能看懂的话。
                    ExtensionStore.ReportMessage("提议失败：缺少公司 id");
                    return;
                }

                reader.Read(out kind);
                reader.Read(out fractionPercent);

                string status;
                ExchangeBridge.TryRequestCapitalAction(companyId, kind, fractionPercent, out status);
                ExtensionStore.ReportMessage(status);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("requestCapitalAction trigger failed: " + exception.Message);
            }
        }

        private static void OnRejectListing(IJsonReader reader)
        {
            try
            {
                string companyId;
                if (!ReadString(reader, out companyId))
                {
                    return;
                }

                string error;
                if (!ExtensionStore.RejectListing(companyId, out error))
                {
                    ExtensionStore.ReportMessage(error);
                }
            }
            catch (Exception exception)
            {
                Mod.log.Warn("rejectListing trigger failed: " + exception.Message);
            }
        }

        private static void OnIssuePolicy(IJsonReader reader)
        {
            try
            {
                string policyId;
                if (!ReadString(reader, out policyId))
                {
                    return;
                }

                string error;
                if (!ExtensionStore.IssuePolicy(policyId, ExtensionStore.CurrentDayIndex(), out error))
                {
                    ExtensionStore.ReportMessage(error);
                }

                // 政策可能翻转 IPO 开关，立刻把影响同步给主模组。
                ExchangeBridge.PushRegulation(ExtensionStore.ResolveRegulation());
            }
            catch (Exception exception)
            {
                Mod.log.Warn("issuePolicy trigger failed: " + exception.Message);
            }
        }

        private static void OnSuspendAsset(IJsonReader reader)
        {
            try
            {
                string assetId;
                if (!ReadString(reader, out assetId))
                {
                    return;
                }

                string symbol = ExchangeBridge.TryReadSymbol(assetId);
                int dayIndex = ExtensionStore.CurrentDayIndex();

                // 先把监管侧状态改掉（幂等），再通知主模组。
                if (!ExtensionStore.SuspendAsset(assetId, symbol, "监管决定", dayIndex))
                {
                    return;
                }

                string error;
                if (!ExchangeBridge.TrySuspendAsset(assetId, out error))
                {
                    ExtensionStore.ReportMessage("停牌已记录，但主模组未连接：" + error);
                }
            }
            catch (Exception exception)
            {
                Mod.log.Warn("suspendAsset trigger failed: " + exception.Message);
            }
        }

        private static void OnResumeAsset(IJsonReader reader)
        {
            try
            {
                string assetId;
                if (!ReadString(reader, out assetId))
                {
                    return;
                }

                if (!ExtensionStore.ResumeAsset(assetId))
                {
                    return;
                }

                string error;
                if (!ExchangeBridge.TryResumeAsset(assetId, out error))
                {
                    ExtensionStore.ReportMessage("复牌已记录，但主模组未连接：" + error);
                }
            }
            catch (Exception exception)
            {
                Mod.log.Warn("resumeAsset trigger failed: " + exception.Message);
            }
        }

        // ===================== 风险警示与退市（5 个写操作）=====================
        //
        // 全部转发给主模组（本子项目不保存任何风险状态）。
        // 成功与失败都写回 `risk.message` —— 玩家点完按钮必须能看到结果，
        // 尤其是"摘帽被拒"这类**有正当理由**的失败（主模组会给出条件与实测值）。
        private static void OnRiskImplementSt(IJsonReader reader)
        {
            ApplyRiskOperation(reader, RiskOp.ImplementSt);
        }

        private static void OnRiskImplementStarSt(IJsonReader reader)
        {
            ApplyRiskOperation(reader, RiskOp.ImplementStarSt);
        }

        private static void OnRiskForceDelist(IJsonReader reader)
        {
            ApplyRiskOperation(reader, RiskOp.ForceDelist);
        }

        private static void OnRiskRemoveWarning(IJsonReader reader)
        {
            ApplyRiskOperation(reader, RiskOp.RemoveWarning);
        }

        private static void OnRiskApproveRestructuring(IJsonReader reader)
        {
            ApplyRiskOperation(reader, RiskOp.Restructuring);
        }

        /// <summary>五种风险操作（参数个数不同，统一在这里分派）。</summary>
        private enum RiskOp
        {
            ImplementSt,
            ImplementStarSt,
            ForceDelist,
            RemoveWarning,
            Restructuring
        }

        private static void ApplyRiskOperation(IJsonReader reader, RiskOp op)
        {
            try
            {
                string assetId;
                if (!ReadString(reader, out assetId))
                {
                    return;
                }

                string reason;
                if (!ReadString(reader, out reason))
                {
                    reason = string.Empty;
                }

                string error;
                bool ok;
                string label;

                if (op == RiskOp.RemoveWarning)
                {
                    bool force;
                    if (!ReadBool(reader, out force))
                    {
                        force = false;
                    }

                    label = force ? "强制摘帽" : "摘帽";
                    ok = ExchangeBridge.TryRemoveRiskWarning(assetId, reason, force, out error);
                }
                else if (op == RiskOp.Restructuring)
                {
                    string newName;
                    if (!ReadString(reader, out newName))
                    {
                        newName = string.Empty;
                    }

                    double multiplier;
                    if (!ReadDouble(reader, out multiplier))
                    {
                        multiplier = 1d;
                    }

                    label = "重组上市";
                    ok = ExchangeBridge.TryApproveRestructuringListing(
                        assetId, newName, multiplier, reason, out error);
                }
                else
                {
                    label = op == RiskOp.ImplementSt ? "实施 ST"
                        : op == RiskOp.ImplementStarSt ? "实施 *ST"
                        : "强制退市";

                    ok = op == RiskOp.ImplementSt
                        ? ExchangeBridge.TryImplementSt(assetId, reason, out error)
                        : op == RiskOp.ImplementStarSt
                            ? ExchangeBridge.TryImplementStarSt(assetId, reason, out error)
                            : ExchangeBridge.TryForceDelist(assetId, reason, out error);
                }

                string symbol = ExchangeBridge.TryReadSymbol(assetId);
                ExtensionStore.ReportRiskMessage(ok
                    ? label + "成功：" + symbol
                    : label + "失败：" + error);
                if (!ok)
                {
                    Mod.log.Info("Risk operation failed: " + label + " " + assetId + " -> " + error);
                }
            }
            catch (Exception exception)
            {
                Mod.log.Warn("risk trigger failed: " + exception.Message);
            }
        }

        private static void OnSetPriceLimit(IJsonReader reader)
        {            try
            {
                double percent;
                if (!ReadDouble(reader, out percent))
                {
                    return;
                }

                ExtensionStore.SetPriceLimit(percent);
                ExchangeBridge.PushRegulation(ExtensionStore.ResolveRegulation());
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setPriceLimit trigger failed: " + exception.Message);
            }
        }

        private static void OnSetStampDuty(IJsonReader reader)
        {
            try
            {
                double percent;
                if (!ReadDouble(reader, out percent))
                {
                    return;
                }

                ExtensionStore.SetStampDuty(percent);
                ExchangeBridge.PushRegulation(ExtensionStore.ResolveRegulation());
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setStampDuty trigger failed: " + exception.Message);
            }
        }

        private static void OnSetLeverageCap(IJsonReader reader)
        {
            try
            {
                double maxLeverage;
                if (!ReadDouble(reader, out maxLeverage))
                {
                    return;
                }

                ExtensionStore.SetLeverageCap(maxLeverage);
                ExchangeBridge.PushRegulation(ExtensionStore.ResolveRegulation());
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setLeverageCap trigger failed: " + exception.Message);
            }
        }

        private static void OnResetRegulation(IJsonReader reader)
        {
            try
            {
                ExtensionStore.ResetRegulation();
                ExchangeBridge.PushRegulation(ExtensionStore.ResolveRegulation());
            }
            catch (Exception exception)
            {
                Mod.log.Warn("resetRegulation trigger failed: " + exception.Message);
            }
        }

        private static void OnSetListingThreshold(IJsonReader reader)
        {
            try
            {
                int threshold;
                if (!ReadInt(reader, out threshold))
                {
                    return;
                }

                ExtensionStore.SetListingThreshold(threshold);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setListingThreshold trigger failed: " + exception.Message);
            }
        }

        private static void OnSetIpoOpen(IJsonReader reader)
        {
            try
            {
                if (reader.GetArgumentsCount() < 1)
                {
                    return;
                }

                bool open;
                if (!ReadBool(reader, out open))
                {
                    return;
                }
                ExtensionStore.SetIpoOpen(open);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setIpoOpen trigger failed: " + exception.Message);
            }
        }

        // =====================================================================
        // 金融法规与投机倒把执法（FINANCIAL_LAW-CONTRACT §4）
        //
        // 无参触发器（launchCrackdown / clearConvictions）**绝不**去 Read，
        // 它们的 GetArgumentsCount() 就是 0 —— 读了会抛异常。
        // =====================================================================

        private static void OnSetLawEnabled(IJsonReader reader)
        {
            try
            {
                if (reader.GetArgumentsCount() < 1)
                {
                    return;
                }

                bool enabled;
                if (!ReadBool(reader, out enabled))
                {
                    return;
                }
                ExtensionStore.SetLawEnabled(enabled);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setLawEnabled trigger failed: " + exception.Message);
            }
        }

        private static void OnSetSuspicionThreshold(IJsonReader reader)
        {
            try
            {
                double value;
                if (!ReadDouble(reader, out value))
                {
                    return;
                }

                ExtensionStore.SetSuspicionThreshold(value);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setSuspicionThreshold trigger failed: " + exception.Message);
            }
        }

        private static void OnSetJailDays(IJsonReader reader)
        {
            try
            {
                // cohtml 传过来的数字统一按 double 读，再四舍五入成整数天，
                // 这样 JS 侧传 30 或 30.0 都不会失败。
                double value;
                if (!ReadDouble(reader, out value))
                {
                    return;
                }

                ExtensionStore.SetJailDays((int)Math.Round(value, MidpointRounding.AwayFromZero));
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setJailDays trigger failed: " + exception.Message);
            }
        }

        private static void OnSetConfiscationPercent(IJsonReader reader)
        {
            try
            {
                double value;
                if (!ReadDouble(reader, out value))
                {
                    return;
                }

                ExtensionStore.SetConfiscationPercent(value);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setConfiscationPercent trigger failed: " + exception.Message);
            }
        }

        /// <summary>发起专项打击：无参数。</summary>
        private static void OnLaunchCrackdown(IJsonReader reader)
        {
            try
            {
                ExtensionStore.RequestCrackdown();
            }
            catch (Exception exception)
            {
                Mod.log.Warn("launchCrackdown trigger failed: " + exception.Message);
            }
        }

        private static void OnReleaseConvict(IJsonReader reader)
        {
            try
            {
                string citizenId;
                if (!ReadString(reader, out citizenId))
                {
                    return;
                }

                ExtensionStore.RequestConvictRelease(citizenId);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("releaseConvict trigger failed: " + exception.Message);
            }
        }

        private static void OnToggleArticle(IJsonReader reader)
        {
            try
            {
                string articleId;
                if (!ReadString(reader, out articleId))
                {
                    return;
                }

                ExtensionStore.ToggleArticle(articleId);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("toggleArticle trigger failed: " + exception.Message);
            }
        }

        /// <summary>清空公示名单：无参数；不影响在押状态与已没收金额。</summary>
        private static void OnClearConvictions(IJsonReader reader)
        {
            try
            {
                ExtensionStore.ClearConvictions();
            }
            catch (Exception exception)
            {
                Mod.log.Warn("clearConvictions trigger failed: " + exception.Message);
            }
        }

        /// <summary>一键审批所有达标公司：无参数；实际批准由模拟线程分批执行。</summary>
        private static void OnApproveAllEligible(IJsonReader reader)
        {
            try
            {
                ExtensionStore.RequestBulkApprove();
            }
            catch (Exception exception)
            {
                Mod.log.Warn("approveAllEligible trigger failed: " + exception.Message);
            }
        }

        /// <summary>
        /// 监管页一键切换「规定时段 ↔ 不限时段」。
        /// 转发给**主模组的同一个写入口**（唯一事实来源仍是主模组设置），
        /// 主模组缺失时返回 false ⇒ 界面隐藏按钮、不显示错误态。
        /// </summary>
        private static void OnSetTradingHours(IJsonReader reader)
        {
            try
            {
                bool enabled;
                if (!ReadBool(reader, out enabled))
                {
                    return;
                }

                ExtensionStore.SetTradingHoursEnabled(enabled);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("setTradingHours trigger failed: " + exception.Message);
            }
        }

        /// <summary>契约 §十六 v2.1：切换监管面板的小窗口模式（立即生效 + 落盘）。</summary>
        private static void OnSetPanelCompact(IJsonReader reader)
        {
            try
            {
                bool compact;
                if (!ReadBool(reader, out compact))
                {
                    return;
                }

                ExtensionStore.SetPanelCompactMode(compact);
            }
            catch
            {
                // 触发器永不抛异常：坏了只会不生效，不会让面板崩。
            }
        }

        /// <summary>应用一套法规参数预设（loose / neutral / strict）。</summary>
        private static void OnApplyLawPreset(IJsonReader reader)
        {
            try
            {
                string presetId;
                if (!ReadString(reader, out presetId))
                {
                    return;
                }

                ExtensionStore.ApplyLawPreset(presetId);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("applyLawPreset trigger failed: " + exception.Message);
            }
        }

        // =====================================================================
        // 参数读取助手：cohtml 传错类型时安全降级，绝不抛异常
        // =====================================================================

        private static bool ReadString(IJsonReader reader, out string value)
        {
            value = string.Empty;
            if (reader == null || reader.GetArgumentsCount() < 1)
            {
                return false;
            }

            try
            {
                reader.Read(out value);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("trigger argument is not a string: " + exception.Message);
                return false;
            }

            return !string.IsNullOrEmpty(value);
        }

        /// <summary>读一个 bool 参数；cohtml 触发器按项目约定传 1/0。</summary>
        private static bool ReadBool(IJsonReader reader, out bool value)
        {
            value = false;
            int flag;
            if (!ReadInt(reader, out flag))
            {
                return false;
            }

            value = flag != 0;
            return true;
        }

        private static bool ReadDouble(IJsonReader reader, out double value)        {
            value = 0d;
            if (reader == null || reader.GetArgumentsCount() < 1)
            {
                return false;
            }

            try
            {
                reader.Read(out value);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("trigger argument is not a number: " + exception.Message);
                return false;
            }

            return true;
        }

        private static bool ReadInt(IJsonReader reader, out int value)
        {
            value = 0;
            if (reader == null || reader.GetArgumentsCount() < 1)
            {
                return false;
            }

            try
            {
                reader.Read(out value);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("trigger argument is not an integer: " + exception.Message);
                return false;
            }

            return true;
        }
    }
}
