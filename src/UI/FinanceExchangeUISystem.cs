using Colossal.UI.Binding;
using FinanceExchange.Domain;
using Game.Simulation;
using Game.UI;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace FinanceExchange
{
    public sealed class FinanceExchangeUISystem : UISystemBase
    {
        private const string kGroup = "FinanceExchange";

        private ValueBinding<ExchangeSnapshot> m_SnapshotBinding;
        /// <summary>
        /// 面板显示模式（全屏 / 小窗口）。**不走 ExchangeSnapshot**：这是纯界面偏好，
        /// 独立 ValueBinding 直读 <c>Setting.Current.SmallWindowMode</c>，
        /// 因此快照结构（以及契约字段清单）完全不变。
        /// </summary>
        private ValueBinding<bool> m_SmallWindowBinding;
        /// <summary>
        /// 界面缩放百分比（85–150）。同样是**纯界面偏好**：独立 ValueBinding 直读
        /// <c>Setting.Current.UiScalePercent</c>，不进快照，因此契约字段清单不变。
        /// </summary>
        private ValueBinding<int> m_UiScaleBinding;
        private ValueBinding<bool> m_OnboardingCompletedBinding;
        private ValueBinding<bool> m_FundOnboardingCompletedBinding;
        private CitySystem m_CitySystem;
        private TimeSystem m_TimeSystem;
        private int m_LastRevision = -1;

        /// <summary>上一次推给界面的显示模式（用于去抖，避免每帧重复编组）。</summary>
        private bool m_LastSmallWindow;

        private int m_LastUiScale = -1;
        private bool m_LastOnboardingCompleted;
        private bool m_LastFundOnboardingCompleted;

        protected override void OnCreate()
        {
            base.OnCreate();

            // 契约 §八 v1.1：把「一键切换交易时段」的写入口挂到领域层。
            // 这是**唯一**写 Setting.EnableTradingHours 的地方 ——
            // 主模组面板（触发器）与附加模组 ExchangeExtension 的监管面板都走它，
            // 因此两边与设置页**不可能不一致**。
            ExchangeStore.TradingSessionToggleHandler = ApplyTradingHoursToggle;

            m_SnapshotBinding = new ValueBinding<ExchangeSnapshot>(
                kGroup,
                "snapshot",
                ExchangeStore.BuildSnapshot(),
                new ExchangeSnapshotWriter(),
                EqualityComparer<ExchangeSnapshot>.Default);

            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            // 界面拍推时钟用的来源（与模拟拍同一个 TimeSystem 实例：UI 系统与模拟系统
            // 注册在同一个 World 里，见 Mod.cs 的 UpdateAt<...>(UIUpdate)）。
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            AddBinding(m_SnapshotBinding);

            // 面板显示模式（全屏 ⇄ 小窗口）：值绑定直读设置，写入口是下面的触发器。
            Setting initialSetting = Setting.Current;
            m_SmallWindowBinding = new ValueBinding<bool>(
                kGroup,
                "smallWindowMode",
                initialSetting != null && initialSetting.SmallWindowMode);
            AddBinding(m_SmallWindowBinding);
            AddBinding(new RawTriggerBinding(kGroup, "setSmallWindowMode", OnSetSmallWindowMode));

            // 界面缩放百分比：纯界面偏好，独立值绑定直读设置（不进快照）。
            // 写入口就是设置页的滑条（Setting 属性 + SettingsUISlider，由游戏设置界面直接落盘），
            // 因此这里**不需要**再注册触发器；面板按钮若以后要加，再补一条 RawTriggerBinding 即可。
            m_UiScaleBinding = new ValueBinding<int>(
                kGroup,
                "uiScalePercent",
                initialSetting != null ? initialSetting.UiScalePercent : 100);
            AddBinding(m_UiScaleBinding);

            m_OnboardingCompletedBinding = new ValueBinding<bool>(
                kGroup,
                "onboardingCompleted",
                initialSetting != null && initialSetting.OnboardingCompleted);
            AddBinding(m_OnboardingCompletedBinding);
            AddBinding(new RawTriggerBinding(kGroup, "setOnboardingCompleted", OnSetOnboardingCompleted));

            // 基金引导完成状态：与新手引导同构，独立设置绑定，不进快照。
            m_FundOnboardingCompletedBinding = new ValueBinding<bool>(
                kGroup,
                "fundOnboardingCompleted",
                initialSetting != null && initialSetting.FundOnboardingCompleted);
            AddBinding(m_FundOnboardingCompletedBinding);
            AddBinding(new RawTriggerBinding(kGroup, "setFundOnboardingCompleted", OnSetFundOnboardingCompleted));

            AddBinding(new RawTriggerBinding(kGroup, "placeOrder", OnPlaceOrder));
            // 集合竞价 / 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md §三 / §五）：
            // 挂单（5 个参数，与 placeOrder 同形）+ 撤单（1 个 string 订单 id）。
            // 与 JS 侧 bindings.ts 的 placeAuctionOrder / cancelAuctionOrder 逐字成对。
            AddBinding(new RawTriggerBinding(kGroup, "placeAuctionOrder", OnPlaceAuctionOrder));
            AddBinding(new RawTriggerBinding(kGroup, "cancelAuctionOrder", OnCancelAuctionOrder));
            // 平仓竞价单（3 个参数：positionId / quantity / limitPrice），冻结的是**持仓**
            // 而不是资金；与 bindings.ts 的 placeCloseAuctionOrder 逐字成对。
            // 撤单复用 cancelAuctionOrder（同一个订单队列、同一套撤单窗口）。
            AddBinding(new RawTriggerBinding(kGroup, "placeCloseAuctionOrder", OnPlaceCloseAuctionOrder));
            // 涨跌停封单撤单（1 个 string = 封单 id）：09:20–09:30 由领域层拒绝，
            // 连续竞价 / 盘前盘后随时可撤。与 bindings.ts 的 cancelSealedOrder 逐字成对。
            AddBinding(new RawTriggerBinding(kGroup, "cancelSealedOrder", OnCancelSealedOrder));
            AddBinding(new RawTriggerBinding(kGroup, "closePosition", OnClosePosition));
            AddBinding(new RawTriggerBinding(kGroup, "closeAll", OnCloseAll));
            AddBinding(new RawTriggerBinding(kGroup, "setPaused", OnSetPaused));
            AddBinding(new RawTriggerBinding(kGroup, "setPanelVisible", OnSetPanelVisible));
            // 附加模组「金融监管」面板的可见性：并购页 / 市民持仓卡读主快照，
            // 主面板关着时也必须持续推送（否则审批点了没反应）。与 setPanelVisible 各记各的，OR 关系。
            AddBinding(new RawTriggerBinding(kGroup, "setExternalPanelVisible", OnSetExternalPanelVisible));
            AddBinding(new RawTriggerBinding(kGroup, "upgradeExchange", OnUpgradeExchange));
            AddBinding(new RawTriggerBinding(kGroup, "selectAsset", OnSelectAsset));
            AddBinding(new RawTriggerBinding(kGroup, "setCitizenFee", OnSetCitizenFee));
            // 面板内一键切换「规定时段 ↔ 不限时段」（与设置页**同源**：都改 EnableTradingHours）。
            AddBinding(new RawTriggerBinding(kGroup, "setTradingHours", OnSetTradingHours));
            // 突发事件（契约 §十 v1.4）：三态模式切换 + 玩家控制模式下手动触发。
            // 与 JS 侧 bindings.ts 的 trigger(group, name, …) 成对；**绝不能用 bindTriggerWithArgs**
            // （那是配对类型化 TriggerBinding 的，错配会被静默丢弃）。
            AddBinding(new RawTriggerBinding(kGroup, "setMarketEventMode", OnSetMarketEventMode));
            AddBinding(new RawTriggerBinding(kGroup, "triggerMarketEvent", OnTriggerMarketEvent));
            // v0.6.3（玩家要求）：大盘级事件**只能由玩家触发** ⇒ 独立的「触发大盘事件」入口。
            AddBinding(new RawTriggerBinding(kGroup, "triggerMarketWideEvent", OnTriggerMarketWideEvent));
            // 市银行（契约 §十八 v2.6）：4 个操作入口，各 1 个 double 金额参数。
            // 名字与参数已与界面侧约定，**勿改名**。
            AddBinding(new RawTriggerBinding(kGroup, "bankDeposit", OnBankDeposit));
            AddBinding(new RawTriggerBinding(kGroup, "bankWithdraw", OnBankWithdraw));
            AddBinding(new RawTriggerBinding(kGroup, "bankBorrow", OnBankBorrow));
            AddBinding(new RawTriggerBinding(kGroup, "bankRepay", OnBankRepay));
            // 市债券（契约 §二十 v2.11）：发行 / 买入 / 卖出，各 1 个 double 面值参数。
            AddBinding(new RawTriggerBinding(kGroup, "bondIssue", OnBondIssue));
            AddBinding(new RawTriggerBinding(kGroup, "buyOption", OnBuyOption));
            AddBinding(new RawTriggerBinding(kGroup, "closeOption", OnCloseOption));
            // 打新申购（T-20261105-036）：界面点「申」→ subscribeIpo(assetId, shareCount)。
            // 名字必须与 bindings.ts 逐字一致，否则 RawTriggerBinding 会被静默丢弃。
            AddBinding(new RawTriggerBinding(kGroup, "subscribeIpo", OnSubscribeIpo));
            AddBinding(new RawTriggerBinding(kGroup, "claimDirectorSeat", OnClaimDirectorSeat));
            AddBinding(new RawTriggerBinding(kGroup, "armDirectorVeto", OnArmDirectorVeto));
            AddBinding(new RawTriggerBinding(kGroup, "setSellPlan", OnSetSellPlan));
            AddBinding(new RawTriggerBinding(kGroup, "cancelSellPlan", OnCancelSellPlan));
            AddBinding(new RawTriggerBinding(kGroup, "setDipPlan", OnSetDipPlan));
            AddBinding(new RawTriggerBinding(kGroup, "acceptBlockTrade", OnAcceptBlockTrade));
            AddBinding(new RawTriggerBinding(kGroup, "buyConvertibleBond", OnBuyConvertibleBond));
            AddBinding(new RawTriggerBinding(kGroup, "convertBond", OnConvertBond));
            AddBinding(new RawTriggerBinding(kGroup, "bondBuy", OnBondBuy));
            AddBinding(new RawTriggerBinding(kGroup, "bondSell", OnBondSell));
            // 基金经理（轻量版）：5 个入口全部单字符串打包。
            // 参数：createFund = name|strategy|seed|mgmtPercent；subscribeFund / redeemFund = fundId|amount；
            // setFundOpen = fundId|0/1；closeFund = fundId。绝不向 Cohtml 传裸布尔。
            AddBinding(new RawTriggerBinding(kGroup, "createFund", OnCreateFund));
            AddBinding(new RawTriggerBinding(kGroup, "subscribeFund", OnSubscribeFund));
            AddBinding(new RawTriggerBinding(kGroup, "redeemFund", OnRedeemFund));
            AddBinding(new RawTriggerBinding(kGroup, "setFundOpen", OnSetFundOpen));
            AddBinding(new RawTriggerBinding(kGroup, "closeFund", OnCloseFund));
            // 城市托底基金（真实持仓）：单字符串打包
            // setBackstopPlan = 0/1|triggerPercent|dailyBuyBudget|maxHoldingPercent|takeProfitPercent|dailySellBudget
            AddBinding(new RawTriggerBinding(kGroup, "setBackstopPlan", OnSetBackstopPlan));
            // 公司行动「提议」（第一批 ③ 收敛版）：2 个参数（assetId 字符串 + kind 整数）。
            // 只对自己持有的标的有效，频率闸门与 AI 触发完全相同（见 ExchangeStore.RequestCapitalAction）。
            AddBinding(new RawTriggerBinding(kGroup, "requestCapitalAction", OnRequestCapitalAction));
            // 市民贷款违约拍卖（契约 §二十三 v3.0）：独立按钮入口。
            AddBinding(new RawTriggerBinding(kGroup, "auctionAll", OnAuctionAll));
            AddBinding(new RawTriggerBinding(kGroup, "auctionOne", OnAuctionOne));
            // Citizen loan sliders (contract 23 v3.1): rate % / term days. Also syncs Setting,
            // otherwise the per-tick push would overwrite the change on the next tick.
            AddBinding(new RawTriggerBinding(kGroup, "setLoanRate", OnSetLoanRate));
            AddBinding(new RawTriggerBinding(kGroup, "setLoanTerm", OnSetLoanTerm));
            // Loan approval (contract 23 v3.11): approve one / reject one / approve all pending.
            AddBinding(new RawTriggerBinding(kGroup, "loanApprove", OnLoanApprove));
            AddBinding(new RawTriggerBinding(kGroup, "loanReject", OnLoanReject));
            AddBinding(new RawTriggerBinding(kGroup, "loanApproveAll", OnLoanApproveAll));
            // Loan approval mode switch (contract 23 v3.12): 0 = auto, 1 = player approval.
            AddBinding(new RawTriggerBinding(kGroup, "setLoanApprovalMode", OnSetLoanApprovalMode));
            // Merger approval (contract 24 v3.2): approve one / reject one / approve all pending.
            AddBinding(new RawTriggerBinding(kGroup, "mergerApprove", OnMergerApprove));
            AddBinding(new RawTriggerBinding(kGroup, "mergerReject", OnMergerReject));
            AddBinding(new RawTriggerBinding(kGroup, "mergerApproveAll", OnMergerApproveAll));
        }

        /// <summary>读取触发器里的单个金额参数（缺失/非数 ⇒ 0，由领域层回 invalidAmount）。</summary>
        private static bool TryReadTriggerAmount(IJsonReader reader, out double amount)
        {
            amount = 0d;
            try
            {
                if (reader.GetArgumentsCount() < 1)
                {
                    return false;
                }

                reader.Read(out amount);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Contract 24 v3.2: approve one merger proposal (1 string = proposalId).</summary>
        private static void OnMergerApprove(IJsonReader reader)
        {
            string proposalId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out proposalId);
                }
            }
            catch
            {
                proposalId = string.Empty;
            }

            ExchangeStore.ApproveMerger(proposalId);
        }

        /// <summary>Contract 24 v3.2: reject one merger proposal (1 string = proposalId).</summary>
        private static void OnMergerReject(IJsonReader reader)
        {
            string proposalId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out proposalId);
                }
            }
            catch
            {
                proposalId = string.Empty;
            }

            ExchangeStore.RejectMerger(proposalId);
        }

        /// <summary>Contract 24 v3.2: approve every pending merger proposal.</summary>
        private static void OnMergerApproveAll(IJsonReader reader)
        {
            ExchangeStore.ApproveAllMergers();
        }

        /// <summary>Contract 23 v3.12: switch the loan approval mode (0 = auto, 1 = player).</summary>
        private static void OnSetLoanApprovalMode(IJsonReader reader)
        {
            double value;
            TryReadTriggerAmount(reader, out value);
            int mode = (int)Math.Round(value);
            if (mode < 0) { mode = 0; }
            if (mode > 1) { mode = 1; }

            // Also write the setting, otherwise the per-tick push reverts the change.
            Setting setting = Setting.Current;
            if (setting != null)
            {
                setting.LoanApprovalMode = mode;

                // **必须** ApplyAndSave 持久化（与 ApplyTradingHoursToggle / ApplyFeeChange 同源）。
                // 事故：过去这里只写内存态 ⇒ 设置文件里没有 loanApprovalMode 字段 ⇒ 重进游戏
                // 回到 Auto ⇒ Auto 是"直接放贷、不产生申请单" ⇒ 玩家实测反馈
                // "市银行里没有市民申请贷款（以前有）"。修默认值 + 这里持久化，两者缺一不可。
                try
                {
                    setting.ApplyAndSave();
                }
                catch (Exception exception)
                {
                    Mod.log.Warn("Could not save loan-approval-mode setting: " + exception.Message);
                }
            }

            ExchangeStore.SetCitizenLoanApprovalMode(mode);
        }

        /// <summary>Contract 23 v3.11: approve one loan application (1 string = application id).</summary>
        private static void OnLoanApprove(IJsonReader reader)
        {
            string applicationId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1) { reader.Read(out applicationId); }
            }
            catch { applicationId = string.Empty; }

            ExchangeStore.ApproveLoanApplication(applicationId);
        }

        /// <summary>Contract 23 v3.11: reject one loan application (1 string = application id).</summary>
        private static void OnLoanReject(IJsonReader reader)
        {
            string applicationId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1) { reader.Read(out applicationId); }
            }
            catch { applicationId = string.Empty; }

            ExchangeStore.RejectLoanApplication(applicationId, ExchangeStore.CurrentDayIndex, string.Empty);
        }

        /// <summary>Contract 23 v3.11: approve every pending loan application.</summary>
        private static void OnLoanApproveAll(IJsonReader reader)
        {
            ExchangeStore.ApproveAllLoanApplications(ExchangeStore.CurrentDayIndex);
        }

        /// <summary>Contract 23 v3.1: set the citizen loan interest rate (0-50%).</summary>
        private static void OnSetLoanRate(IJsonReader reader)
        {
            double value;
            TryReadTriggerAmount(reader, out value);
            Setting setting = Setting.Current;
            if (setting != null)
            {
                double safe = value < 0d ? 0d : (value > 50d ? 50d : value);
                setting.LoanInterestPercent = (float)safe;

                // 契约 §二十三 v3.21（**本轮修复 D**）：必须 ApplyAndSave 持久化，
                // 与 setLoanApprovalMode / ApplyFeeChange 同源。
                // 事故：这里此前只写内存 setting ⇒ 重进游戏被设置文件里的旧值覆盖
                // （实测：存档态里 InterestPercent=4 / TermDays=10，而 FinanceExchange.coc 里仍是 12 / 90）。
                // ApplyAndSave 失败只记 warning，不回滚（与其它设置写入路径同口径）。
                try
                {
                    setting.ApplyAndSave();
                }
                catch (Exception exception)
                {
                    Mod.log.Warn("Could not save citizen-loan-rate setting: " + exception.Message);
                }
            }

            ExchangeStore.SetCitizenLoanRate(value);
        }

        /// <summary>Contract 23 v3.1: set the citizen loan term in days (7-720).</summary>
        private static void OnSetLoanTerm(IJsonReader reader)
        {
            double value;
            TryReadTriggerAmount(reader, out value);
            Setting setting = Setting.Current;
            if (setting != null)
            {
                int safe = (int)Math.Round(value);
                if (safe < 7) { safe = 7; }
                if (safe > 720) { safe = 720; }
                setting.LoanTermDays = safe;

                // 契约 §二十三 v3.21（**本轮修复 D**）：同 OnSetLoanRate，期限也必须落盘，
                // 否则玩家设的期限在重启后被设置文件里的旧值悄悄改回去 ✗。
                try
                {
                    setting.ApplyAndSave();
                }
                catch (Exception exception)
                {
                    Mod.log.Warn("Could not save citizen-loan-term setting: " + exception.Message);
                }
            }

            ExchangeStore.SetCitizenLoanTerm(value);
        }

        /// <summary>Contract 23 v3.0: auction every pending disposal.</summary>
        private static void OnAuctionAll(IJsonReader reader)
        {
            ExchangeStore.AuctionAllPending();
        }

        /// <summary>契约 §二十三 v3.0：按市民标识逐个拍卖（1 个 string 参数）。</summary>
        private static void OnAuctionOne(IJsonReader reader)
        {
            string citizenId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out citizenId);
                }
            }
            catch
            {
                citizenId = string.Empty;
            }

            ExchangeStore.AuctionOne(citizenId);
        }

        /// <summary>契约 §二十 v2.11：发行一笔市债券（面值）。</summary>
        private static void OnBondIssue(IJsonReader reader)
        {
            double face;
            TryReadTriggerAmount(reader, out face);
            ExchangeStore.IssueBond(face, ExchangeStore.CurrentDayIndex);
        }

        /// <summary>契约 §二十 v2.11：买入债券（面值）。</summary>
        /// <summary>
        /// 期权买入（0.6.9 之后的新玩法）：assetId + 行权价档位 + 是否认购 + 张数。
        /// 与 locateCompany 那次教训一致：**触发器名必须和界面完全一致**，否则调用被静默丢弃。
        /// </summary>
        /// <summary>
        /// 容错读一个布尔参数：JS 侧可能发 true/false（bool），也可能发 1/0（int）或字符串。
        /// 之前用裸 <c>reader.Read(out bool)</c>，一旦类型不符就抛异常，被 catch 吞掉后
        /// 后面的参数全部读不到 ⇒ "张数必须在 1–100" 这种莫名其妙的下单失败（2026-11-05 实测）。
        /// </summary>
        /// <summary>
        /// 解析期权触发器的打包参数：\`assetId|数值|0/1|张数\`。
        /// 为什么要打包：Cohtml 的 trigger 实测只把前 2 个参数送到 C#，第 3 个起被静默截断。
        /// </summary>
        private static bool TryParsePackedOptionArgs(
            string packed, out string assetId, out double numberArg, out bool isCall, out int contracts)
        {
            assetId = string.Empty;
            numberArg = 0d;
            isCall = true;
            contracts = 0;
            if (string.IsNullOrEmpty(packed))
            {
                return false;
            }

            string[] parts = packed.Split('|');
            if (parts.Length < 3)
            {
                return false;
            }

            assetId = parts[0];
            double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out numberArg);
            int flag;
            int.TryParse(parts[2], out flag);
            isCall = flag != 0;
            if (parts.Length >= 4)
            {
                int.TryParse(parts[3], out contracts);
            }

            return !string.IsNullOrEmpty(assetId);
        }

        private static bool ReadBoolArg(IJsonReader reader)
        {
            // 界面侧按约定把布尔转成 1/0 发送（Cohtml 的 trigger 遇到布尔参数会连同
            // 后续参数一起丢弃），所以这里先按数字读，再退回 bool / 字符串。
            // 顺序与 ReadVisibleFlag 一致：对 Cohtml 传来的数字参数，先读 bool 不可靠。
            try
            {
                int flag;
                reader.Read(out flag);
                return flag != 0;
            }
            catch
            {
            }

            try
            {
                bool value;
                reader.Read(out value);
                return value;
            }
            catch
            {
            }

            try
            {
                string text;
                reader.Read(out text);
                return !string.IsNullOrEmpty(text)
                    && (text == "true" || text == "1" || text == "True");
            }
            catch
            {
            }

            return false;
        }

        /// <summary>容错读一个整数参数（int / double 都接受，四舍五入）。</summary>
        private static int ReadIntArg(IJsonReader reader)
        {
            try
            {
                int value;
                reader.Read(out value);
                return value;
            }
            catch
            {
            }

            try
            {
                double number;
                reader.Read(out number);
                return (int)Math.Round(number);
            }
            catch
            {
            }

            return 0;
        }

        /// <summary>
        /// 容错读一个 double 参数（A009 审查 P3）：与 <see cref="ReadIntArg"/> 同源的两级降级。
        /// RawTriggerBinding 回调跑在 UI 线程，裸 reader.Read 的类型不匹配会逸出异常
        ///（项目在 DisasterUISystem 已认定这会中断当帧整个 UI 更新），资金类入口的
        /// 数值参数一律走容错读。
        /// </summary>
        private static double ReadDoubleArg(IJsonReader reader)
        {
            try
            {
                double value;
                reader.Read(out value);
                return value;
            }
            catch
            {
            }

            try
            {
                int number;
                reader.Read(out number);
                return number;
            }
            catch
            {
            }

            return 0d;
        }

        private static void OnBuyOption(IJsonReader reader)
        {
            string assetId = string.Empty;
            int strikeIndex = -1;
            bool isCall = true;
            int contracts = 0;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }

                // 打包形态：assetId|strikeIndex|isCall|contracts（单个参数，绕开 Cohtml 的参数截断）
                double packedNumber;
                int packedContracts;
                bool packedIsCall;
                string packedAsset;
                if (TryParsePackedOptionArgs(assetId, out packedAsset, out packedNumber, out packedIsCall, out packedContracts))
                {
                    assetId = packedAsset;
                    strikeIndex = (int)System.Math.Round(packedNumber);
                    isCall = packedIsCall;
                    contracts = packedContracts;
                    ModDiagnostics.Info("buyOption: packed args parsed " + packedAsset + " idx=" + strikeIndex
                        + " call=" + isCall + " lots=" + contracts);
                }

                if (reader.GetArgumentsCount() >= 2)
                {
                    // JS 的 number 都是 double：裸 Read(out int) 遇到 2.0 会抛，
                    // 一抛后面三个参数全读不到（实测表现：只有"张数必须在 1–100"）。
                    strikeIndex = ReadIntArg(reader);
                }

                if (reader.GetArgumentsCount() >= 3)
                {
                    isCall = ReadBoolArg(reader);
                }

                if (reader.GetArgumentsCount() >= 4)
                {
                    contracts = ReadIntArg(reader);
                }
            }
            catch
            {
                assetId = string.Empty;
            }

            ModDiagnostics.Info(string.Format(
                "buyOption args: asset={0} strikeIndex={1} isCall={2} contracts={3} count={4}",
                assetId, strikeIndex, isCall, contracts, reader.GetArgumentsCount()));

            // 容错：Cohtml 在某些情况下会把后续参数截断（实测 count=2，布尔参数之后的张数丢失）。
            // 面板的买入按钮语义就是"买 1 张"，所以缺省按 1 张执行，而不是抛一句让人看不懂的错。
            if (contracts <= 0)
            {
                contracts = 1;
                ModDiagnostics.Info("buyOption: contracts missing/0 → default to 1 lot");
            }

            string status = ExchangeStore.BuyOption(assetId, strikeIndex, isCall, contracts);
            ModDiagnostics.Info("buyOption: " + status);
        }

        /// <summary>
        /// 打新申购（T-20261105-036）：assetId + 申购股数（股，不是签）。
        /// 领域层负责按 1000 股/签向下取整、单账户 20 签上限与资金校验；
        /// 前端只传玩家填入的原始股数，避免两边各截一次导致口径不一致。
        /// </summary>
        /// <summary>
        /// 占董事席位（玩法 A）：只有 assetId 一个参数。
        /// 结果通过 ExchangeStore 返回的提示串回给玩家（界面直接显示，不另编文案）。
        /// </summary>
        /// <summary>设分批卖单（玩法 B）：assetId + 目标股数 + 每日成交量占比。</summary>
        /// <summary>设定投（玩法 D）：assetId + 每期金额（0 = 关闭）。</summary>
        /// <summary>接大宗（玩法 C）：assetId 一个参数，接多少由引擎按可接量与现金自动定。</summary>
        /// <summary>买入可转债（玩法 E）：assetId + 面值。</summary>
        private static void OnBuyConvertibleBond(IJsonReader reader)
        {
            string assetId = string.Empty;
            double faceValue = 0d;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }

                if (reader.GetArgumentsCount() >= 2)
                {
                    reader.Read(out faceValue);
                }
            }
            catch
            {
                assetId = string.Empty;
                faceValue = 0d;
            }

            string status = ExchangeStore.BuyConvertibleBond(assetId, faceValue);
            ModDiagnostics.Info("buyConvertibleBond: " + status);
        }

        /// <summary>转股（玩法 E）：assetId + 面值（0 = 全部）。</summary>
        private static void OnConvertBond(IJsonReader reader)
        {
            string assetId = string.Empty;
            double faceValue = 0d;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }

                if (reader.GetArgumentsCount() >= 2)
                {
                    reader.Read(out faceValue);
                }
            }
            catch
            {
                assetId = string.Empty;
                faceValue = 0d;
            }

            string status = ExchangeStore.ConvertBondToShares(assetId, faceValue);
            ModDiagnostics.Info("convertBond: " + status);
        }

        private static void OnAcceptBlockTrade(IJsonReader reader)
        {
            string assetId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }
            }
            catch
            {
                assetId = string.Empty;
            }

            string status = ExchangeStore.AcceptBlockTrade(assetId);
            ModDiagnostics.Info("acceptBlockTrade: " + status);
        }

        private static void OnSetDipPlan(IJsonReader reader)
        {
            string assetId = string.Empty;
            double amountPerCycle = 0d;
            string mode = DipRules.kModeSingle;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }

                if (reader.GetArgumentsCount() >= 2)
                {
                    reader.Read(out amountPerCycle);
                }

                // 第三个参数可选：老前端只传两个参数时走单标的（向后兼容）。
                if (reader.GetArgumentsCount() >= 3)
                {
                    reader.Read(out mode);
                }
            }
            catch
            {
                assetId = string.Empty;
                amountPerCycle = 0d;
                mode = DipRules.kModeSingle;
            }

            string status = ExchangeStore.SetDipPlan(assetId, amountPerCycle, mode);
            ModDiagnostics.Info("setDipPlan: " + status);
        }

        // ===== 基金经理（轻量版）：单字符串打包解析 =====
        // 统一用 InvariantCulture；任何缺失 / 非法段都回落安全值，绝不抛异常。

        private static string ReadPackedString(IJsonReader reader)
        {
            string packed = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out packed);
                }
            }
            catch
            {
                packed = string.Empty;
            }

            return packed ?? string.Empty;
        }

        private static string[] SplitPacked(string packed)
        {
            return string.IsNullOrEmpty(packed) ? new string[0] : packed.Split('|');
        }

        private static int ParsePackedInt(string text, int fallback)
        {
            int value;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }

            return fallback;
        }

        private static double ParsePackedDouble(string text, double fallback)
        {
            double value;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }

            return fallback;
        }

        private static void OnCreateFund(IJsonReader reader)
        {
            string[] parts = SplitPacked(ReadPackedString(reader));
            string name = parts.Length >= 1 ? parts[0] : string.Empty;
            int strategy = parts.Length >= 2 ? ParsePackedInt(parts[1], 0) : 0;
            double seed = parts.Length >= 3 ? ParsePackedDouble(parts[2], 0d) : 0d;
            double mgmtPercent = parts.Length >= 4 ? ParsePackedDouble(parts[3], 1d) : 1d;

            string status = ExchangeStore.CreateFund(name, strategy, seed, mgmtPercent);
            ModDiagnostics.Info("createFund: " + status);
        }

        private static void OnSubscribeFund(IJsonReader reader)
        {
            string[] parts = SplitPacked(ReadPackedString(reader));
            string fundId = parts.Length >= 1 ? parts[0] : string.Empty;
            double amount = parts.Length >= 2 ? ParsePackedDouble(parts[1], 0d) : 0d;

            string status = ExchangeStore.SubscribeFundPlayer(fundId, amount);
            ModDiagnostics.Info("subscribeFund: " + status);
        }

        private static void OnRedeemFund(IJsonReader reader)
        {
            string[] parts = SplitPacked(ReadPackedString(reader));
            string fundId = parts.Length >= 1 ? parts[0] : string.Empty;
            double amount = parts.Length >= 2 ? ParsePackedDouble(parts[1], 0d) : 0d;

            string status = ExchangeStore.RedeemFundPlayer(fundId, amount);
            ModDiagnostics.Info("redeemFund: " + status);
        }

        private static void OnSetFundOpen(IJsonReader reader)
        {
            string[] parts = SplitPacked(ReadPackedString(reader));
            string fundId = parts.Length >= 1 ? parts[0] : string.Empty;
            bool open = false;
            if (parts.Length >= 2)
            {
                string flag = parts[1];
                open = flag == "1" || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase);
            }

            string status = ExchangeStore.SetFundOpen(fundId, open);
            ModDiagnostics.Info("setFundOpen: " + status);
        }

        private static void OnCloseFund(IJsonReader reader)
        {
            string fundId = ReadPackedString(reader);

            string status = ExchangeStore.CloseFund(fundId);
            ModDiagnostics.Info("closeFund: " + status);
        }

        private static void OnSetBackstopPlan(IJsonReader reader)
        {
            string[] parts = SplitPacked(ReadPackedString(reader));
            bool enabled = false;
            if (parts.Length >= 1)
            {
                enabled = parts[0] == "1"
                    || string.Equals(parts[0], "true", StringComparison.OrdinalIgnoreCase);
            }

            double trigger = parts.Length >= 2
                ? ParsePackedDouble(parts[1], BackstopFundRules.kDefaultTriggerPercent)
                : BackstopFundRules.kDefaultTriggerPercent;
            double dailyBuy = parts.Length >= 3
                ? ParsePackedDouble(parts[2], BackstopFundRules.kDefaultDailyBuyBudget)
                : BackstopFundRules.kDefaultDailyBuyBudget;
            double maxHolding = parts.Length >= 4
                ? ParsePackedDouble(parts[3], BackstopFundRules.kDefaultMaxHoldingPercent)
                : BackstopFundRules.kDefaultMaxHoldingPercent;
            double takeProfit = parts.Length >= 5
                ? ParsePackedDouble(parts[4], BackstopFundRules.kDefaultTakeProfitPercent)
                : BackstopFundRules.kDefaultTakeProfitPercent;
            double dailySell = parts.Length >= 6
                ? ParsePackedDouble(parts[5], BackstopFundRules.kDefaultDailySellBudget)
                : BackstopFundRules.kDefaultDailySellBudget;

            string status;
            bool ok = ExchangeStore.SetBackstopPlan(
                enabled, trigger, dailyBuy, maxHolding, takeProfit, dailySell, out status);
            ModDiagnostics.Info("setBackstopPlan ok=" + ok + " status=" + status);
        }

        private static void OnSetSellPlan(IJsonReader reader)
        {
            string assetId = string.Empty;
            int targetShares = 0;
            double dayCapPercent = 0d;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }

                if (reader.GetArgumentsCount() >= 2)
                {
                    reader.Read(out targetShares);
                }

                if (reader.GetArgumentsCount() >= 3)
                {
                    reader.Read(out dayCapPercent);
                }
            }
            catch
            {
                assetId = string.Empty;
                targetShares = 0;
                dayCapPercent = 0d;
            }

            string status = ExchangeStore.SetSellPlan(assetId, targetShares, dayCapPercent);
            ModDiagnostics.Info("setSellPlan: " + status);
        }

        /// <summary>取消分批卖单（玩法 B）：assetId 一个参数。</summary>
        private static void OnCancelSellPlan(IJsonReader reader)
        {
            string assetId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }
            }
            catch
            {
                assetId = string.Empty;
            }

            string status = ExchangeStore.CancelSellPlan(assetId);
            ModDiagnostics.Info("cancelSellPlan: " + status);
        }

        private static void OnClaimDirectorSeat(IJsonReader reader)
        {
            string assetId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }
            }
            catch
            {
                assetId = string.Empty;
            }

            string status = ExchangeStore.ClaimDirectorSeat(assetId);
            ModDiagnostics.Info("claimDirectorSeat: " + status);
        }

        /// <summary>举旗否决（玩法 A）：消耗一次配额，声明该标的下一次资本动作被拦下。</summary>
        private static void OnArmDirectorVeto(IJsonReader reader)
        {
            string assetId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }
            }
            catch
            {
                assetId = string.Empty;
            }

            string status = ExchangeStore.ArmDirectorVeto(assetId);
            ModDiagnostics.Info("armDirectorVeto: " + status);
        }

        private static void OnSubscribeIpo(IJsonReader reader)
        {
            string assetId = string.Empty;
            int shareCount = 0;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }

                if (reader.GetArgumentsCount() >= 2)
                {
                    reader.Read(out shareCount);
                }
            }
            catch
            {
                assetId = string.Empty;
                shareCount = 0;
            }

            string status = ExchangeStore.SubscribeIpo(assetId, shareCount);
            ModDiagnostics.Info("subscribeIpo: " + status);
        }

        /// <summary>期权平仓：assetId + 行权价数值 + 是否认购 + 张数（见 bindings.ts 的约定）。</summary>
        private static void OnCloseOption(IJsonReader reader)
        {
            string assetId = string.Empty;
            double strike = 0d;
            bool isCall = true;
            int contracts = 0;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }

                double packedNumber;
                int packedContracts;
                bool packedIsCall;
                string packedAsset;
                if (TryParsePackedOptionArgs(assetId, out packedAsset, out packedNumber, out packedIsCall, out packedContracts))
                {
                    assetId = packedAsset;
                    strike = packedNumber;
                    isCall = packedIsCall;
                    contracts = packedContracts;
                    ModDiagnostics.Info("closeOption: packed args parsed " + packedAsset + " strike=" + strike
                        + " call=" + isCall + " lots=" + contracts);
                }

                if (reader.GetArgumentsCount() >= 2)
                {
                    try
                    {
                        reader.Read(out strike);
                    }
                    catch
                    {
                        strike = ReadIntArg(reader);
                    }
                }

                if (reader.GetArgumentsCount() >= 3)
                {
                    isCall = ReadBoolArg(reader);
                }

                if (reader.GetArgumentsCount() >= 4)
                {
                    contracts = ReadIntArg(reader);
                }
            }
            catch
            {
                assetId = string.Empty;
            }

            ModDiagnostics.Info(string.Format(
                "closeOption args: asset={0} strike={1} isCall={2} contracts={3} count={4}",
                assetId, strike, isCall, contracts, reader.GetArgumentsCount()));

            string status = ExchangeStore.SellOption(assetId, strike, isCall, contracts);
            ModDiagnostics.Info("closeOption: " + status);
        }

        private static void OnBondBuy(IJsonReader reader)
        {
            double face;
            TryReadTriggerAmount(reader, out face);
            ExchangeStore.BuyBond(face);
        }

        /// <summary>契约 §二十 v2.11：卖出债券（面值）。</summary>
        private static void OnBondSell(IJsonReader reader)
        {
            double face;
            TryReadTriggerAmount(reader, out face);
            ExchangeStore.SellBond(face);
        }

        /// <summary>
        /// 公司行动「提议」（第一批 ③ 收敛版）：1 个 assetId 字符串 + 1 个 kind 整数。
        /// 界面是"提议"，落地路径与 AI 触发完全相同；被拒原因写进诊断日志，界面下次刷新能看到公告。
        /// </summary>
        private static void OnRequestCapitalAction(IJsonReader reader)
        {
            string assetId = string.Empty;
            int kind = 0;
            double fractionPercent = 0d;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out assetId);
                }

                if (reader.GetArgumentsCount() >= 2)
                {
                    reader.Read(out kind);
                }

                if (reader.GetArgumentsCount() >= 3)
                {
                    reader.Read(out fractionPercent);
                }
            }
            catch
            {
                assetId = string.Empty;
            }

            string status;
            ExchangeStore.RequestCapitalAction(assetId, kind, fractionPercent, out status);
            ModDiagnostics.Info("requestCapitalAction: " + status);
        }

        /// <summary>契约 §十八 v2.6：存款（金额 &gt; 0）。</summary>
        private static void OnBankDeposit(IJsonReader reader)
        {
            double amount;
            TryReadTriggerAmount(reader, out amount);
            ExchangeStore.BankDeposit(amount);
        }

        /// <summary>契约 §十八 v2.6：取款。</summary>
        private static void OnBankWithdraw(IJsonReader reader)
        {
            double amount;
            TryReadTriggerAmount(reader, out amount);
            ExchangeStore.BankWithdraw(amount);
        }

        /// <summary>契约 §十八 v2.6：借款（受授信额度限制）。</summary>
        private static void OnBankBorrow(IJsonReader reader)
        {
            double amount;
            TryReadTriggerAmount(reader, out amount);
            ExchangeStore.BankBorrow(amount);
        }

        /// <summary>契约 §十八 v2.6：还款。</summary>
        private static void OnBankRepay(IJsonReader reader)
        {
            double amount;
            TryReadTriggerAmount(reader, out amount);
            ExchangeStore.BankRepay(amount);
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();

            // ===== 契约 §八 v1.3：界面拍**也**推时钟（只补空缺，绝不覆盖模拟拍）=====
            // 原因（玩家反馈「交易无法连接游戏时钟」）：时钟原先只在 GameSimulation 拍推入，
            // 而**暂停**时该拍不走 —— 玩家一按暂停打开面板，面板就长期显示
            // 「未连接游戏时钟（交易时段限制暂不生效）」，集合竞价条也整块变成"未启用"。
            // UIUpdate 拍在暂停时照常运行，因此这里是"暂停也必须有可用时钟"的唯一可靠时机。
            // `fillGapOnly: true` ⇒ 领域层已有时钟时直接返回：模拟拍永远是权威来源，
            // 界面拍不会用自己的（可能的推算）值把精确时钟写坏。
            ExchangeClockBridge.PushClock(m_TimeSystem, true);

            // 显示模式：每 tick 同步设置（设置页里改也会立刻反映），与快照的 revision 节流无关。
            // 只在**值真的变化**时才推给界面：旧实现每帧无条件 Update 两次 ⇒ 每帧两次 Cohtml 编组。
            Setting currentSetting = Setting.Current;
            bool smallWindow = currentSetting != null && currentSetting.SmallWindowMode;
            int uiScale = currentSetting != null ? currentSetting.UiScalePercent : 100;
            bool onboardingCompleted = currentSetting != null && currentSetting.OnboardingCompleted;
            bool fundOnboardingCompleted = currentSetting != null && currentSetting.FundOnboardingCompleted;
            if (smallWindow != m_LastSmallWindow)
            {
                m_LastSmallWindow = smallWindow;
                m_SmallWindowBinding.Update(smallWindow);
            }

            if (uiScale != m_LastUiScale)
            {
                m_LastUiScale = uiScale;
                m_UiScaleBinding.Update(uiScale);
            }

            if (onboardingCompleted != m_LastOnboardingCompleted)
            {
                m_LastOnboardingCompleted = onboardingCompleted;
                m_OnboardingCompletedBinding.Update(onboardingCompleted);
            }

            if (fundOnboardingCompleted != m_LastFundOnboardingCompleted)
            {
                m_LastFundOnboardingCompleted = fundOnboardingCompleted;
                m_FundOnboardingCompletedBinding.Update(fundOnboardingCompleted);
            }

            // 没有任何界面在消费快照时**不重建**：一次重建 ≈ 69 KB 分配 + 532 键编组，按 revision 触发、
            // 频率随游戏速度上升 ⇒ 累积成 GC 峰值（玩家报的间歇性卡顿）。
            // 消费者 = 主面板自己 + 附加模组「金融监管」面板（并购页 / 市民持仓卡读主快照）；
            // 可见性由界面挂载/卸载时上报，变为可见时对应 Set* 会 bump 一次 revision 立刻补推。
            if (!ExchangeStore.SnapshotConsumersVisible)
            {
                return;
            }

            int revision = ExchangeStore.Revision;
            if (revision == m_LastRevision)
            {
                return;
            }

            m_LastRevision = revision;
            m_SnapshotBinding.Update(ExchangeStore.BuildSnapshot());
        }

        /// <summary>
        /// 界面上报「面板是否可见」。不可见时 UI 系统不再重建快照，
        /// 这是消除「按 revision 反复重建 69 KB 快照」这条周期性开销的开关。
        /// 参数容错：bool / int(0/1) / 字符串都接受（Cohtml 的参数类型不总是如预期）。
        /// </summary>
        /// <summary>容错读「可见性」参数：bool / int(0/1) / 字符串都接受（Cohtml 的参数类型不总是如预期）。</summary>
        private static bool ReadVisibleFlag(IJsonReader reader)
        {
            bool visible = false;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    int flag;
                    try
                    {
                        reader.Read(out flag);
                        visible = flag != 0;
                    }
                    catch
                    {
                        bool b;
                        reader.Read(out b);
                        visible = b;
                    }
                }
            }
            catch
            {
                visible = false;
            }

            return visible;
        }

        private static void OnSetPanelVisible(IJsonReader reader)
        {
            bool visible = ReadVisibleFlag(reader);
            ExchangeStore.SetPanelVisible(visible);
            ModDiagnostics.InfoAlways("panelVisible=" + visible);
        }

        /// <summary>附加模组「金融监管」面板的可见性上报（与主面板并列，互不覆盖）。</summary>
        private static void OnSetExternalPanelVisible(IJsonReader reader)
        {
            bool visible = ReadVisibleFlag(reader);
            ExchangeStore.SetExternalPanelVisible(visible);
            ModDiagnostics.InfoAlways("externalPanelVisible=" + visible);
        }

        private void OnPlaceOrder(IJsonReader reader)
        {
            // 记录实际收到的参数个数：JS 与 C# 的触发器配对一旦错位，
            // 这里能第一时间看出来（例如只收到 1 个参数或 0 个）。
            int argumentCount = reader.GetArgumentsCount();
            ModDiagnostics.Info("OnPlaceOrder invoked, argumentCount=" + argumentCount);

            if (argumentCount < 5)
            {
                ExchangeStore.ReportMessage("Order rejected: incomplete request");
                return;
            }

            string assetId;
            string side;
            int quantity;
            double leverage;
            double limitPrice;

            // A009 审查（P3）：裸 reader.Read 遇类型不匹配会把异常逸出 UI 线程，
            // 资金类入口的数值参数一律容错读（见 ReadDoubleArg 注释）。
            reader.Read(out assetId);
            reader.Read(out side);
            quantity = ReadIntArg(reader);
            leverage = ReadDoubleArg(reader);
            limitPrice = ReadDoubleArg(reader);

            OrderRequest request = new OrderRequest();
            request.AssetId = assetId;
            request.Side = string.Equals(side, "short", System.StringComparison.OrdinalIgnoreCase)
                ? OrderSide.Short
                : OrderSide.Long;
            request.Quantity = quantity;
            request.Leverage = leverage;
            request.LimitPrice = limitPrice;

            Setting setting = Setting.Current;
            double maxLeverage = setting == null ? 20d : setting.MaxLeverage;

            ExchangeStore.SyncExternalCash(PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem));
            double walletDelta;
            string error;
            if (!ExchangeStore.PlaceOrder(request, maxLeverage, out walletDelta, out error))
            {
                ExchangeStore.ReportMessage("Order rejected: " + error);
                return;
            }

            if (!PlayerMoneyBridge.ApplyDelta(EntityManager, m_CitySystem, walletDelta))
            {
                ExchangeStore.ReportMessage("Order rejected: player money is unavailable");
            }

            SaveNow();
        }

        /// <summary>
        /// 交易动作后立即落盘。
        /// 运行时系统每个行情 tick 也会保存（约 15 秒一次），这里再补一次，
        /// 保证刚下的单不会因为在下一次 tick 之前退出游戏而丢失。
        /// </summary>
        private static void SaveNow()
        {
            ExchangePersistence.Save(ExchangeStore.CityName, ExchangeStore.ExportState());
        }

        /// <summary>
        /// 集合竞价 / 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md §三 / §五）。
        ///
        /// 参数与 <see cref="OnPlaceOrder"/> 完全一致（主仓与期货共用一条通道）。
        /// **不走 PlayerMoneyBridge**：挂单只是**冻结保证金**（可用保证金减少），
        /// 玩家的货币并没有离开钱包；真正扣钱发生在 09:30 开盘撮合成交那一刻
        /// （领域层会把 walletDelta 累进 s_PendingWalletDelta，由运行时系统统一结算）。
        /// </summary>
        private static void OnPlaceAuctionOrder(IJsonReader reader)
        {
            int argumentCount = reader.GetArgumentsCount();
            ModDiagnostics.Info("OnPlaceAuctionOrder invoked, argumentCount=" + argumentCount);

            if (argumentCount < 5)
            {
                ExchangeStore.ReportMessage("Auction order rejected: incomplete request");
                return;
            }

            string assetId;
            string side;
            int quantity;
            double leverage;
            double limitPrice;

            reader.Read(out assetId);
            reader.Read(out side);
            quantity = ReadIntArg(reader);
            leverage = ReadDoubleArg(reader);
            limitPrice = ReadDoubleArg(reader);

            OrderRequest request = new OrderRequest();
            request.AssetId = assetId;
            request.Side = string.Equals(side, "short", System.StringComparison.OrdinalIgnoreCase)
                ? OrderSide.Short
                : OrderSide.Long;
            request.Quantity = quantity;
            request.Leverage = leverage;
            request.LimitPrice = limitPrice;

            Setting setting = Setting.Current;
            double maxLeverage = setting == null ? 20d : setting.MaxLeverage;

            string error;
            if (!ExchangeStore.PlaceAuctionOrder(request, maxLeverage, out error))
            {
                ExchangeStore.ReportMessage("Auction order rejected: " + error);
                return;
            }

            SaveNow();
        }

        /// <summary>
        /// 挂一笔**平仓竞价单 / 隔夜平仓单**（3 个参数：positionId / quantity / limitPrice）。
        ///
        /// 与 <see cref="OnPlaceAuctionOrder"/> 的差别：
        /// * 冻结的是**持仓数量**（不冻结资金），因此同样**不走 PlayerMoneyBridge**；
        /// * `limitPrice` = 0 表示市价平仓单（只在 09:20 前允许）；
        /// * 成交发生在 09:30 开盘撮合（或盘中触及），那时才释放保证金、结算盈亏并回款。
        /// 撤单复用 <see cref="OnCancelAuctionOrder"/>（同一队列、同一 09:20 撤单窗口）。
        /// </summary>
        private static void OnPlaceCloseAuctionOrder(IJsonReader reader)
        {
            int argumentCount = reader.GetArgumentsCount();
            ModDiagnostics.Info("OnPlaceCloseAuctionOrder invoked, argumentCount=" + argumentCount);

            if (argumentCount < 3)
            {
                ExchangeStore.ReportMessage("Close auction order rejected: incomplete request");
                return;
            }

            string positionId;
            int quantity;
            double limitPrice;
            reader.Read(out positionId);
            quantity = ReadIntArg(reader);
            limitPrice = ReadDoubleArg(reader);

            string error;
            if (!ExchangeStore.PlaceCloseAuctionOrder(positionId, quantity, limitPrice, out error))
            {
                ExchangeStore.ReportMessage("Close auction order rejected: " + error);
                return;
            }

            SaveNow();
        }

        /// <summary>撤单（只有 09:15–09:20 / 隔夜窗口可撤，领域层给出拒绝原因）。</summary>
        private static void OnCancelAuctionOrder(IJsonReader reader)
        {
            string orderId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out orderId);
                }
            }
            catch
            {
                orderId = string.Empty;
            }

            string error;
            if (!ExchangeStore.CancelAuctionOrder(orderId, out error))
            {
                ExchangeStore.ReportMessage("Cancel rejected: " + error);
                return;
            }

            SaveNow();
        }

        /// <summary>
        /// 撤销一笔玩家自己的涨跌停封单（1 个 string = orderId）。
        /// 时间限制（09:20–09:30 不可撤）由领域层统一裁决，界面只如实显示拒绝原因。
        /// </summary>
        private static void OnCancelSealedOrder(IJsonReader reader)
        {
            string orderId = string.Empty;
            try
            {
                if (reader.GetArgumentsCount() >= 1)
                {
                    reader.Read(out orderId);
                }
            }
            catch
            {
                orderId = string.Empty;
            }

            string error;
            if (!ExchangeStore.CancelSealedOrder(orderId, out error))
            {
                ExchangeStore.ReportMessage("Cancel rejected: " + error);
                return;
            }

            SaveNow();
        }

        private void OnClosePosition(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 2)
            {
                ExchangeStore.ReportMessage("Close rejected: incomplete request");
                return;
            }

            string positionId;
            int quantity;
            reader.Read(out positionId);
            quantity = ReadIntArg(reader);

            string error;
            ExchangeStore.SyncExternalCash(PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem));
            long closeBefore = PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem);
            double walletDelta;
            if (!ExchangeStore.ClosePosition(positionId, quantity, out walletDelta, out error))
            {
                ExchangeStore.ReportMessage("Close rejected: " + error);
                return;
            }

            bool closeApplied = PlayerMoneyBridge.ApplyDelta(EntityManager, m_CitySystem, walletDelta);
            long closeAfter = PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem);
            Mod.log.Info(string.Format(
                "ClosePosition delta={0:0.0000} applied={1} money {2} -> {3} unlimited={4}",
                walletDelta,
                closeApplied,
                closeBefore,
                closeAfter,
                PlayerMoneyBridge.IsUnlimited(EntityManager, m_CitySystem)));

            if (!closeApplied)
            {
                ExchangeStore.ReportMessage("Close warning: player money is unavailable");
            }

            SaveNow();
        }

        private void OnCloseAll(IJsonReader reader)
        {
            string error;
            ExchangeStore.SyncExternalCash(PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem));
            long closeBefore = PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem);
            double walletDelta;
            if (!ExchangeStore.CloseAll(out walletDelta, out error))
            {
                ExchangeStore.ReportMessage("Close rejected: " + error);
                return;
            }

            bool closeApplied = PlayerMoneyBridge.ApplyDelta(EntityManager, m_CitySystem, walletDelta);
            long closeAfter = PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem);
            Mod.log.Info(string.Format(
                "CloseAll delta={0:0.0000} applied={1} money {2} -> {3} unlimited={4}",
                walletDelta,
                closeApplied,
                closeBefore,
                closeAfter,
                PlayerMoneyBridge.IsUnlimited(EntityManager, m_CitySystem)));

            if (!closeApplied)
            {
                ExchangeStore.ReportMessage("Close warning: player money is unavailable");
            }

            // A009 审查（P5）：一键全平与其余 6 个交易入口（OnPlaceOrder / OnPlaceAuctionOrder /
            // OnPlaceCloseAuctionOrder / OnCancelAuctionOrder / OnCancelSealedOrder / OnClosePosition）
            // 保持一致 —— 全平后立即落盘，否则在下一次逐拍自动保存前强杀进程会让
            // 持仓复活而钱包侧已经被 ApplyDelta 动过。
            SaveNow();
        }

        private static void OnSetPaused(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 1)
            {
                return;
            }

            bool paused;
            paused = ReadBoolArg(reader);
            ExchangeStore.SetPaused(paused);
        }

        /// <summary>
        /// 在面板内直接调整**市民**交易手续费率（%）：面板「资金」页签的「文本框 + 确定」提交。
        ///
        /// 分工（刻意这样切）：
        ///   · **范围（0 ~ 2%）与非法值的判断只在领域层**
        ///     （<see cref="ExchangeStore.TrySetCitizenFeePercent"/>）；界面层不另写一份夹取逻辑，
        ///     避免两处数字漂移；
        ///   · 这里只负责：写 `Setting.CitizenFeePercent`（设置文件是唯一真源）＋
        ///     `ApplyAndSave()` 持久化 ＋ 立即下发领域层。
        ///
        /// 被拒绝时**不写设置、不推高 Revision**：输入框继续显示原值，行内红字由 JS 侧负责。
        ///
        /// 玩家自己的下单手续费**固定为 0**（玩家要求），**没有**对应的触发器：
        /// 界面上那一行是只读展示，写死了也改不动，避免出现"面板能改、成交却不收"的假开关。
        /// 印花税 / 过户费不走这条链路。
        /// </summary>
        private static void OnSetCitizenFee(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 1)
            {
                return;
            }

            double percent;
            percent = ReadDoubleArg(reader);

            Setting setting = Setting.Current;
            if (setting == null)
            {
                return;
            }

            if (!ExchangeStore.TrySetCitizenFeePercent(percent))
            {
                ExchangeStore.ReportMessage(string.Format(
                    "市民手续费被拒绝：只接受 0 ~ {0:0.##}%（收到 {1}）",
                    ExchangeStore.MaxCitizenFeePercent,
                    percent));
                return;
            }

            // 存进设置：读档 / 重启后 BuildOptions() 会把同一个值再推回领域层。
            setting.CitizenFeePercent = (float)ExchangeStore.CitizenFeePercent;
            ApplyFeeChange(setting);
        }

        private static void ApplyFeeChange(Setting setting)        {
            try
            {
                // ApplyAndSave 来自 Game.Settings.Setting 基类，
                // 面板内的调整因此也会像设置页一样被持久化。
                setting.ApplyAndSave();
            }
            catch (Exception exception)
            {
                Mod.log.Warn("Could not save fee settings: " + exception.Message);
            }

            // 立即生效，不必等下一个行情 tick 重新读取设置。
            ExchangeStore.SetOptions(setting.BuildOptions());
            // 文案按**实际生效口径**写：玩家手续费固定 0（读设置里的历史字段会显示过期值），
            // 市民费率显示真正写进领域层的那个值。
            ExchangeStore.ReportMessage(string.Format(
                "手续费已更新：玩家 0.00%（固定）/ 市民 {0:0.00}%",
                ExchangeStore.CitizenFeePercent));
        }

        /// <summary>
        /// 面板内一键切换「规定时段 ↔ 不限时段」（主模组面板的触发器入口）。
        /// 与附加模组共用**同一个写入口** <see cref="ExchangeStore.SetTradingHoursEnabled"/>。
        /// </summary>
        private static void OnSetTradingHours(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 1)
            {
                return;
            }

            bool enabled;
            enabled = ReadBoolArg(reader);

            ExchangeStore.SetTradingHoursEnabled(enabled);
        }

        /// <summary>
        /// 「一键切换交易时段」的**唯一**写入口（契约 §八 v1.1）：写 `Setting.Current.EnableTradingHours`
        /// ＋ `ApplyAndSave()` 持久化 ＋ 立即推进领域层。
        ///
        /// 主模组面板与附加模组 ExchangeExtension 的监管面板都走这里 ⇒
        /// 面板与设置页**同一个对象、同一个字段**，结构上不可能不一致。
        /// `ApplyAndSave` 失败只记 warning，**不回滚**玩家的操作（内存态已切换）。
        /// **强平例外不受影响**：切换只影响 `PlaceOrder`/`ClosePosition`/`CloseAll` 三个入口。
        /// </summary>
        private static bool ApplyTradingHoursToggle(bool enabled)
        {
            Setting setting = Setting.Current;
            if (setting == null)
            {
                return false;
            }

            setting.EnableTradingHours = enabled;

            try
            {
                setting.ApplyAndSave();
            }
            catch (Exception exception)
            {
                Mod.log.Warn("Could not save trading-hours setting: " + exception.Message);
            }

            // 立即生效（不必等下一个 tick）。
            ExchangeStore.SetTradingSessions(setting.BuildTradingSession());
            ExchangeStore.ReportMessage(TradingSessionRules.ToggleLabel(
                setting.EnableTradingHours, setting.CloseOnWeekends));
            return true;
        }

        /// <summary>
        /// 面板显示模式切换：`false` = 全屏，`true` = 小窗口（整体等比缩放）。
        ///
        /// 与 <c>setTradingHours</c> / <c>setMarketEventMode</c> 完全同源：
        /// 写 <c>Setting.Current</c> + <c>ApplyAndSave()</c> 持久化（重进游戏保持），
        /// 然后**立即**更新值绑定，面板不等下一个 tick 就能切换。
        /// 这是纯界面偏好，不触碰领域层任何规则。
        /// </summary>
        private void OnSetSmallWindowMode(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 1)
            {
                return;
            }

            bool enabled;
            enabled = ReadBoolArg(reader);

            Setting setting = Setting.Current;
            if (setting != null)
            {
                setting.SmallWindowMode = enabled;
                try
                {
                    setting.ApplyAndSave();
                }
                catch (Exception exception)
                {
                    Mod.log.Warn("Could not save small-window mode: " + exception.Message);
                }
            }

            m_SmallWindowBinding.Update(enabled);
            ExchangeStore.ReportMessage(enabled ? "面板：小窗口模式" : "面板：全屏模式");
        }

        private void OnSetOnboardingCompleted(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 1)
            {
                return;
            }

            bool completed = ReadBoolArg(reader);
            Setting setting = Setting.Current;
            if (setting != null)
            {
                setting.OnboardingCompleted = completed;
                try
                {
                    setting.ApplyAndSave();
                }
                catch (Exception exception)
                {
                    Mod.log.Warn("Could not save onboarding state: " + exception.Message);
                }
            }

            m_LastOnboardingCompleted = completed;
            m_OnboardingCompletedBinding.Update(completed);
        }

        private void OnSetFundOnboardingCompleted(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 1)
            {
                return;
            }

            bool completed = ReadBoolArg(reader);
            Setting setting = Setting.Current;
            if (setting != null)
            {
                setting.FundOnboardingCompleted = completed;
                try
                {
                    setting.ApplyAndSave();
                }
                catch (Exception exception)
                {
                    Mod.log.Warn("Could not save fund onboarding state: " + exception.Message);
                }
            }

            m_LastFundOnboardingCompleted = completed;
            m_FundOnboardingCompletedBinding.Update(completed);
        }

        /// <summary>
        /// 突发事件模式三态切换（契约 §十 v1.4）：`off` / `random` / `manual`。
        ///
        /// **必须同时写设置页**：运行时的 `FinanceExchangeRuntimeSystem` 每个 session 都会用
        /// `Setting.MarketEventMode` 覆盖领域层模式，只调 `ConfigureMarketEvents` 会被下一次
        /// 推送打回去（表现为"点了模式按钮又弹回原值"）。因此这里与 `setCitizenFee` /
        /// `setTradingHours` 完全同源：写 `Setting.Current` + `ApplyAndSave()` 持久化 + 立即生效。
        /// </summary>
        private static void OnSetMarketEventMode(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 1)
            {
                return;
            }

            string mode;
            reader.Read(out mode);
            string normalized = MarketEventMode.Normalize(mode);

            Setting setting = Setting.Current;
            double probability = setting == null ? 0.15d : setting.MarketEventProbability;
            if (setting != null)
            {
                setting.MarketEventMode = normalized;
                try
                {
                    setting.ApplyAndSave();
                }
                catch (Exception exception)
                {
                    Mod.log.Warn("Could not save market-event mode: " + exception.Message);
                }
            }

            // 立即生效，不必等下一个 tick。
            ExchangeStore.ConfigureMarketEvents(normalized, probability);
            ExchangeStore.ReportMessage("突发事件模式：" + MarketEventModeLabel(normalized));
        }

        /// <summary>
        /// 手动触发一个突发事件（仅界面在「玩家控制」模式下提供入口）。
        /// 规则完全交给领域层 `ExchangeStore.TriggerMarketEvent`（未知 id / 缺目标 / 超上限
        /// 都会被它拒绝并写入状态文案），这里只负责把参数与**当前游戏日**传进去。
        /// </summary>
        private static void OnTriggerMarketEvent(IJsonReader reader)
        {
            int argumentCount = reader.GetArgumentsCount();
            ModDiagnostics.Info("OnTriggerMarketEvent invoked, argumentCount=" + argumentCount);
            if (argumentCount < 2)
            {
                ExchangeStore.ReportMessage("突发事件触发失败：参数不完整");
                return;
            }

            string eventId;
            string targetAssetId;
            reader.Read(out eventId);
            reader.Read(out targetAssetId);

            ExchangeStore.TriggerMarketEvent(
                eventId,
                targetAssetId == null ? string.Empty : targetAssetId,
                ExchangeStore.CurrentDayIndex);
        }

        /// <summary>
        /// 玩家手动触发一个**大盘级**突发事件（v0.6.3 玩家要求：「大盘级事件改为只由玩家触发」）。
        ///
        /// 界面入口：事件页签顶部的「触发大盘事件」按钮。
        /// 抽取（大盘目录 8 条按权重）+ 装配 + 施加**全部**在领域层
        /// `ExchangeStore.TriggerMarketWideEvent`（含 64 上限 / ±50% 叠加夹子 / 无去重 /
        /// 自由市场利空 ×2 / 状态提示），这里只把**当前游戏日**传进去
        /// （与 <see cref="OnTriggerMarketEvent"/> 同一来源，保证与 tick 推进同一天的日份额）。
        /// </summary>
        private static void OnTriggerMarketWideEvent(IJsonReader reader)
        {
            ModDiagnostics.Info("OnTriggerMarketWideEvent invoked");
            ExchangeStore.TriggerMarketWideEvent(ExchangeStore.CurrentDayIndex);
        }

        /// <summary>模式的中文文案（状态栏与界面显示同一套）。</summary>
        private static string MarketEventModeLabel(string mode)
        {
            if (string.Equals(mode, MarketEventMode.Off, StringComparison.Ordinal))
            {
                return "关闭";
            }

            if (string.Equals(mode, MarketEventMode.Manual, StringComparison.Ordinal))
            {
                return "玩家控制";
            }

            return "随机发生";
        }

        /// <summary>
        /// 界面切换标的时调用。K 线数据量较大，只对选中的标的输出。
        /// </summary>
        private static void OnSelectAsset(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 1)
            {
                return;
            }

            string assetId;
            reader.Read(out assetId);
            ExchangeStore.SetSelectedAsset(assetId);
        }

        /// <summary>
        /// 升级证券交易所。升级费用取自 CS1 的交易所升级表，
        /// 成功升级后从玩家货币中扣除。
        /// </summary>
        private void OnUpgradeExchange(IJsonReader reader)
        {
            ExchangeStore.SyncExternalCash(PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem));

            double cost;
            string error;
            if (!ExchangeStore.UpgradeExchange(out cost, out error))
            {
                ExchangeStore.ReportMessage("交易所升级失败：" + error);
                return;
            }

            if (cost > 0d && !PlayerMoneyBridge.ApplyDelta(EntityManager, m_CitySystem, -cost))
            {
                ExchangeStore.ReportMessage("交易所已升级，但玩家货币不可用，升级费用未扣除");
                return;
            }

            ExchangeStore.SyncExternalCash(PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem));
            // 货币符号取 ExchangeStore.CurrencySymbol（C# 侧单一来源），与界面格式保持一致：
            // 符号紧跟数字，中间不留空格。
            ExchangeStore.ReportMessage(
                "证券交易所已升级，升级费用 " + ExchangeStore.CurrencySymbol + cost.ToString("0"));
        }
    }
}
