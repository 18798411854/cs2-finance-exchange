using Colossal.UI.Binding;
using FinanceExchange.Domain;
using System.Collections.Generic;

namespace FinanceExchange
{
    internal sealed class ExchangeSnapshotWriter : IWriter<ExchangeSnapshot>
    {
        public void Write(IJsonWriter writer, ExchangeSnapshot snapshot)
        {
            if (snapshot == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("FinanceExchange.ExchangeSnapshot");
            writer.PropertyName("revision");
            writer.Write(snapshot.Revision);
            writer.PropertyName("cityName");
            writer.Write(snapshot.CityName);
            writer.PropertyName("isPaused");
            writer.Write(snapshot.IsPaused);
            writer.PropertyName("marketOpen");
            writer.Write(snapshot.MarketOpen);
            writer.PropertyName("buildingReady");
            writer.Write(snapshot.BuildingReady);
            writer.PropertyName("officeBuildingCount");
            writer.Write(snapshot.OfficeBuildingCount);
            writer.PropertyName("liquidity");
            writer.Write(snapshot.Liquidity);
            writer.PropertyName("citizenParticipation");
            writer.Write(snapshot.CitizenParticipation);
            writer.PropertyName("citizenNetFlow");
            writer.Write(snapshot.CitizenNetFlow);
            writer.PropertyName("activeCitizenTraders");
            writer.Write(snapshot.ActiveCitizenTraders);
            writer.PropertyName("citizenServiceFees");
            writer.Write(snapshot.CitizenServiceFees);
            // 市民与机构总持仓 / 交易冻结额（契约 §三十四 v1.0）：**全市场聚合 8 项**，
            // 不逐标的暴露，因此键数只 +8（不会随标的数量膨胀）。市银行面板据此实时显示。
            writer.PropertyName("citizenHoldingsValueRetail");
            writer.Write(snapshot.CitizenHoldingsValueRetail);
            writer.PropertyName("citizenHoldingsValueAffluent");
            writer.Write(snapshot.CitizenHoldingsValueAffluent);
            writer.PropertyName("citizenHoldingsValueInstitution");
            writer.Write(snapshot.CitizenHoldingsValueInstitution);
            writer.PropertyName("citizenHoldingsValueTotal");
            writer.Write(snapshot.CitizenHoldingsValueTotal);
            writer.PropertyName("citizenFrozenValueRetail");
            writer.Write(snapshot.CitizenFrozenValueRetail);
            writer.PropertyName("citizenFrozenValueAffluent");
            writer.Write(snapshot.CitizenFrozenValueAffluent);
            writer.PropertyName("citizenFrozenValueInstitution");
            writer.Write(snapshot.CitizenFrozenValueInstitution);
            writer.PropertyName("citizenFrozenValueTotal");
            writer.Write(snapshot.CitizenFrozenValueTotal);
            // ===== 市民 / 机构**真实资金池**（改造 A）：**聚合 13 键** =====
            // 三桶现金 / 现金合计 / 三桶总资产 / 总资产合计 / 当日收入 / 当日支出 /
            // 当日净流入 / 累计手续费 / 资金池是否启用。
            // 持仓市值沿用上面既有的 citizenHoldingsValue*（不重复下发）⇒
            // 界面上的「现金 / 持仓 / 总资产」= 本组 2 键 + 既有 1 键 + 本组 1 键。
            // 只做**聚合**（不逐标的、也不逐机构），因此键数不随标的/机构数量膨胀。
            writer.PropertyName("citizenCashRetail");
            writer.Write(snapshot.CitizenCashRetail);
            writer.PropertyName("citizenCashAffluent");
            writer.Write(snapshot.CitizenCashAffluent);
            writer.PropertyName("citizenCashInstitution");
            writer.Write(snapshot.CitizenCashInstitution);
            writer.PropertyName("citizenCashTotal");
            writer.Write(snapshot.CitizenCashTotal);
            writer.PropertyName("citizenAssetsRetail");
            writer.Write(snapshot.CitizenAssetsRetail);
            writer.PropertyName("citizenAssetsAffluent");
            writer.Write(snapshot.CitizenAssetsAffluent);
            writer.PropertyName("citizenAssetsInstitution");
            writer.Write(snapshot.CitizenAssetsInstitution);
            writer.PropertyName("citizenAssetsTotal");
            writer.Write(snapshot.CitizenAssetsTotal);
            writer.PropertyName("citizenDailyIncome");
            writer.Write(snapshot.CitizenDailyIncome);
            writer.PropertyName("citizenDailyExpense");
            writer.Write(snapshot.CitizenDailyExpense);
            writer.PropertyName("citizenDailyNetInflow");
            writer.Write(snapshot.CitizenDailyNetInflow);
            writer.PropertyName("citizenFeePaidTotal");
            writer.Write(snapshot.CitizenFeePaidTotal);
            writer.PropertyName("citizenCashEngaged");
            writer.Write(snapshot.CitizenCashEngaged);
            // ===== 机构实体化（改造 B）：每家一行 + **真实逐标的持仓** =====
            // 与三桶聚合值不同：这里是"具体某家机构持有了哪些标的、多少股"的真实账本。
            // 单家最多 20 行（按市值降序），因此键数只随机构数量（≤ 8）增长。
            writer.PropertyName("institutions");
            WriteInstitutions(writer, snapshot.Institutions);
            writer.PropertyName("citizenInstitutionEntityValue");
            writer.Write(snapshot.CitizenInstitutionEntityValue);
            writer.PropertyName("institutionNotice");
            writer.Write(snapshot.InstitutionNotice == null ? string.Empty : snapshot.InstitutionNotice);

            // ===== 5% 持股锁定（"以桶代主体"）：**聚合 9 键** =====
            // 阈值/天数 + 有多少只被锁 + 三桶各自的"被锁标的数 / 最少剩余天数"。
            // 只做聚合（不逐标的），界面「市民与机构持仓」区据此显示"哪个桶被锁、还剩几天"。
            writer.PropertyName("blockHolderThresholdPercent");
            writer.Write(snapshot.BlockHolderThresholdPercent);
            writer.PropertyName("blockHolderLockDays");
            writer.Write(snapshot.BlockHolderLockDays);
            writer.PropertyName("blockHolderLockedAssetCount");
            writer.Write(snapshot.BlockHolderLockedAssetCount);
            writer.PropertyName("blockHolderRetailLockedCount");
            writer.Write(snapshot.BlockHolderRetailLockedCount);
            writer.PropertyName("blockHolderAffluentLockedCount");
            writer.Write(snapshot.BlockHolderAffluentLockedCount);
            writer.PropertyName("blockHolderInstitutionLockedCount");
            writer.Write(snapshot.BlockHolderInstitutionLockedCount);
            writer.PropertyName("blockHolderRetailMinRemainingDays");
            writer.Write(snapshot.BlockHolderRetailMinRemainingDays);
            writer.PropertyName("blockHolderAffluentMinRemainingDays");
            writer.Write(snapshot.BlockHolderAffluentMinRemainingDays);
            writer.PropertyName("blockHolderInstitutionMinRemainingDays");
            writer.Write(snapshot.BlockHolderInstitutionMinRemainingDays);
            writer.PropertyName("tradingFeePercent");
            writer.Write(snapshot.TradingFeePercent);
            writer.PropertyName("citizenFeePercent");
            writer.Write(snapshot.CitizenFeePercent);
            // ===== 时钟绑定 + 交易时段（契约 §八 v1.3）=====
            // 事故（玩家反馈「交易无法连接游戏时钟」）：领域层一直在算这 14 个值，但写入器
            // **一个都没写** ⇒ 界面永远拿不到时钟/时段，只能靠 `auctionPhase == 0` 反推，
            // 而 0 又同时代表"周末休市" ⇒ 周末/暂停/首拍前面板一律谎报"未连接游戏时钟"。
            // 302 + 14 = 316 键（tools\verify-snapshot.ps1 已同步）。
            writer.PropertyName("clockReady");
            writer.Write(snapshot.ClockReady);
            writer.PropertyName("clockInferred");
            writer.Write(snapshot.ClockInferred);
            writer.PropertyName("clockSource");
            writer.Write(snapshot.ClockSource == null ? string.Empty : snapshot.ClockSource);
            writer.PropertyName("clockUnavailableReason");
            writer.Write(snapshot.ClockUnavailableReason == null ? string.Empty : snapshot.ClockUnavailableReason);
            writer.PropertyName("clockStatus");
            writer.Write(snapshot.ClockStatus == null ? string.Empty : snapshot.ClockStatus);
            writer.PropertyName("nightSession");
            writer.Write(snapshot.NightSession);
            writer.PropertyName("tradingSessionState");
            writer.Write(snapshot.TradingSessionState);
            writer.PropertyName("tradingSessionLabel");
            writer.Write(snapshot.TradingSessionLabel == null ? string.Empty : snapshot.TradingSessionLabel);
            writer.PropertyName("tradingSessionNextOpen");
            writer.Write(snapshot.TradingSessionNextOpen == null ? string.Empty : snapshot.TradingSessionNextOpen);
            writer.PropertyName("tradingSessionOpen");
            writer.Write(snapshot.TradingSessionOpen);
            writer.PropertyName("tradingSessionDayOfWeek");
            writer.Write(snapshot.TradingSessionDayOfWeek);
            writer.PropertyName("tradingSessionMinutes");
            writer.Write(snapshot.TradingSessionMinutes);
            writer.PropertyName("tradingSessionEnabled");
            writer.Write(snapshot.TradingSessionEnabled);
            writer.PropertyName("closeOnWeekends");
            writer.Write(snapshot.CloseOnWeekends);
            // 金融监管执行量（子项目「金融监管」通过该快照统计资金回笼与上市进度）。
            writer.PropertyName("regulatorCollectedTotal");
            writer.Write(snapshot.RegulatorCollectedTotal);
            writer.PropertyName("listedCompanyCount");
            writer.Write(snapshot.ListedCompanyCount);
            // 全市场熔断状态：主交易所面板据此显示"熔断中"并解释原因。
            writer.PropertyName("marketHalted");
            writer.Write(snapshot.MarketHalted);
            writer.PropertyName("haltReason");
            writer.Write(snapshot.HaltReason == null ? string.Empty : snapshot.HaltReason);
            writer.PropertyName("exchange");
            WriteExchange(writer, snapshot.Exchange);
            writer.PropertyName("account");
            WriteAccount(writer, snapshot.Account);
            // 拆账：交易所账户余额（钱包软上限 190 亿之外的钱）。
            // 界面口径：总资产 = account.cash（钱包）+ exchangeReserve。只新增这 1 个键。
            writer.PropertyName("exchangeReserve");
            writer.Write(snapshot.ExchangeReserve);
            writer.PropertyName("assets");
            WriteAssets(writer, snapshot);
            writer.PropertyName("positions");
            WritePositions(writer, snapshot);
            writer.PropertyName("fills");
            WriteFills(writer, snapshot);
            writer.PropertyName("factors");
            WriteFactors(writer, snapshot);
            writer.PropertyName("statusMessage");
            writer.Write(snapshot.StatusMessage);
            writer.PropertyName("liquidations");
            WriteLiquidations(writer, snapshot.Liquidations);
            writer.PropertyName("marketIndex");
            WriteMarketIndex(writer, snapshot.MarketIndex);
            // 期货指数（v0.6.0「期货独立大盘指数」）：与 marketIndex **并列但完全独立**的一份指数。
            // 顶层只新增 1 个键（futuresIndex），对象内部复用 marketIndex 的键名
            // （name / code / baseValue / value / previousClose / change / changePercent /
            //  sessionOpen / sessionHigh / sessionLow / constituentCount / advancers / decliners /
            //  unchanged / turnover / history），只多 1 个 `dailyClose`（日结收盘点）。
            // 因此 writer 键数 399 → 401；marketIndex 的 JSON 逐位不变（界面不回归）。
            writer.PropertyName("futuresIndex");
            WriteFuturesIndex(writer, snapshot.FuturesIndex);
            // 龙虎榜（契约 §二十一 v2.9）：记录数组（最新在前，按 |涨跌幅| 降序取 Top N）
            // + 是否生效 + 保留天数 + 两个上榜阈值（空态文案显示实际生效值）。
            writer.PropertyName("leaderboard");
            WriteLeaderboard(writer, snapshot.Leaderboard);
            writer.PropertyName("leaderboardEnabled");
            writer.Write(snapshot.LeaderboardEnabled);
            writer.PropertyName("leaderboardKeepDays");
            writer.Write(snapshot.LeaderboardKeepDays);
            writer.PropertyName("leaderboardChangePercent");
            writer.Write(snapshot.LeaderboardChangePercent);
            writer.PropertyName("leaderboardTurnoverPercent");
            writer.Write(snapshot.LeaderboardTurnoverPercent);
            // 股价异动监管（AbnormalMoveRules）：公告数组（旧 → 新）。
            // 与龙虎榜开关**无关** —— 公告是监管动作，关掉龙虎榜也照常发布。
            writer.PropertyName("abnormalMoveNotices");
            WriteAbnormalMoveNotices(writer, snapshot.AbnormalMoveNotices);
            // 上市公司增发 / 回购注销：公告数组（旧 → 新）。每条的键都复用既有键名
            // （dayIndex / assetId / symbol / kind / shares / price / message /
            //  restrictedShares / freeFloatShares），只额外新增 1 个 `sharesBefore`，
            // 因此本块只新增 2 个顶层键（capitalActions + sharesBefore）。
            writer.PropertyName("capitalActions");
            WriteCapitalActionNotices(writer, snapshot.CapitalActionNotices);
            // 「股价异动」面板（UI 契约：ABNORMAL-TAB-CONTRACT.md）。
            writer.PropertyName("abnormal");
            WriteAbnormal(writer, snapshot.Abnormal);
            // 市债券（契约 §二十 v2.7）：对象 + 价格/收益率/剩余期限/发行上限 + 最近操作。
            writer.PropertyName("cityBond");
            WriteCityBond(writer, snapshot.CityBond);
            writer.PropertyName("bondPricePercent");
            writer.Write(snapshot.BondPricePercent);
            writer.PropertyName("bondYieldPercent");
            writer.Write(snapshot.BondYieldPercent);
            writer.PropertyName("bondDaysToMaturity");
            writer.Write(snapshot.BondDaysToMaturity);
            writer.PropertyName("bondIssueCap");
            writer.Write(snapshot.BondIssueCap);
            writer.PropertyName("lastBondOperationStatus");
            writer.Write(snapshot.LastBondOperationStatus == null ? string.Empty : snapshot.LastBondOperationStatus);
            writer.PropertyName("lastBondOperationAmount");
            writer.Write(snapshot.LastBondOperationAmount);
            writer.PropertyName("bondCitizenFlow");
            writer.Write(snapshot.BondCitizenFlow);
            // 收购 / 并购（契约 §二十四 v3.2）：待审提案 / 已裁决记录 / 待审数 / 是否需批准 / 最近结果。
            writer.PropertyName("mergerProposals");
            WriteMergerProposals(writer, snapshot.MergerProposals);
            writer.PropertyName("mergerRecords");
            WriteMergerRecords(writer, snapshot.MergerRecords);
            writer.PropertyName("mergerPendingCount");
            writer.Write(snapshot.MergerPendingCount);
            writer.PropertyName("mergerApprovalRequired");
            writer.Write(snapshot.MergerApprovalRequired);
            writer.PropertyName("lastMergerStatus");
            writer.Write(snapshot.LastMergerStatus == null ? string.Empty : snapshot.LastMergerStatus);
            // 市民贷款 + 违约拍卖（契约 §二十三 v3.0）：组合 / 待处置 / 拍卖记录 / 按钮状态。
            writer.PropertyName("citizenLoans");
            WriteCitizenLoans(writer, snapshot.CitizenLoans);
            writer.PropertyName("pendingDisposals");
            WritePendingDisposals(writer, snapshot.PendingDisposals);
            writer.PropertyName("auctionRecords");
            WriteAuctionRecords(writer, snapshot.AuctionRecords);
            writer.PropertyName("auctionAvailable");
            writer.Write(snapshot.AuctionAvailable);
            writer.PropertyName("auctionRequireApproval");
            writer.Write(snapshot.AuctionRequireApproval);
            writer.PropertyName("auctionPendingCount");
            writer.Write(snapshot.AuctionPendingCount);
            writer.PropertyName("lastAuctionStatus");
            writer.Write(snapshot.LastAuctionStatus == null ? string.Empty : snapshot.LastAuctionStatus);
            writer.PropertyName("lastAuctionRecovered");
            writer.Write(snapshot.LastAuctionRecovered);
            writer.PropertyName("lastAuctionWriteOff");
            writer.Write(snapshot.LastAuctionWriteOff);
            writer.PropertyName("citizenLoanRatePercent");
            writer.Write(snapshot.CitizenLoanRatePercent);
            writer.PropertyName("citizenLoanTermDays");
            writer.Write(snapshot.CitizenLoanTermDays);
            writer.PropertyName("loanInstallmentIndex");
            writer.Write(snapshot.LoanInstallmentIndexNow);
            writer.PropertyName("loanInstallmentTotal");
            writer.Write(snapshot.LoanInstallmentTotal);
            writer.PropertyName("loanNextInstallmentDay");
            writer.Write(snapshot.LoanNextInstallmentDayNow);
            writer.PropertyName("loanOverdueDays");
            writer.Write(snapshot.LoanOverdueDays);
            writer.PropertyName("loanPeriodDue");
            writer.Write(snapshot.LoanPeriodDue);
            writer.PropertyName("loanPrepaymentPenalty");
            writer.Write(snapshot.LoanPrepaymentPenalty);
            writer.PropertyName("loanAuctionAssetCount");
            writer.Write(snapshot.LoanAuctionAssetCount);
            writer.PropertyName("loanAuctionMarketValue");
            writer.Write(snapshot.LoanAuctionMarketValue);
            writer.PropertyName("loanAuctionClaim");
            writer.Write(snapshot.LoanAuctionClaim);
            writer.PropertyName("loanAuctionExpectedRecovery");
            writer.Write(snapshot.LoanAuctionExpectedRecovery);
            writer.PropertyName("loanAuctionHaircutPercent");
            writer.Write(snapshot.LoanAuctionHaircutPercent);
            writer.PropertyName("loanAuctionCoveragePercent");
            writer.Write(snapshot.LoanAuctionCoveragePercent);
            // 市银行（契约 §十八 v2.5）：账户 + 当前利率/额度/信誉。
            writer.PropertyName("citizenLoanBook");
            WriteCitizenLoanBook(writer, snapshot.CitizenLoanBook);
            writer.PropertyName("citizenLoanBookCount");
            writer.Write(snapshot.CitizenLoanBookCount);
            writer.PropertyName("loanApprovalMode");
            writer.Write(snapshot.LoanApprovalModeValue);
            writer.PropertyName("loanPendingApplications");
            WriteLoanApplications(writer, snapshot.LoanPendingApplications);
            writer.PropertyName("loanPendingCount");
            writer.Write(snapshot.LoanPendingCount);
            writer.PropertyName("loanApprovalHistory");
            WriteLoanApprovalHistory(writer, snapshot.LoanApprovalHistory);
            writer.PropertyName("lastLoanApprovalStatus");
            writer.Write(snapshot.LastLoanApprovalStatus == null ? string.Empty : snapshot.LastLoanApprovalStatus);
            writer.PropertyName("cityBank");
            WriteCityBank(writer, snapshot.CityBank);
            writer.PropertyName("bankDepositRatePercent");
            writer.Write(snapshot.BankDepositRatePercent);
            writer.PropertyName("bankLoanRatePercent");
            writer.Write(snapshot.BankLoanRatePercent);
            writer.PropertyName("bankAvailableCredit");
            writer.Write(snapshot.BankAvailableCredit);
            writer.PropertyName("bankCreditScore");
            writer.Write(snapshot.BankCreditScore);
            writer.PropertyName("lastBankOperationStatus");
            writer.Write(snapshot.LastBankOperationStatus == null ? string.Empty : snapshot.LastBankOperationStatus);
            writer.PropertyName("lastBankOperationAmount");
            writer.Write(snapshot.LastBankOperationAmount);
            // 交割日（结算日）（契约 §十五 v2.0）：倒计时 / 预计规模 / 进行中 / 最近记录。
            writer.PropertyName("settlementEnabled");
            writer.Write(snapshot.SettlementEnabled);
            writer.PropertyName("settlementDaysUntilNext");
            writer.Write(snapshot.SettlementDaysUntilNext);
            writer.PropertyName("settlementEstimateCount");
            writer.Write(snapshot.SettlementEstimateCount);
            writer.PropertyName("settlementEstimateNotional");
            writer.Write(snapshot.SettlementEstimateNotional);
            writer.PropertyName("settlementPendingCount");
            writer.Write(snapshot.SettlementPendingCount);
            writer.PropertyName("settlementRecords");
            WriteSettlementRecords(writer, snapshot.SettlementRecords);
            // 突发事件（契约 §十 v1.4）：模式 + 生效中列表 + 可选目录（只读适配）。
            writer.PropertyName("marketEventMode");
            writer.Write(snapshot.MarketEventMode == null ? string.Empty : snapshot.MarketEventMode);
            writer.PropertyName("marketEvents");
            WriteMarketEvents(writer, snapshot);
            writer.PropertyName("marketEventOptions");
            WriteMarketEventOptions(writer, snapshot);
            // 集合竞价 + 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md §五 / §八）。
            // 8 个聚合键 + 1 个挂单数组；数组元素的三个新字段（owner / filledQuantity /
            // isOvernight）是「挂单」页签区分"谁的、成了多少、是否隔夜"的最小集合。
            writer.PropertyName("auctionPhase");
            writer.Write(snapshot.AuctionPhase);
            writer.PropertyName("auctionPhaseLabel");
            writer.Write(snapshot.AuctionPhaseLabel == null ? string.Empty : snapshot.AuctionPhaseLabel);
            writer.PropertyName("auctionRemainingMinutes");
            writer.Write(snapshot.AuctionRemainingMinutes);
            writer.PropertyName("auctionVirtualPrice");
            writer.Write(snapshot.AuctionVirtualPrice);
            writer.PropertyName("auctionVirtualVolume");
            writer.Write(snapshot.AuctionVirtualVolume);
            writer.PropertyName("auctionUnmatchedVolume");
            writer.Write(snapshot.AuctionUnmatchedVolume);
            writer.PropertyName("auctionImbalance");
            writer.Write(snapshot.AuctionImbalance);
            writer.PropertyName("overnightOrderCount");
            writer.Write(snapshot.OvernightOrderCount);
            writer.PropertyName("auctionOrders");
            WriteAuctionOrders(writer, snapshot.AuctionOrders);
            // 涨跌停封单合计（SEALED-ORDER-DESIGN.md §四）：**两个顶层聚合键**，
            // 单位万元（界面要「亿元」自己除以 10000）。封单不生效时恒为 0，界面显示「—」。
            // 292 + 2 + 每标的 4 个 = 298 键（tools\verify-snapshot.ps1 已同步）。
            writer.PropertyName("sealedBuyValueTotal");
            writer.Write(snapshot.SealedBuyValueTotal);
            writer.PropertyName("sealedSellValueTotal");
            writer.Write(snapshot.SealedSellValueTotal);
            // 玩家自己的封单（每笔一行）：界面「撤单」按钮的唯一数据源。
            // 以前只有聚合量 + 市民占比，界面拿不到 orderId ⇒ 封单撤不掉（玩家反馈的缺陷）。
            // 本块新增 1 个数组键 + 3 个新字段键（orderId / queuePosition / placedDay）⇒ 302 键。
            writer.PropertyName("playerSealedOrders");
            WritePlayerSealedOrders(writer, snapshot.PlayerSealedOrders);
            // ===== 扩展区（契约 B，docs/SNAPSHOT-CONTRACT.md）=====
            // 只有**新功能**的键住在这里，键名登记在 tools\snapshot-ext-keys.txt：
            // 它们不计入 401 核心键，加/删老版本界面也不会崩（老界面根本不读 ext）。
            writer.PropertyName("ext");
            writer.TypeBegin("FinanceExchange.ExchangeExt");
            // 全局「当前游戏日索引」：前端算冷却/已持天数（如董事席位的 nextReadyDay 剩余、
            // 大宗锁定期到期日），取代过去散在各 Panel 里的 `currentDay={0}` 硬编码。
            // 走 ext 而不是核心：核心 401 键冻结，加/删都要重跑基线。
            writer.PropertyName("currentDay");
            writer.Write(s_CurrentDayForGuidance());
            writer.PropertyName("policyImpact");
            WritePolicyImpact(writer, snapshot.PolicyImpact);
            // 公司行动提议的结果（第一批 ③ 收敛版）：界面按钮下面那行提示。
            writer.PropertyName("lastCapitalActionStatus");
            writer.Write(snapshot.LastCapitalActionStatus == null ? string.Empty : snapshot.LastCapitalActionStatus);
            // 分红记录（玩法建议书 ⑥）：最近 8 次派息，界面「最近分红」卡片直接显示。
            writer.PropertyName("mergerArbitrage");
            WriteMergerArbitrage(writer, snapshot.MergerArbitrage);
            writer.PropertyName("dividends");
            WriteDividends(writer, snapshot.Dividends);
            // 期权链（能买什么）：每只标的 5 档 × 2 方向，报价全部由 OptionRules 算好。
            writer.PropertyName("optionChain");
            WriteOptionChain(writer, snapshot.OptionChain);
            // 期权持仓（已买的）：每张一行；价格/盯市/盈亏全部由领域层算好。
            writer.PropertyName("options");
            WriteOptions(writer, snapshot.Options);
            writer.PropertyName("optionTotalPremiumIn");
            writer.Write(snapshot.OptionTotalPremiumIn);
            writer.PropertyName("optionTotalPayoutOut");
            writer.Write(snapshot.OptionTotalPayoutOut);
            writer.PropertyName("optionShortfall");
            writer.Write(snapshot.OptionShortfall);
            // 两融化（方案 A）：账户级参数 + 逐仓负债/担保比例。走 ext，不动 401 核心键。
            writer.PropertyName("stockLeverageCap");
            writer.Write(snapshot.StockLeverageCap);
            writer.PropertyName("financeRatePercent");
            writer.Write(snapshot.FinanceRatePercent);
            writer.PropertyName("financeDebt");
            writer.Write(snapshot.FinanceDebt);
            writer.PropertyName("financeInterestPaid");
            writer.Write(snapshot.FinanceInterestPaid);
            writer.PropertyName("financeInterestToday");
            writer.Write(snapshot.FinanceInterestToday);
            writer.PropertyName("positionFinance");
            WritePositionFinance(writer, snapshot.Positions);
            // 季度财报（新玩法）：已披露记录 + 在途预告。只读展示，数字全部由 EarningsRules 算好。
            writer.PropertyName("earnings");
            WriteEarnings(writer, snapshot.EarningsRecords);
            writer.PropertyName("earningsGuidance");
            WriteEarningsGuidance(writer, snapshot.EarningsGuidance);
            // 打新（新玩法）：在途申购与最近交割，数字全部由引擎算好。
            writer.PropertyName("ipo");
            WriteIpo(writer, snapshot.IpoIssues);
            // ⚠️ 每个 ext 块都必须先 PropertyName 再写值（wb 2026-11-06 查出：
            //    五块曾全部挂在 "ipo" 键下、键名缺失，前端读 ext.directorSeats 永远是 undefined）。
            writer.PropertyName("directorSeats");
            WriteDirectorSeats(writer, snapshot.DirectorSeats);
            writer.PropertyName("sellPlans");
            WriteSellPlans(writer, snapshot.SellPlans);
            writer.PropertyName("dip");
            WriteDip(writer, snapshot.Dip);
            writer.PropertyName("blockTrades");
            WriteBlockTrades(writer, snapshot.BlockTrades);
            writer.PropertyName("convertibleBonds");
            WriteConvertibleBonds(writer, snapshot.ConvertibleBonds);
            writer.PropertyName("ipoSubscriptions");
            WriteIpoSubscriptions(writer, snapshot.IpoSubscriptions);
            writer.PropertyName("ipoFrozenTotal");
            writer.Write(snapshot.IpoFrozenTotal);
            writer.PropertyName("ipoAllottedTotal");
            writer.Write(snapshot.IpoAllottedTotal);
            writer.PropertyName("ipoPendingCount");
            writer.Write(snapshot.IpoPendingCount);
            // 基金经理（轻量版）：只持现金的模拟基金；行内布尔一律写 1/0（Cohtml 安全）。
            writer.PropertyName("funds");
            WriteFunds(writer, snapshot.Funds);
            writer.PropertyName("fundLimit");
            writer.Write(snapshot.FundLimit);
            writer.PropertyName("fundUnlockLevel");
            writer.Write(snapshot.FundUnlockLevel);
            writer.PropertyName("fundPoolAvailable");
            writer.Write(snapshot.FundPoolAvailable);
            // A010：本城市自动存档是否已暂停（读档失败保护原文件时置起）。
            // 界面据此显示「进度不再写入」警告横幅；布尔一律写 1/0（Cohtml 安全）。
            writer.PropertyName("saveSuspended");
            writer.Write(snapshot.SaveSuspended);
            // 城市托底基金（真实持仓）：额度 / 现金 / 计划参数 / 持仓明细。
            // 与基金经理完全分开：这里持有的是真实股份（占可买池、参与派息与并购换股）。
            WriteBackstop(writer, snapshot.Backstop);
            writer.TypeEnd();
            writer.TypeEnd();
        }

        /// <summary>
        /// 城市托底基金快照。金额与百分比全部由 C# 算好，前端只负责展示与回填计划表单。
        ///
        /// 键名统一 `backstop` 前缀 + 全部登记在 tools\snapshot-ext-keys.txt：
        /// 核心 401 键冻结，本块只走 ext。
        /// </summary>
        private static void WriteBackstop(IJsonWriter writer, BackstopRowView row)
        {
            bool hasRow = row != null;
            writer.PropertyName("backstopEnabled");
            writer.Write(hasRow ? row.Enabled : 0);
            writer.PropertyName("backstopCreditLimit");
            writer.Write(hasRow ? row.CreditLimit : 0d);
            writer.PropertyName("backstopCash");
            writer.Write(hasRow ? row.Cash : 0d);
            writer.PropertyName("backstopHoldingsValue");
            writer.Write(hasRow ? row.HoldingsValue : 0d);
            writer.PropertyName("backstopTotalAsset");
            writer.Write(hasRow ? row.TotalAsset : 0d);
            writer.PropertyName("backstopTotalPnl");
            writer.Write(hasRow ? row.TotalPnl : 0d);
            writer.PropertyName("backstopDayPnl");
            writer.Write(hasRow ? row.DayPnl : 0d);
            writer.PropertyName("backstopRealizedPnl");
            writer.Write(hasRow ? row.RealizedPnl : 0d);
            writer.PropertyName("backstopDividendCash");
            writer.Write(hasRow ? row.DividendCash : 0d);
            writer.PropertyName("backstopStampDutyPaid");
            writer.Write(hasRow ? row.StampDutyPaid : 0d);
            writer.PropertyName("backstopBuyTriggerPercent");
            writer.Write(hasRow ? row.BuyTriggerPercent : 0d);
            writer.PropertyName("backstopDailyBuyBudget");
            writer.Write(hasRow ? row.DailyBuyBudget : 0d);
            writer.PropertyName("backstopMaxHoldingPercent");
            writer.Write(hasRow ? row.MaxHoldingPercent : 0d);
            writer.PropertyName("backstopTakeProfitPercent");
            writer.Write(hasRow ? row.TakeProfitPercent : 0d);
            writer.PropertyName("backstopDailySellBudget");
            writer.Write(hasRow ? row.DailySellBudget : 0d);
            writer.PropertyName("backstopHoldingCount");
            writer.Write(hasRow ? row.HoldingCount : 0);
            writer.PropertyName("backstopLastBuyCount");
            writer.Write(hasRow ? row.LastBuyCount : 0);
            writer.PropertyName("backstopLastSellCount");
            writer.Write(hasRow ? row.LastSellCount : 0);
            writer.PropertyName("backstopLastBuyNotional");
            writer.Write(hasRow ? row.LastBuyNotional : 0d);
            writer.PropertyName("backstopLastSellNotional");
            writer.Write(hasRow ? row.LastSellNotional : 0d);
            writer.PropertyName("backstopNotice");
            writer.Write(hasRow && row.Notice != null ? row.Notice : string.Empty);
            writer.PropertyName("backstopHoldings");
            writer.ArrayBegin(hasRow && row.Holdings != null ? (uint)row.Holdings.Count : 0u);
            if (hasRow && row.Holdings != null)
            {
                for (int i = 0; i < row.Holdings.Count; i++)
                {
                    BackstopHoldingRowView holding = row.Holdings[i];
                    writer.TypeBegin("FinanceExchange.BackstopHoldingRow");
                    writer.PropertyName("backstopAssetId");
                    writer.Write(holding != null && holding.AssetId != null ? holding.AssetId : string.Empty);
                    writer.PropertyName("backstopSymbol");
                    writer.Write(holding != null && holding.Symbol != null ? holding.Symbol : string.Empty);
                    writer.PropertyName("backstopName");
                    writer.Write(holding != null && holding.Name != null ? holding.Name : string.Empty);
                    writer.PropertyName("backstopShares");
                    writer.Write(holding != null ? holding.Shares : 0);
                    writer.PropertyName("backstopAvgCost");
                    writer.Write(holding != null ? holding.AvgCost : 0d);
                    writer.PropertyName("backstopPrice");
                    writer.Write(holding != null ? holding.Price : 0d);
                    writer.PropertyName("backstopMarketValue");
                    writer.Write(holding != null ? holding.MarketValue : 0d);
                    writer.PropertyName("backstopPnl");
                    writer.Write(holding != null ? holding.Pnl : 0d);
                    writer.PropertyName("backstopPnlPercent");
                    writer.Write(holding != null ? holding.PnlPercent : 0d);
                    writer.PropertyName("backstopHeldPercent");
                    writer.Write(holding != null ? holding.HeldPercent : 0d);
                    writer.PropertyName("backstopWeightPercent");
                    writer.Write(holding != null ? holding.WeightPercent : 0d);
                    writer.PropertyName("backstopFirstBuyDay");
                    writer.Write(holding != null ? holding.FirstBuyDay : -1);
                    writer.PropertyName("backstopLastTradeDay");
                    writer.Write(holding != null ? holding.LastTradeDay : -1);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 并购套利面板（第二批 ⑦）：每份待处理要约一行。
        ///
        /// 字段刻意成对出现：要约价 / 报价 / 成交概率 / 折价%。
        /// 玩家看到「要约 120、报价 104、成交概率 67%」就能自己判断这不是白捡 ——
        /// 折价那 15% 是承担"33% 概率失败、跌回 100"的报酬。
        /// </summary>
        /// <summary>逐仓两融数据（只发有负债或超限的仓，避免每帧多打一堆 0）。</summary>
        private static void WritePositionFinance(IJsonWriter writer, List<PositionView> items)
        {
            uint count = 0u;
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    PositionView p = items[i];
                    if (p != null && (p.Borrowed > 0d || p.AccruedInterest > 0d || p.OverCap))
                    {
                        count++;
                    }
                }
            }

            writer.ArrayBegin(count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    PositionView p = items[i];
                    if (p == null || (!(p.Borrowed > 0d) && !(p.AccruedInterest > 0d) && !p.OverCap))
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.PositionFinanceRow");
                    writer.PropertyName("positionId");
                    writer.Write(p.Id == null ? string.Empty : p.Id);
                    writer.PropertyName("positionBorrowed");
                    writer.Write(p.Borrowed);
                    writer.PropertyName("positionAccruedInterest");
                    writer.Write(p.AccruedInterest);
                    writer.PropertyName("positionCollateralRatio");
                    writer.Write(p.CollateralRatioPercent);
                    writer.PropertyName("positionOverCap");
                    writer.Write(p.OverCap);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 可转债（玩法 E）：一行一张（字段名对齐 types.ts 的 ConvertibleBondRowView）。
        /// 空数组也要发：前端据此显示「正股有 20 日日 K 后可买入可转债」的引导，不写"暂无数据"。
        /// </summary>
        private static void WriteConvertibleBonds(IJsonWriter writer, List<ConvertibleBondRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    ConvertibleBondRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.ConvertibleBondRowView");
                    writer.PropertyName("convertibleBondAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("convertibleBondSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("convertibleBondConversionPrice");
                    writer.Write(row.ConversionPrice);
                    writer.PropertyName("convertibleBondConversionRatio");
                    writer.Write(row.ConversionRatio);
                    writer.PropertyName("convertibleBondConversionValue");
                    writer.Write(row.ConversionValue);
                    writer.PropertyName("convertibleBondFaceValue");
                    writer.Write(row.PlayerFaceValue);
                    writer.PropertyName("convertibleBondCouponPercent");
                    writer.Write(row.CouponPercent);
                    writer.PropertyName("convertibleBondIssueDay");
                    writer.Write(row.IssueDay);
                    writer.PropertyName("convertibleBondMaturityDay");
                    writer.Write(row.MaturityDay);
                    writer.PropertyName("convertibleBondDaysToMaturity");
                    writer.Write(row.DaysToMaturity);
                    writer.PropertyName("convertibleBondAbove130Streak");
                    writer.Write(row.Above130Streak);
                    writer.PropertyName("convertibleBondBelow70Streak");
                    writer.Write(row.Below70Streak);
                    writer.PropertyName("convertibleBondForcedRedeemed");
                    writer.Write(row.ForcedRedeemed);
                    writer.PropertyName("convertibleBondPutBack");
                    writer.Write(row.PutBack);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 大宗折价接单（玩法 C）：一行一笔可接单（字段名对齐 types.ts 的 BlockTradeRowView）。
        /// 空数组也要发：前端据此显示"机构没有超配，暂无可接大宗"的引导。
        /// </summary>
        private static void WriteBlockTrades(IJsonWriter writer, List<BlockTradeRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    BlockTradeRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.BlockTradeRowView");
                    writer.PropertyName("blockTradeAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("blockTradeSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("blockTradeOpenDay");
                    writer.Write(row.OpenDay);
                    writer.PropertyName("blockTradeOfferedShares");
                    writer.Write((double)row.OfferedShares);
                    writer.PropertyName("blockTradeFilledShares");
                    writer.Write((double)row.FilledShares);
                    writer.PropertyName("blockTradeDiscountPercent");
                    writer.Write(row.DiscountPercent);
                    writer.PropertyName("blockTradeDealPrice");
                    writer.Write(row.DealPrice);
                    writer.PropertyName("blockTradeLockedUntilDay");
                    writer.Write(row.LockUntilDay);
                    writer.PropertyName("blockTradeCounterparty");
                    writer.Write(row.CounterpartyInstitution == null ? string.Empty : row.CounterpartyInstitution);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 指数定投（玩法 D）：单对象（字段名对齐 types.ts 的 DipRowView）。
        /// 未开启时也发整块（enabled=false + 空标的）：前端据此显示"开启定投"的引导，不写"暂无数据"。
        /// </summary>
        private static void WriteDip(IJsonWriter writer, DipRow row)
        {
            writer.TypeBegin("FinanceExchange.DipRowView");
            writer.PropertyName("dipPlanAssetId");
            writer.Write(row == null || row.AssetId == null ? string.Empty : row.AssetId);
            writer.PropertyName("dipPlanSymbol");
            writer.Write(row == null || row.Symbol == null ? string.Empty : row.Symbol);
            writer.PropertyName("dipPlanEnabled");
            writer.Write(row != null && row.Enabled);
            writer.PropertyName("dipPlanAmountPerCycle");
            writer.Write(row == null ? 0d : row.AmountPerCycle);
            writer.PropertyName("dipPlanShares");
            writer.Write(row == null ? 0d : (double)row.Shares);
            writer.PropertyName("dipPlanTotalCost");
            writer.Write(row == null ? 0d : row.TotalCost);
            writer.PropertyName("dipPlanAvgCost");
            writer.Write(row == null ? 0d : row.AvgCost);
            writer.PropertyName("dipPlanLastBuyDay");
            writer.Write(row == null ? 0 : row.LastBuyDay);
            writer.PropertyName("dipPlanSkippedCount");
            writer.Write(row == null ? 0 : row.SkippedCount);
            writer.PropertyName("dipPlanLastSkipReason");
            writer.Write(row == null || row.LastSkipReason == null ? string.Empty : row.LastSkipReason);
            writer.PropertyName("dipPlanCycleDays");
            writer.Write(row == null ? 5 : row.CycleDays);
            writer.PropertyName("dipPlanMode");
            writer.Write(row == null || row.Mode == null ? DipRules.kModeSingle : row.Mode);
            writer.PropertyName("dipPlanConstituentCount");
            writer.Write(row == null ? 0 : row.ConstituentCount);
            writer.PropertyName("dipPlanLastBoughtCount");
            writer.Write(row == null ? 0 : row.LastBoughtCount);
            writer.PropertyName("dipPlanLastSpent");
            writer.Write(row == null ? 0d : row.LastSpent);
            writer.TypeEnd();
        }

        /// <summary>
        /// 分批出货（玩法 B）：一行一个在途卖单（字段名对齐 types.ts 的 SellPlanRowView）。
        /// estimatedDays = -1 时前端必须显示"暂时无法成交"，不要显示负数天数。
        /// </summary>
        private static void WriteSellPlans(IJsonWriter writer, List<SellPlanRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    SellPlanRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.SellPlanRowView");
                    writer.PropertyName("sellPlanAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("sellPlanSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("sellPlanTargetShares");
                    writer.Write((double)row.TargetShares);
                    writer.PropertyName("sellPlanRemainingShares");
                    writer.Write((double)row.RemainingShares);
                    writer.PropertyName("sellPlanFilledShares");
                    writer.Write((double)row.FilledShares);
                    writer.PropertyName("sellPlanDayCapPercent");
                    writer.Write(row.DayCapPercent);
                    writer.PropertyName("sellPlanEstimatedDays");
                    writer.Write(row.EstimatedDays);
                    writer.PropertyName("sellPlanLastFilledDay");
                    writer.Write(row.LastFilledDay);
                    writer.PropertyName("sellPlanLastFilledShares");
                    writer.Write((double)row.LastFilledShares);
                    writer.PropertyName("sellPlanLockedExcludedShares");
                    writer.Write((double)row.LockedExcludedShares);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 董事席位（玩法 A）：一行一个已占席位（字段名逐字对齐 ui/src/exchange/types.ts 的 DirectorSeatRowView）。
        /// 空数组也要发（ArrayBegin 0）：前端据此显示「达到 5% 后可占席」的引导文案，不写"暂无数据"。
        /// </summary>
        private static void WriteDirectorSeats(IJsonWriter writer, List<DirectorSeatRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    DirectorSeatRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.DirectorSeatRowView");
                    writer.PropertyName("directorSeatAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("directorSeatSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("directorSeatDay");
                    writer.Write(row.SeatDay);
                    writer.PropertyName("directorSeatPercent");
                    writer.Write(row.PercentAtClaim);
                    writer.PropertyName("directorSeatVetoLeft");
                    writer.Write(row.VetoLeft);
                    writer.PropertyName("directorSeatVetoUsedCount");
                    writer.Write(row.VetoUsedCount);
                    writer.PropertyName("directorSeatNextReadyDay");
                    writer.Write(row.NextReadyDay);
                    writer.PropertyName("directorSeatArmed");
                    writer.Write(row.Armed);
                    writer.PropertyName("directorSeatArmedLabel");
                    writer.Write(row.ArmedLabel == null ? string.Empty : row.ArmedLabel);
                    writer.PropertyName("directorSeatBlockedActionId");
                    writer.Write(row.BlockedActionId == null ? string.Empty : row.BlockedActionId);
                    writer.PropertyName("directorSeatBlockedDay");
                    writer.Write(row.BlockedDay);
                    writer.PropertyName("directorSeatThresholdPercent");
                    writer.Write(row.ThresholdPercent);
                    writer.PropertyName("directorSeatRefreshDays");
                    writer.Write(row.RefreshDays);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>打新（新玩法）：一行一个发行（字段名逐字对齐 ui/src/exchange/types.ts 的 IpoRowView）。</summary>
        private static void WriteIpo(IJsonWriter writer, List<IpoRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    IpoRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.IpoRowView");
                    writer.PropertyName("ipoAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("ipoSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("ipoName");
                    writer.Write(row.Name == null ? string.Empty : row.Name);
                    writer.PropertyName("ipoSector");
                    writer.Write(row.Sector == null ? string.Empty : row.Sector);
                    writer.PropertyName("ipoIssuePrice");
                    writer.Write(row.IssuePrice);
                    writer.PropertyName("ipoIssueShares");
                    writer.Write(row.IssueShares);
                    writer.PropertyName("ipoMinLot");
                    writer.Write(row.MinLot);
                    writer.PropertyName("ipoAnnounceDay");
                    writer.Write(row.AnnounceDay);
                    writer.PropertyName("ipoSubscribeEndDay");
                    writer.Write(row.SubscribeEndDay);
                    writer.PropertyName("ipoListingDay");
                    writer.Write(row.ListingDay);
                    writer.PropertyName("ipoDaysToListing");
                    writer.Write(row.DaysToListing);
                    writer.PropertyName("ipoDaysLeft");
                    writer.Write(row.DaysLeft);
                    writer.PropertyName("ipoOversubscribeX");
                    writer.Write(row.OversubscribeX);
                    writer.PropertyName("ipoWinRatePercent");
                    writer.Write(row.WinRatePercent);
                    writer.PropertyName("ipoHotLabel");
                    writer.Write(row.HotLabel == null ? string.Empty : row.HotLabel);
                    writer.PropertyName("ipoBreakRiskLabel");
                    writer.Write(row.BreakRiskLabel == null ? string.Empty : row.BreakRiskLabel);
                    writer.PropertyName("ipoExpectedOpenPremium");
                    writer.Write(row.ExpectedOpenPremium);
                    writer.PropertyName("ipoStatus");
                    writer.Write(row.Status == null ? string.Empty : row.Status);
                    writer.PropertyName("ipoSigns");
                    writer.Write(row.Signs);
                    writer.PropertyName("ipoFrozenCash");
                    writer.Write(row.FrozenCash);
                    writer.PropertyName("ipoAllottedShares");
                    writer.Write(row.AllottedShares);
                    writer.PropertyName("ipoRefunded");
                    writer.Write(row.Refunded);
                    writer.PropertyName("ipoAllotmentRate");
                    writer.Write(row.AllotmentRate);
                    writer.PropertyName("ipoSettled");
                    writer.Write(row.Settled);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>我的申购（wb 契约 13 键）。</summary>
        private static void WriteIpoSubscriptions(IJsonWriter writer, List<IpoSubscriptionRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    IpoSubscriptionRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.IpoSubscriptionRowView");
                    writer.PropertyName("ipoId");
                    writer.Write(row.IpoId == null ? string.Empty : row.IpoId);
                    writer.PropertyName("ipoSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("ipoName");
                    writer.Write(row.Name == null ? string.Empty : row.Name);
                    writer.PropertyName("ipoSubscribedShares");
                    writer.Write(row.SubscribedShares);
                    writer.PropertyName("ipoFrozenCash");
                    writer.Write(row.FrozenCash);
                    writer.PropertyName("ipoAllottedShares");
                    writer.Write(row.AllottedShares);
                    writer.PropertyName("ipoRefundCash");
                    writer.Write(row.RefundCash);
                    writer.PropertyName("ipoLotteryRate");
                    writer.Write(row.LotteryRate);
                    writer.PropertyName("ipoIssuePrice");
                    writer.Write(row.IssuePrice);
                    writer.PropertyName("ipoStatus");
                    writer.Write(row.Status == null ? string.Empty : row.Status);
                    writer.PropertyName("ipoProfit");
                    writer.Write(row.Profit);
                    writer.PropertyName("ipoProfitPercent");
                    writer.Write(row.ProfitPercent);
                    writer.PropertyName("ipoListingDay");
                    writer.Write(row.ListingDay);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>已披露的财报（旧 → 新）：界面「最近财报」卡片一行一条。</summary>
        private static void WriteEarnings(IJsonWriter writer, List<EarningsRecord> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    EarningsRecord row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.EarningsRow");
                    writer.PropertyName("earningsDay");
                    writer.Write(row.DayIndex);
                    writer.PropertyName("earningsAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("earningsSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("earningsGuideLow");
                    writer.Write(row.GuidanceLow);
                    writer.PropertyName("earningsGuideHigh");
                    writer.Write(row.GuidanceHigh);
                    writer.PropertyName("earningsGuideMid");
                    writer.Write(row.GuidanceMid);
                    writer.PropertyName("earningsActualEps");
                    writer.Write(row.ActualEps);
                    writer.PropertyName("earningsSurprisePercent");
                    writer.Write(row.SurprisePercent);
                    writer.PropertyName("earningsFairValueFactor");
                    writer.Write(row.FairValueFactor);
                    writer.PropertyName("earningsPe");
                    writer.Write(EarningsRules.PeRatio(row.PriceAtReport, row.ActualEps));
                    writer.PropertyName("earningsLabel");
                    writer.Write(EarningsRules.SurpriseLabel(row.SurprisePercent));
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>在途业绩预告：界面在财报前 5 天提示"预计每股 X~Y 元"。</summary>
        private static void WriteEarningsGuidance(IJsonWriter writer, List<EarningsAssetStateData> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    EarningsAssetStateData row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.EarningsGuidanceRow");
                    writer.PropertyName("guidanceAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("guidanceSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("guidanceLow");
                    writer.Write(row.GuidanceLow);
                    writer.PropertyName("guidanceHigh");
                    writer.Write(row.GuidanceHigh);
                    writer.PropertyName("guidanceMid");
                    writer.Write((row.GuidanceLow + row.GuidanceHigh) * 0.5d);
                    writer.PropertyName("guidanceReportDay");
                    writer.Write(row.GuidanceForDay);
                    writer.PropertyName("guidanceDaysLeft");
                    writer.Write(row.GuidanceForDay >= 0 ? row.GuidanceForDay - s_CurrentDayForGuidance() : 0);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        private static int s_CurrentDayForGuidance()
        {
            return ExchangeStore.CurrentDayIndex;
        }

        /// <summary>期权链（能买什么）：每只标的 5 档 × 2 方向，报价全部由 OptionRules 算好。</summary>
        private static void WriteOptionChain(IJsonWriter writer, List<OptionChainRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    OptionChainRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.OptionChainRow");
                    writer.PropertyName("optionUnderlyingId");
                    writer.Write(row.UnderlyingId == null ? string.Empty : row.UnderlyingId);
                    writer.PropertyName("optionUnderlyingSymbol");
                    writer.Write(row.UnderlyingSymbol == null ? string.Empty : row.UnderlyingSymbol);
                    writer.PropertyName("optionUnderlyingPrice");
                    writer.Write(row.UnderlyingPrice);
                    writer.PropertyName("optionIsCall");
                    writer.Write(row.IsCall);
                    writer.PropertyName("optionStrikeIndex");
                    writer.Write(row.StrikeIndex);
                    writer.PropertyName("optionStrike");
                    writer.Write(row.Strike);
                    writer.PropertyName("optionRemainingDays");
                    writer.Write(row.RemainingDays);
                    writer.PropertyName("optionAnnualVolatility");
                    writer.Write(row.AnnualVolatility);
                    writer.PropertyName("optionMidPrice");
                    writer.Write(row.MidPrice);
                    writer.PropertyName("optionAskPrice");
                    writer.Write(row.AskPrice);
                    writer.PropertyName("optionBidPrice");
                    writer.Write(row.BidPrice);
                    writer.PropertyName("optionIntrinsic");
                    writer.Write(row.Intrinsic);
                    writer.PropertyName("optionInTheMoney");
                    writer.Write(row.InTheMoney);
                    writer.PropertyName("optionContractsHeld");
                    writer.Write(row.ContractsHeld);
                    writer.PropertyName("optionMaxContracts");
                    writer.Write(row.MaxContracts);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>期权持仓（新玩法）：每张一行。所有数字都是引擎算好的，界面只负责显示与排序。</summary>
        private static void WriteOptions(IJsonWriter writer, List<OptionRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    OptionRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.OptionRow");
                    writer.PropertyName("optionAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("optionSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("optionIsCall");
                    writer.Write(row.IsCall);
                    writer.PropertyName("optionStrike");
                    writer.Write(row.Strike);
                    writer.PropertyName("optionContracts");
                    writer.Write(row.Contracts);
                    writer.PropertyName("optionOpenedDay");
                    writer.Write(row.OpenedDay);
                    writer.PropertyName("optionExpiryDay");
                    writer.Write(row.ExpiryDay);
                    writer.PropertyName("optionRemainingDays");
                    writer.Write(row.RemainingDays);
                    writer.PropertyName("optionPremiumPaid");
                    writer.Write(row.PremiumPaid);
                    writer.PropertyName("optionMarkValue");
                    writer.Write(row.MarkValue);
                    writer.PropertyName("optionPnl");
                    writer.Write(row.Pnl);
                    writer.PropertyName("optionIntrinsic");
                    writer.Write(row.Intrinsic);
                    writer.PropertyName("optionBidPrice");
                    writer.Write(row.BidPrice);
                    writer.PropertyName("optionCloseValue");
                    writer.Write(row.CloseValue);
                    writer.PropertyName("optionCanClose");
                    writer.Write(row.CanClose);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        private static void WriteMergerArbitrage(IJsonWriter writer, List<MergerArbitrageRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    MergerArbitrageRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.MergerArbitrageRow");
                    writer.PropertyName("mergerProposalId");
                    writer.Write(row.ProposalId == null ? string.Empty : row.ProposalId);
                    writer.PropertyName("mergerTargetId");
                    writer.Write(row.TargetId == null ? string.Empty : row.TargetId);
                    writer.PropertyName("mergerTargetSymbol");
                    writer.Write(row.TargetSymbol == null ? string.Empty : row.TargetSymbol);
                    writer.PropertyName("mergerAcquirerName");
                    writer.Write(row.AcquirerName == null ? string.Empty : row.AcquirerName);
                    writer.PropertyName("mergerStandalonePrice");
                    writer.Write(row.StandalonePrice);
                    writer.PropertyName("mergerOfferPrice");
                    writer.Write(row.OfferPrice);
                    writer.PropertyName("mergerQuotePrice");
                    writer.Write(row.QuotePrice);
                    writer.PropertyName("mergerProbability");
                    writer.Write(row.CompletionProbability);
                    writer.PropertyName("mergerSpreadPercent");
                    writer.Write(row.SpreadPercent);
                    writer.PropertyName("mergerDaysElapsed");
                    writer.Write(row.DaysElapsed);
                    writer.PropertyName("mergerDaysRemaining");
                    writer.Write(row.DaysRemaining);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 分红记录（旧 → 新）。字段刻意保持"能自己核对"：每股股息 + 除权前后价格 + 玩家到账，
        /// 玩家看到"派了 1.20 元、价格从 100 掉到 98.80"就能自己验算，不需要相信界面。
        /// </summary>
        private static void WriteDividends(IJsonWriter writer, List<DividendRecord> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    DividendRecord row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.DividendRow");
                    writer.PropertyName("dividendDay");
                    writer.Write(row.DayIndex);
                    writer.PropertyName("dividendAssetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("dividendSymbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("dividendPerShare");
                    writer.Write(row.DividendPerShare);
                    writer.PropertyName("dividendPlayerCash");
                    writer.Write(row.PlayerCash);
                    writer.PropertyName("dividendCitizenCash");
                    writer.Write(row.CitizenCash);
                    writer.PropertyName("dividendPriceBefore");
                    writer.Write(row.PriceBefore);
                    writer.PropertyName("dividendPriceAfter");
                    writer.Write(row.PriceAfter);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 政策评估（玩法建议书第一批 ②）：每行 12 个键。
        /// 键名必须在 tools\snapshot-ext-keys.txt 里登记，否则 verify-snapshot 会判为"未登记的扩展键"。
        /// </summary>
        private static void WritePolicyImpact(IJsonWriter writer, List<PolicyImpactRow> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    PolicyImpactRow row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.PolicyImpactRow");
                    writer.PropertyName("policyKey");
                    writer.Write(row.Key ?? string.Empty);
                    writer.PropertyName("policyLabel");
                    writer.Write(row.Label ?? string.Empty);
                    writer.PropertyName("policyValue");
                    writer.Write(row.ValueText ?? string.Empty);
                    writer.PropertyName("policyDay");
                    writer.Write(row.DayIndex);
                    writer.PropertyName("policyDaysBefore");
                    writer.Write(row.DaysBefore);
                    writer.PropertyName("policyDaysAfter");
                    writer.Write(row.DaysAfter);
                    writer.PropertyName("policyVolumeBefore");
                    writer.Write(row.VolumeBefore);
                    writer.PropertyName("policyVolumeAfter");
                    writer.Write(row.VolumeAfter);
                    writer.PropertyName("policyVolatilityBefore");
                    writer.Write(row.VolatilityBefore);
                    writer.PropertyName("policyVolatilityAfter");
                    writer.Write(row.VolatilityAfter);
                    writer.PropertyName("policyVolumeChange");
                    writer.Write(row.VolumeChangePercent);
                    writer.PropertyName("policyVolatilityChange");
                    writer.Write(row.VolatilityChangePercent);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 基金经理（轻量版）：每只基金一行。
        /// 数字全部由 FundRules / ExchangeStore 算好，前端只显示；open / closed 写 1/0。
        /// </summary>
        private static void WriteFunds(IJsonWriter writer, List<FundRowView> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    FundRowView row = items[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.FundRowView");
                    writer.PropertyName("fundId");
                    writer.Write(row.Id == null ? string.Empty : row.Id);
                    writer.PropertyName("fundName");
                    writer.Write(row.Name == null ? string.Empty : row.Name);
                    writer.PropertyName("fundStrategy");
                    writer.Write(row.Strategy);
                    writer.PropertyName("fundStrategyName");
                    writer.Write(row.StrategyName == null ? string.Empty : row.StrategyName);
                    writer.PropertyName("fundOpen");
                    writer.Write(row.Open);
                    writer.PropertyName("fundNav");
                    writer.Write(row.Nav);
                    writer.PropertyName("fundTotalShares");
                    writer.Write(row.TotalShares);
                    writer.PropertyName("fundPlayerShares");
                    writer.Write(row.PlayerShares);
                    writer.PropertyName("fundExternalShares");
                    writer.Write(row.ExternalShares);
                    writer.PropertyName("fundAum");
                    writer.Write(row.Aum);
                    writer.PropertyName("fundCash");
                    writer.Write(row.Cash);
                    writer.PropertyName("fundDayPnl");
                    writer.Write(row.DayPnl);
                    writer.PropertyName("fundTotalPnl");
                    writer.Write(row.TotalPnl);
                    writer.PropertyName("fundMgmtFeePaid");
                    writer.Write(row.MgmtFeePaid);
                    writer.PropertyName("fundPerfFeePaid");
                    writer.Write(row.PerfFeePaid);
                    writer.PropertyName("fundExternalHighWaterValue");
                    writer.Write(row.ExternalHighWaterValue);
                    writer.PropertyName("fundCitizenFeePaid");
                    writer.Write(row.CitizenFeePaid);
                    writer.PropertyName("fundMgmtFeeAnnual");
                    writer.Write(row.MgmtFeeAnnual);
                    writer.PropertyName("fundHighWaterNav");
                    writer.Write(row.HighWaterNav);
                    writer.PropertyName("fundCreatedDay");
                    writer.Write(row.CreatedDay);
                    writer.PropertyName("fundLastRebalanceDay");
                    writer.Write(row.LastRebalanceDay);
                    writer.PropertyName("fundLowNavDays");
                    writer.Write(row.LowNavDays);
                    writer.PropertyName("fundSettlementShortfall");
                    writer.Write(row.SettlementShortfall);
                    writer.PropertyName("fundNotice");
                    writer.Write(row.Notice == null ? string.Empty : row.Notice);
                    writer.PropertyName("fundClosed");
                    writer.Write(row.Closed);
                    writer.PropertyName("fundNavHistory");
                    writer.Write(row.NavHistory == null ? string.Empty : row.NavHistory);
                    writer.PropertyName("fundDrawdown");
                    writer.Write(row.Drawdown);
                    writer.PropertyName("fundBasket");
                    writer.Write(row.Basket == null ? string.Empty : row.Basket);
                    writer.PropertyName("fundRebalanceCostRate");
                    writer.Write(row.RebalanceCostRate);
                    writer.PropertyName("fundReportDays");
                    writer.Write(row.ReportDays);
                    writer.PropertyName("fundReportReturn");
                    writer.Write(row.ReportReturn);
                    writer.PropertyName("fundReportPnl");
                    writer.Write(row.ReportPnl);
                    writer.PropertyName("fundReportFee");
                    writer.Write(row.ReportFee);
                    writer.PropertyName("fundReportFlow");
                    writer.Write(row.ReportFlow);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>玩家自己的封单列表（每笔一行，含 orderId ⇒ 可撤）。</summary>
        private static void WritePlayerSealedOrders(IJsonWriter writer, List<SealedOrderView> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    SealedOrderView item = items[i];
                    if (item == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.SealedOrderView");
                    writer.PropertyName("orderId");
                    writer.Write(item.OrderId == null ? string.Empty : item.OrderId);
                    writer.PropertyName("assetId");
                    writer.Write(item.AssetId == null ? string.Empty : item.AssetId);
                    writer.PropertyName("symbol");
                    writer.Write(item.Symbol == null ? string.Empty : item.Symbol);
                    writer.PropertyName("side");
                    writer.Write(item.Side == null ? string.Empty : item.Side);
                    writer.PropertyName("quantity");
                    writer.Write(item.Quantity);
                    writer.PropertyName("price");
                    writer.Write(item.Price);
                    writer.PropertyName("queuePosition");
                    writer.Write(item.QueuePosition);
                    writer.PropertyName("placedDay");
                    writer.Write(item.PlacedDay);
                    writer.PropertyName("cancelable");
                    writer.Write(item.Cancelable);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>集合竞价 / 隔夜挂单列表（设计 §五 ③ / ④）。</summary>
        private static void WriteAuctionOrders(IJsonWriter writer, List<AuctionOrderView> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    AuctionOrderView item = items[i];
                    if (item == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.AuctionOrderView");
                    writer.PropertyName("id");
                    writer.Write(item.Id == null ? string.Empty : item.Id);
                    writer.PropertyName("assetId");
                    writer.Write(item.AssetId == null ? string.Empty : item.AssetId);
                    writer.PropertyName("symbol");
                    writer.Write(item.Symbol == null ? string.Empty : item.Symbol);
                    writer.PropertyName("side");
                    writer.Write(item.Side == null ? string.Empty : item.Side);
                    writer.PropertyName("owner");
                    writer.Write(item.Owner == null ? string.Empty : item.Owner);
                    // 开仓 / 平仓意图（"open" / "close"）：「挂单」页签据此加「平」标记。
                    writer.PropertyName("intent");
                    writer.Write(item.Intent == null ? string.Empty : item.Intent);
                    writer.PropertyName("price");
                    writer.Write(item.Price);
                    writer.PropertyName("quantity");
                    writer.Write(item.Quantity);
                    writer.PropertyName("filledQuantity");
                    writer.Write(item.FilledQuantity);
                    writer.PropertyName("cancelable");
                    writer.Write(item.Cancelable);
                    writer.PropertyName("isOvernight");
                    writer.Write(item.IsOvernight);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>Merger proposals array (contract 24 v3.2).</summary>
        private static void WriteMergerProposals(IJsonWriter writer, List<MergerProposal> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    MergerProposal item = items[i];
                    if (item == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.MergerProposal");
                    writer.PropertyName("proposalId");
                    writer.Write(item.ProposalId == null ? string.Empty : item.ProposalId);
                    writer.PropertyName("acquirerId");
                    writer.Write(item.AcquirerId == null ? string.Empty : item.AcquirerId);
                    writer.PropertyName("acquirerName");
                    writer.Write(item.AcquirerName == null ? string.Empty : item.AcquirerName);
                    writer.PropertyName("targetId");
                    writer.Write(item.TargetId == null ? string.Empty : item.TargetId);
                    writer.PropertyName("targetName");
                    writer.Write(item.TargetName == null ? string.Empty : item.TargetName);
                    writer.PropertyName("premiumPercent");
                    writer.Write(item.PremiumPercent);
                    writer.PropertyName("newGroupName");
                    writer.Write(item.NewGroupName == null ? string.Empty : item.NewGroupName);
                    writer.PropertyName("proposedDay");
                    writer.Write(item.ProposedDay);
                    writer.PropertyName("acquirerMarketCap");
                    writer.Write(item.AcquirerMarketCap);
                    writer.PropertyName("targetMarketCap");
                    writer.Write(item.TargetMarketCap);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>Merger records array (contract 24 v3.2).</summary>
        private static void WriteMergerRecords(IJsonWriter writer, List<MergerRecord> records)
        {
            writer.ArrayBegin(records == null ? 0u : (uint)records.Count);
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    MergerRecord record = records[i];
                    if (record == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.MergerRecord");
                    writer.PropertyName("dayIndex");
                    writer.Write(record.DayIndex);
                    writer.PropertyName("acquirerId");
                    writer.Write(record.AcquirerId == null ? string.Empty : record.AcquirerId);
                    writer.PropertyName("targetId");
                    writer.Write(record.TargetId == null ? string.Empty : record.TargetId);
                    writer.PropertyName("newGroupName");
                    writer.Write(record.NewGroupName == null ? string.Empty : record.NewGroupName);
                    writer.PropertyName("approved");
                    writer.Write(record.Approved);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }
        /// <summary>Pending loan applications (contract 23 v3.11): 6 fields each.</summary>
        private static void WriteLoanApplications(IJsonWriter writer, List<CitizenLoanApplication> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    CitizenLoanApplication item = items[i];
                    if (item == null) { continue; }
                    writer.TypeBegin("FinanceExchange.CitizenLoanApplication");
                    writer.PropertyName("applicationId");
                    writer.Write(item.ApplicationId == null ? string.Empty : item.ApplicationId);
                    writer.PropertyName("borrowerName");
                    writer.Write(item.BorrowerName == null ? string.Empty : item.BorrowerName);
                    writer.PropertyName("amount");
                    writer.Write(item.Amount);
                    writer.PropertyName("termDays");
                    writer.Write(item.TermDays);
                    writer.PropertyName("ratePercent");
                    writer.Write(item.RatePercent);
                    writer.PropertyName("day");
                    writer.Write(item.Day);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>Loan approval history (contract 23 v3.11): 5 fields each.</summary>
        private static void WriteLoanApprovalHistory(IJsonWriter writer, List<CitizenLoanDecisionRecord> records)
        {
            writer.ArrayBegin(records == null ? 0u : (uint)records.Count);
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    CitizenLoanDecisionRecord record = records[i];
                    if (record == null) { continue; }
                    writer.TypeBegin("FinanceExchange.CitizenLoanDecisionRecord");
                    writer.PropertyName("day");
                    writer.Write(record.Day);
                    writer.PropertyName("borrowerName");
                    writer.Write(record.BorrowerName == null ? string.Empty : record.BorrowerName);
                    writer.PropertyName("amount");
                    writer.Write(record.Amount);
                    writer.PropertyName("decision");
                    writer.Write(record.Decision == null ? string.Empty : record.Decision);
                    writer.PropertyName("reason");
                    writer.Write(record.Reason == null ? string.Empty : record.Reason);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }
        /// <summary>Per-citizen loan book (contract 23 v3.5): 10 fields per entry.</summary>
        private static void WriteCitizenLoanBook(IJsonWriter writer, List<CitizenLoanEntry> entries)
        {
            writer.ArrayBegin(entries == null ? 0u : (uint)entries.Count);
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    CitizenLoanEntry entry = entries[i];
                    if (entry == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.CitizenLoanEntry");
                    writer.PropertyName("borrowerName");
                    writer.Write(entry.BorrowerName == null ? string.Empty : entry.BorrowerName);
                    writer.PropertyName("amount");
                    writer.Write(entry.Amount);
                    writer.PropertyName("day");
                    writer.Write(entry.Day);
                    writer.PropertyName("termDays");
                    writer.Write(entry.TermDays);
                    writer.PropertyName("ratePercent");
                    writer.Write(entry.RatePercent);
                    writer.PropertyName("paidInstallments");
                    writer.Write(entry.PaidInstallments);
                    writer.PropertyName("installmentTotal");
                    writer.Write(entry.InstallmentTotal);
                    writer.PropertyName("outstandingPrincipal");
                    writer.Write(entry.OutstandingPrincipal);
                    writer.PropertyName("interestReceivable");
                    writer.Write(entry.InterestReceivable);
                    writer.PropertyName("overdueDays");
                    writer.Write(entry.OverdueDays);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }
        /// <summary>Aggregate citizen loan portfolio (contract 23 v3.0).</summary>
        private static void WriteCitizenLoans(IJsonWriter writer, CitizenLoanPortfolio loans)
        {
            writer.TypeBegin("FinanceExchange.CitizenLoanPortfolio");
            writer.PropertyName("borrowerCount");
            writer.Write(loans == null ? 0 : loans.BorrowerCount);
            writer.PropertyName("principalOutstanding");
            writer.Write(loans == null ? 0d : loans.PrincipalOutstanding);
            writer.PropertyName("interestReceivable");
            writer.Write(loans == null ? 0d : loans.InterestReceivable);
            writer.PropertyName("interestPaid");
            writer.Write(loans == null ? 0d : loans.InterestPaid);
            writer.PropertyName("penaltyReceivable");
            writer.Write(loans == null ? 0d : loans.PenaltyReceivable);
            writer.PropertyName("overdueCount");
            writer.Write(loans == null ? 0 : loans.OverdueCount);
            writer.PropertyName("recovered");
            writer.Write(loans == null ? 0d : loans.Recovered);
            writer.PropertyName("badDebt");
            writer.Write(loans == null ? 0d : loans.BadDebt);
            writer.PropertyName("totalLent");
            writer.Write(loans == null ? 0d : loans.TotalLent);
            writer.PropertyName("recoveryRatePercent");
            writer.Write(loans == null ? 0d : loans.RecoveryRatePercent);
            writer.TypeEnd();
        }

        /// <summary>Pending disposals array (contract 23 v3.0).</summary>
        private static void WritePendingDisposals(IJsonWriter writer, List<PendingDisposal> items)
        {
            writer.ArrayBegin(items == null ? 0u : (uint)items.Count);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    PendingDisposal item = items[i];
                    if (item == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.PendingDisposal");
                    writer.PropertyName("citizenId");
                    writer.Write(item.CitizenId == null ? string.Empty : item.CitizenId);
                    writer.PropertyName("owedPrincipal");
                    writer.Write(item.OwedPrincipal);
                    writer.PropertyName("owedInterest");
                    writer.Write(item.OwedInterest);
                    writer.PropertyName("owedPenalty");
                    writer.Write(item.OwedPenalty);
                    writer.PropertyName("totalOwed");
                    writer.Write(item.TotalOwed);
                    writer.PropertyName("auctionableHoldingsValue");
                    writer.Write(item.AuctionableHoldingsValue);
                    writer.PropertyName("overdueDays");
                    writer.Write(item.OverdueDays);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>Auction records array (contract 23 v3.0).</summary>
        private static void WriteAuctionRecords(IJsonWriter writer, List<AuctionRecord> records)
        {
            writer.ArrayBegin(records == null ? 0u : (uint)records.Count);
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    AuctionRecord record = records[i];
                    if (record == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.AuctionRecord");
                    writer.PropertyName("dayIndex");
                    writer.Write(record.DayIndex);
                    writer.PropertyName("citizenId");
                    writer.Write(record.CitizenId == null ? string.Empty : record.CitizenId);
                    writer.PropertyName("claimed");
                    writer.Write(record.Claimed);
                    writer.PropertyName("recovered");
                    writer.Write(record.Recovered);
                    writer.PropertyName("writeOff");
                    writer.Write(record.WriteOff);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }
        /// <summary>龙虎榜记录数组（契约 §二十一 v2.8）：原因/涨跌幅/换手/3日累计/成交额/买卖五席。</summary>
        private static void WriteLeaderboard(IJsonWriter writer, List<LeaderboardEntry> entries)
        {
            writer.ArrayBegin(entries == null ? 0u : (uint)entries.Count);
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    LeaderboardEntry entry = entries[i];
                    if (entry == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.LeaderboardEntry");
                    writer.PropertyName("dayIndex");
                    writer.Write(entry.DayIndex);
                    writer.PropertyName("assetId");
                    writer.Write(entry.AssetId == null ? string.Empty : entry.AssetId);
                    writer.PropertyName("symbol");
                    writer.Write(entry.Symbol == null ? string.Empty : entry.Symbol);
                    writer.PropertyName("reason");
                    writer.Write(entry.Reason == null ? string.Empty : entry.Reason);
                    writer.PropertyName("changePercent");
                    writer.Write(entry.ChangePercent);
                    writer.PropertyName("turnoverPercent");
                    writer.Write(entry.TurnoverPercent);
                    writer.PropertyName("cumulative3DayPercent");
                    writer.Write(entry.Cumulative3DayPercent);
                    writer.PropertyName("turnoverAmount");
                    writer.Write(entry.TurnoverAmount);
                    writer.PropertyName("buySeats");
                    WriteLeaderboardSeats(writer, entry.BuySeats);
                    writer.PropertyName("sellSeats");
                    WriteLeaderboardSeats(writer, entry.SellSeats);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 股价异动公告数组（AbnormalMoveRules）：每条的键都复用既有键名
        /// （dayIndex / assetId / symbol / level / reason / suspended / message /
        ///  changePercent / turnoverPercent），因此只新增 1 个顶层键 `abnormalMoveNotices`。
        /// </summary>
        private static void WriteAbnormalMoveNotices(IJsonWriter writer, List<AbnormalMoveRecord> records)
        {
            writer.ArrayBegin(records == null ? 0u : (uint)records.Count);
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    AbnormalMoveRecord record = records[i];
                    if (record == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.AbnormalMoveRecord");
                    writer.PropertyName("dayIndex");
                    writer.Write(record.DayIndex);
                    writer.PropertyName("assetId");
                    writer.Write(record.AssetId == null ? string.Empty : record.AssetId);
                    writer.PropertyName("symbol");
                    writer.Write(record.Symbol == null ? string.Empty : record.Symbol);
                    writer.PropertyName("level");
                    writer.Write(record.Level);
                    writer.PropertyName("reason");
                    writer.Write(record.Reason == null ? string.Empty : record.Reason);
                    writer.PropertyName("suspended");
                    writer.Write(record.Suspended);
                    writer.PropertyName("message");
                    writer.Write(record.Text == null ? string.Empty : record.Text);
                    writer.PropertyName("changePercent");
                    writer.Write(record.DeviationPercent);
                    writer.PropertyName("turnoverPercent");
                    writer.Write(record.TurnoverPercent);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 上市公司增发 / 回购注销公告数组（CapitalActionRules）。
        /// 每条的键都复用既有键名（dayIndex / assetId / symbol / kind / shares / price / message /
        /// restrictedShares / freeFloatShares），只额外新增 `sharesBefore`（事件前的总股本）。
        /// 因此本块只新增 2 个文档键：`capitalActions`（顶层数组）+ `sharesBefore`（行内键）。
        /// `shares` 在行内表示**事件之后**的总股本，`sharesBefore - shares` 就是"增发 / 注销了多少股"。
        /// </summary>
        /// <summary>
        /// 机构实体列表（改造 B）：每家一行 + 逐标的持仓明细（真实股数，最多 20 行）。
        /// 键名与 UI 契约一致（institutions[i].holdings[j]）。
        /// </summary>
        private static void WriteInstitutions(IJsonWriter writer, List<InstitutionRowView> rows)
        {
            writer.ArrayBegin(rows == null ? 0u : (uint)rows.Count);
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    InstitutionRowView row = rows[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.InstitutionRowView");
                    writer.PropertyName("id");
                    writer.Write(row.Id == null ? string.Empty : row.Id);
                    writer.PropertyName("name");
                    writer.Write(row.Name == null ? string.Empty : row.Name);
                    writer.PropertyName("cash");
                    writer.Write(row.Cash);
                    writer.PropertyName("holdingsValue");
                    writer.Write(row.HoldingsValue);
                    writer.PropertyName("totalAssets");
                    writer.Write(row.TotalAssets);
                    writer.PropertyName("riskAppetite");
                    writer.Write(row.RiskAppetite);
                    writer.PropertyName("preferredBoard");
                    writer.Write(row.PreferredBoard == null ? string.Empty : row.PreferredBoard);
                    writer.PropertyName("locked");
                    writer.Write(row.Locked);
                    writer.PropertyName("lockedUntilDay");
                    writer.Write(row.LockedUntilDay);
                    writer.PropertyName("sinceDay");
                    writer.Write(row.SinceDay);
                    writer.PropertyName("holdings");
                    WriteInstitutionHoldings(writer, row.Holdings);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>一家机构的逐标的持仓明细（真实股数 / 市值 / 占总股本 %）。</summary>
        private static void WriteInstitutionHoldings(IJsonWriter writer, List<InstitutionHoldingRowView> rows)
        {
            writer.ArrayBegin(rows == null ? 0u : (uint)rows.Count);
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    InstitutionHoldingRowView row = rows[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.InstitutionHoldingRowView");
                    writer.PropertyName("assetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("symbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("name");
                    writer.Write(row.Name == null ? string.Empty : row.Name);
                    writer.PropertyName("shares");
                    writer.Write(row.Shares);
                    writer.PropertyName("value");
                    writer.Write(row.Value);
                    writer.PropertyName("sharePercentOfCompany");
                    writer.Write(row.SharePercentOfCompany);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        private static void WriteCapitalActionNotices(IJsonWriter writer, List<CapitalActionRecord> records)
        {
            writer.ArrayBegin(records == null ? 0u : (uint)records.Count);
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    CapitalActionRecord record = records[i];
                    if (record == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.CapitalActionRecord");
                    writer.PropertyName("dayIndex");
                    writer.Write(record.DayIndex);
                    writer.PropertyName("assetId");
                    writer.Write(record.AssetId == null ? string.Empty : record.AssetId);
                    writer.PropertyName("symbol");
                    writer.Write(record.Symbol == null ? string.Empty : record.Symbol);
                    writer.PropertyName("kind");
                    writer.Write(record.Kind == CapitalActionKind.Offering ? "offering" : "buyback");
                    writer.PropertyName("sharesBefore");
                    writer.Write(record.SharesBefore);
                    writer.PropertyName("shares");
                    writer.Write(record.SharesAfter);
                    writer.PropertyName("restrictedShares");
                    writer.Write(record.RestrictedAfter);
                    writer.PropertyName("freeFloatShares");
                    writer.Write(record.FreeFloatAfter);
                    writer.PropertyName("price");
                    writer.Write(record.Price);
                    writer.PropertyName("message");
                    writer.Write(record.Text == null ? string.Empty : record.Text);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>
        /// 「股价异动」面板（顶层键 abnormal）。字段名与
        /// subprojects\ExchangeExtension\docs\ABNORMAL-TAB-CONTRACT.md 完全一致
        /// （别名 abnormalMoves / moveAlerts / priceMoves 由界面侧兼容，这里只发 abnormal）。
        /// 百分比都是百分数；空 rows + ready=false 时界面显示 failureReason。
        /// </summary>
        private static void WriteAbnormal(IJsonWriter writer, AbnormalMovePanelView panel)
        {
            writer.TypeBegin("FinanceExchange.AbnormalMovePanelView");
            writer.PropertyName("ready");
            writer.Write(panel != null && panel.Ready);
            writer.PropertyName("failureReason");
            writer.Write(panel == null || panel.FailureReason == null ? string.Empty : panel.FailureReason);
            writer.PropertyName("rows");
            List<AbnormalMoveRowView> rows = panel == null ? null : panel.Rows;
            writer.ArrayBegin(rows == null ? 0u : (uint)rows.Count);
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    AbnormalMoveRowView row = rows[i];
                    if (row == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.AbnormalMoveRowView");
                    writer.PropertyName("assetId");
                    writer.Write(row.AssetId == null ? string.Empty : row.AssetId);
                    writer.PropertyName("symbol");
                    writer.Write(row.Symbol == null ? string.Empty : row.Symbol);
                    writer.PropertyName("name");
                    writer.Write(row.Name == null ? string.Empty : row.Name);
                    writer.PropertyName("price");
                    writer.Write(row.Price);
                    writer.PropertyName("changePercent");
                    writer.Write(row.ChangePercent);
                    writer.PropertyName("direction");
                    writer.Write(row.Direction == null ? string.Empty : row.Direction);
                    writer.PropertyName("windowDays");
                    writer.Write(row.WindowDays);
                    writer.PropertyName("cumulativeDeviationPercent");
                    writer.Write(row.CumulativeDeviationPercent);
                    writer.PropertyName("detectedDay");
                    writer.Write(row.DetectedDay);
                    writer.PropertyName("releaseDay");
                    writer.Write(row.ReleaseDay);
                    writer.PropertyName("released");
                    writer.Write(row.Released);
                    writer.PropertyName("severity");
                    writer.Write(row.Severity == null ? string.Empty : row.Severity);
                    writer.PropertyName("trigger");
                    writer.Write(row.Trigger == null ? string.Empty : row.Trigger);
                    writer.PropertyName("turnoverPercent");
                    writer.Write(row.TurnoverPercent);
                    writer.PropertyName("suspended");
                    writer.Write(row.Suspended);
                    writer.PropertyName("announcementTitle");
                    writer.Write(row.AnnouncementTitle == null ? string.Empty : row.AnnouncementTitle);
                    writer.PropertyName("announcementBody");
                    writer.Write(row.AnnouncementBody == null ? string.Empty : row.AnnouncementBody);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
            writer.TypeEnd();
        }
        /// <summary>龙虎榜席位数组（契约 §二十一 v2.8）：名称 / 金额 / 是否玩家。</summary>
        private static void WriteLeaderboardSeats(IJsonWriter writer, List<LeaderboardSeat> seats)
        {
            writer.ArrayBegin(seats == null ? 0u : (uint)seats.Count);
            if (seats != null)
            {
                for (int i = 0; i < seats.Count; i++)
                {
                    LeaderboardSeat seat = seats[i];
                    if (seat == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.LeaderboardSeat");
                    writer.PropertyName("name");
                    writer.Write(seat.Name == null ? string.Empty : seat.Name);
                    writer.PropertyName("amount");
                    writer.Write(seat.Amount);
                    writer.PropertyName("isPlayer");
                    writer.Write(seat.IsPlayer);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }
        /// <summary>市债券（契约 §二十 v2.7）：发行/持仓/票息/期限/累计票息/买卖累计。</summary>
        private static void WriteCityBond(IJsonWriter writer, CityBondState bond)
        {
            writer.TypeBegin("FinanceExchange.CityBondState");
            writer.PropertyName("active");
            writer.Write(bond != null && bond.Active);
            writer.PropertyName("issueTotal");
            writer.Write(bond == null ? 0d : bond.IssueTotal);
            writer.PropertyName("playerHolding");
            writer.Write(bond == null ? 0d : bond.PlayerHolding);
            writer.PropertyName("couponPercent");
            writer.Write(bond == null ? 0d : bond.CouponPercent);
            writer.PropertyName("issueDay");
            writer.Write(bond == null ? -1 : bond.IssueDay);
            writer.PropertyName("maturityDay");
            writer.Write(bond == null ? -1 : bond.MaturityDay);
            writer.PropertyName("issuePricePercent");
            writer.Write(bond == null ? 0d : bond.IssuePricePercent);
            writer.PropertyName("totalCouponPaid");
            writer.Write(bond == null ? 0d : bond.TotalCouponPaid);
            writer.PropertyName("totalBought");
            writer.Write(bond == null ? 0d : bond.TotalBought);
            writer.PropertyName("totalSold");
            writer.Write(bond == null ? 0d : bond.TotalSold);
            writer.PropertyName("citizenHolding");
            writer.Write(bond == null ? 0d : bond.CitizenHolding);
            writer.PropertyName("citizenCouponPaid");
            writer.Write(bond == null ? 0d : bond.CitizenCouponPaid);
            writer.TypeEnd();
        }

        /// <summary>市银行账户（契约 §十八 v2.5）：存款 / 借款 / 结息日 / 累计利息 / 逾期天数。</summary>
        private static void WriteCityBank(IJsonWriter writer, CityBankAccount account)
        {
            writer.TypeBegin("FinanceExchange.CityBankAccount");
            writer.PropertyName("deposit");
            writer.Write(account == null ? 0d : account.Deposit);
            writer.PropertyName("loan");
            writer.Write(account == null ? 0d : account.Loan);
            writer.PropertyName("lastAccrualDay");
            writer.Write(account == null ? -1 : account.LastAccrualDay);
            writer.PropertyName("totalInterestEarned");
            writer.Write(account == null ? 0d : account.TotalInterestEarned);
            writer.PropertyName("totalInterestPaid");
            writer.Write(account == null ? 0d : account.TotalInterestPaid);
            writer.PropertyName("overdueDays");
            writer.Write(account == null ? 0 : account.OverdueDays);
            writer.TypeEnd();
        }

        /// <summary>生效中的突发事件（界面「事件」页签的列表）。</summary>
        /// <summary>交割记录数组（契约 §十五 v2.0）：日期 / 标的数 / 总金额 / 净影响 / 玩家豁免标记。</summary>
        private static void WriteSettlementRecords(IJsonWriter writer, List<SettlementRecordView> records)
        {
            writer.ArrayBegin(records == null ? 0u : (uint)records.Count);
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    SettlementRecordView view = records[i];
                    if (view == null)
                    {
                        continue;
                    }

                    writer.TypeBegin("FinanceExchange.SettlementRecord");
                    writer.PropertyName("dayIndex");
                    writer.Write(view.DayIndex);
                    writer.PropertyName("assetCount");
                    writer.Write(view.AssetCount);
                    writer.PropertyName("totalNotional");
                    writer.Write(view.TotalNotional);
                    writer.PropertyName("netImpactPercent");
                    writer.Write(view.NetImpactPercent);
                    writer.PropertyName("playerAffected");
                    writer.Write(view.PlayerAffected);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }
        private static void WriteMarketEvents(IJsonWriter writer, ExchangeSnapshot snapshot)
        {
            List<MarketEventView> events = snapshot.MarketEvents;
            writer.ArrayBegin(events == null ? 0u : (uint)events.Count);
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    MarketEventView view = events[i];
                    writer.TypeBegin("FinanceExchange.MarketEvent");
                    writer.PropertyName("id");
                    writer.Write(view.Id);
                    writer.PropertyName("name");
                    writer.Write(view.Name);
                    writer.PropertyName("scope");
                    writer.Write(view.Scope);
                    writer.PropertyName("target");
                    writer.Write(view.Target);
                    writer.PropertyName("direction");
                    writer.Write(view.Direction);
                    writer.PropertyName("magnitudePercent");
                    writer.Write(view.MagnitudePercent);
                    writer.PropertyName("remainingDays");
                    writer.Write(view.RemainingDays);
                    writer.PropertyName("appliedImpact");
                    writer.Write(view.AppliedImpact);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        /// <summary>可手动触发的突发事件目录（「玩家控制」模式下的可选按钮列表）。</summary>
        private static void WriteMarketEventOptions(IJsonWriter writer, ExchangeSnapshot snapshot)
        {
            List<MarketEventOptionView> options = snapshot.MarketEventOptions;
            writer.ArrayBegin(options == null ? 0u : (uint)options.Count);
            if (options != null)
            {
                for (int i = 0; i < options.Count; i++)
                {
                    MarketEventOptionView option = options[i];
                    writer.TypeBegin("FinanceExchange.MarketEventOption");
                    writer.PropertyName("id");
                    writer.Write(option.Id);
                    writer.PropertyName("name");
                    writer.Write(option.Name);
                    writer.PropertyName("scope");
                    writer.Write(option.Scope);
                    writer.PropertyName("sector");
                    writer.Write(option.Sector);
                    writer.PropertyName("direction");
                    writer.Write(option.Direction);
                    writer.PropertyName("magnitudePercent");
                    writer.Write(option.MagnitudePercent);
                    writer.PropertyName("durationDays");
                    writer.Write(option.DurationDays);
                    writer.PropertyName("summary");
                    writer.Write(option.Summary);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();
        }

        private static void WriteExchange(IJsonWriter writer, ExchangeProgressView exchange)
        {
            if (exchange == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("FinanceExchange.ExchangeProgress");
            writer.PropertyName("level");
            writer.Write(exchange.Level);
            writer.PropertyName("label");
            writer.Write(exchange.Label);
            writer.PropertyName("investmentGains");
            writer.Write(exchange.InvestmentGains);
            writer.PropertyName("gainsRequiredForNext");
            writer.Write(exchange.GainsRequiredForNext);
            writer.PropertyName("gainsProgress");
            writer.Write(exchange.GainsProgress);
            writer.PropertyName("upgradeCost");
            writer.Write(exchange.UpgradeCost);
            writer.PropertyName("upkeep");
            writer.Write(exchange.Upkeep);
            writer.PropertyName("taxBonusPercent");
            writer.Write(exchange.TaxBonusPercent);
            writer.PropertyName("maxLevel");
            writer.Write(exchange.MaxLevel);
            writer.PropertyName("canUpgrade");
            writer.Write(exchange.CanUpgrade);
            writer.PropertyName("serviceUnlock");
            writer.Write(exchange.ServiceUnlock);
            writer.PropertyName("uniqueUnlock");
            writer.Write(exchange.UniqueUnlock);
            writer.PropertyName("totalUpkeepPaid");
            writer.Write(exchange.TotalUpkeepPaid);
            writer.PropertyName("totalTaxBonus");
            writer.Write(exchange.TotalTaxBonus);
            writer.TypeEnd();
        }

        private static void WriteAccount(IJsonWriter writer, ExchangeAccount account)
        {
            if (account == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("FinanceExchange.ExchangeAccount");
            writer.PropertyName("startingCapital");
            writer.Write(account.StartingCapital);
            writer.PropertyName("cash");
            writer.Write(account.Cash);
            writer.PropertyName("marginUsed");
            writer.Write(account.MarginUsed);
            writer.PropertyName("realizedPnl");
            writer.Write(account.RealizedPnl);
            writer.PropertyName("totalFees");
            writer.Write(account.TotalFees);
            writer.PropertyName("serviceFeeIncome");
            writer.Write(account.ServiceFeeIncome);
            writer.PropertyName("equity");
            writer.Write(account.Equity);
            writer.PropertyName("availableMargin");
            writer.Write(account.AvailableMargin);
            writer.PropertyName("maintenanceMargin");
            writer.Write(account.MaintenanceMargin);
            writer.PropertyName("marginCall");
            writer.Write(account.MarginCall);
            writer.PropertyName("unrealizedPnl");
            writer.Write(account.Equity - account.Cash - account.MarginUsed);
            writer.PropertyName("exchangeLevel");
            writer.Write(account.ExchangeLevel);
            writer.PropertyName("investmentGains");
            writer.Write(account.InvestmentGains);
            writer.PropertyName("totalUpkeepPaid");
            writer.Write(account.TotalUpkeepPaid);
            writer.PropertyName("totalTaxBonus");
            writer.Write(account.TotalTaxBonus);
            writer.TypeEnd();
        }

        /// <summary>股票指数（marketIndex）：字段形状与历史完全不变（**不写 dailyClose**）。</summary>
        private static void WriteMarketIndex(IJsonWriter writer, MarketIndexView index)
        {
            WriteIndexObject(writer, index, "FinanceExchange.MarketIndex", false);
        }

        /// <summary>
        /// 期货指数（futuresIndex，v0.6.0）：与股票指数**同一套字段形状 + 1 个 dailyClose**。
        ///
        /// 复用同一套键名的理由：界面可以共用同一个渲染组件（`IndexBar`），
        /// 且 `dailyClose` 是**只会出现在期货指数里**的增量键，股票指数的 JSON 因此逐位不变。
        /// </summary>
        private static void WriteFuturesIndex(IJsonWriter writer, MarketIndexView index)
        {
            WriteIndexObject(writer, index, "FinanceExchange.FuturesIndex", true);
        }

        private static void WriteIndexObject(
            IJsonWriter writer,
            MarketIndexView index,
            string typeName,
            bool includeDailyClose)
        {
            writer.TypeBegin(typeName);
            writer.PropertyName("name");
            writer.Write(index == null ? string.Empty : index.Name);
            writer.PropertyName("code");
            writer.Write(index == null ? string.Empty : index.Code);
            writer.PropertyName("baseValue");
            writer.Write(index == null ? 0d : index.BaseValue);
            writer.PropertyName("value");
            writer.Write(index == null ? 0d : index.Value);
            writer.PropertyName("previousClose");
            writer.Write(index == null ? 0d : index.PreviousClose);
            writer.PropertyName("change");
            writer.Write(index == null ? 0d : index.Change);
            writer.PropertyName("changePercent");
            writer.Write(index == null ? 0d : index.ChangePercent);
            writer.PropertyName("sessionOpen");
            writer.Write(index == null ? 0d : index.SessionOpen);
            writer.PropertyName("sessionHigh");
            writer.Write(index == null ? 0d : index.SessionHigh);
            writer.PropertyName("sessionLow");
            writer.Write(index == null ? 0d : index.SessionLow);
            writer.PropertyName("constituentCount");
            writer.Write(index == null ? 0 : index.ConstituentCount);
            writer.PropertyName("advancers");
            writer.Write(index == null ? 0 : index.Advancers);
            writer.PropertyName("decliners");
            writer.Write(index == null ? 0 : index.Decliners);
            writer.PropertyName("unchanged");
            writer.Write(index == null ? 0 : index.Unchanged);
            writer.PropertyName("turnover");
            writer.Write(index == null ? 0d : index.Turnover);

            // 日结收盘点：只有期货指数写它（股票指数的日收盘 = previousClose，界面已在用）。
            if (includeDailyClose)
            {
                writer.PropertyName("dailyClose");
                writer.Write(index == null ? 0d : index.DailyClose);
            }

            // 走势缩略线：扁平数字数组（旧 → 新）。
            List<double> history = index == null || index.History == null
                ? new List<double>()
                : index.History;
            writer.PropertyName("history");
            writer.ArrayBegin((uint)history.Count);
            for (int i = 0; i < history.Count; i++)
            {
                writer.Write(history[i]);
            }

            writer.ArrayEnd();
            writer.TypeEnd();
        }

        private static void WriteLiquidations(IJsonWriter writer, LiquidationStatsView stats)
        {
            writer.TypeBegin("FinanceExchange.LiquidationStats");
            writer.PropertyName("count");
            writer.Write(stats == null ? 0 : stats.Count);
            writer.PropertyName("totalNotional");
            writer.Write(stats == null ? 0d : stats.TotalNotional);
            writer.PropertyName("totalLoss");
            writer.Write(stats == null ? 0d : stats.TotalLoss);
            writer.PropertyName("lastDayIndex");
            writer.Write(stats == null ? -1 : stats.LastDayIndex);
            writer.PropertyName("lastSymbol");
            writer.Write(stats == null ? string.Empty : stats.LastSymbol);
            writer.PropertyName("marginUsed");
            writer.Write(stats == null ? 0d : stats.MarginUsed);
            writer.PropertyName("maintenanceMargin");
            writer.Write(stats == null ? 0d : stats.MaintenanceMargin);
            writer.PropertyName("equity");
            writer.Write(stats == null ? 0d : stats.Equity);
            writer.PropertyName("riskSymbol");
            writer.Write(stats == null ? string.Empty : stats.RiskSymbol);
            writer.PropertyName("riskPercent");
            writer.Write(stats == null ? 0d : stats.RiskPercent);
            writer.PropertyName("atRiskCount");
            writer.Write(stats == null ? 0 : stats.AtRiskCount);
            writer.TypeEnd();
        }

        private static void WriteAssets(IJsonWriter writer, ExchangeSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Assets.Count);
            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                AssetQuote asset = snapshot.Assets[i];
                writer.TypeBegin("FinanceExchange.AssetQuote");
                writer.PropertyName("id");
                writer.Write(asset.Id);
                writer.PropertyName("symbol");
                writer.Write(asset.Symbol);
                writer.PropertyName("displayName");
                writer.Write(asset.DisplayName);
                writer.PropertyName("kind");
                writer.Write(asset.Kind == AssetKind.Futures ? "futures" : "stock");
                writer.PropertyName("price");
                writer.Write(asset.Price);
                writer.PropertyName("previousClose");
                writer.Write(asset.PreviousClose);
                writer.PropertyName("change");
                writer.Write(asset.Change);
                writer.PropertyName("changePercent");
                writer.Write(asset.ChangePercent);
                writer.PropertyName("bid");
                writer.Write(asset.Bid);
                writer.PropertyName("ask");
                writer.Write(asset.Ask);
                writer.PropertyName("volume");
                writer.Write(asset.Volume);
                writer.PropertyName("openInterest");
                writer.Write(asset.OpenInterest);
                // 总股本（股，契约 §九 v1.3，v0.5.4 缺陷①修复）。
                //
                // 事故：领域层一直有这一列（MarketAsset.Shares → ExchangeStore 填进
                // AssetQuote.Shares），前端 types.ts 也**早就声明**了 `shares: number`，
                // 但本写入器从来没写过这个键 ⇒ 界面读到的永远是 undefined，
                // 玩家反馈"看不到总股本"（同一格里的「总市值」同理显示为 0）。
                // 快照契约因此从 277 键变成 278 键（tools\verify-snapshot.ps1 已同步）。
                writer.PropertyName("shares");
                writer.Write(asset.Shares);
                writer.PropertyName("volatility");
                writer.Write(asset.Volatility);
                writer.PropertyName("multiplier");
                writer.Write(asset.Multiplier);
                writer.PropertyName("marginRate");
                writer.Write(asset.MarginRate);
                writer.PropertyName("depthNotional");
                writer.Write(asset.DepthNotional);
                writer.PropertyName("impactPercent");
                writer.Write(asset.ImpactPercent);
                writer.PropertyName("citizenHoldingValue");
                writer.Write(asset.CitizenHoldingValue);
                writer.PropertyName("citizenHoldingQuantity");
                writer.Write(asset.CitizenHoldingQuantity);
                writer.PropertyName("citizenSharePercent");
                writer.Write(asset.CitizenSharePercent);
                writer.PropertyName("citizenFloatPercent");
                writer.Write(asset.CitizenFloatPercent);
                writer.PropertyName("expiryDay");
                writer.Write(asset.ExpiryDay);
                writer.PropertyName("daysToExpiry");
                writer.Write(asset.DaysToExpiry);
                writer.PropertyName("positionQuantity");
                writer.Write(asset.PositionQuantity);
                writer.PropertyName("positionSide");
                writer.Write(asset.PositionSide == PositionSide.Short ? "short" : "long");
                writer.PropertyName("hasPosition");
                writer.Write(asset.HasPosition);
                writer.PropertyName("unlocked");
                writer.Write(asset.Unlocked);
                writer.PropertyName("unlockDescription");
                writer.Write(asset.UnlockDescription);
                writer.PropertyName("unlockCurrent");
                writer.Write(asset.UnlockCurrent);
                writer.PropertyName("unlockRequired");
                writer.Write(asset.UnlockRequired);
                writer.PropertyName("unlockProgress");
                writer.Write(asset.UnlockProgress);
                // 金融监管执行状态：停牌情况与板块涨跌停的**具体价格**（界面直接显示，无需自己算）。
                writer.PropertyName("suspended");
                writer.Write(asset.Suspended);
                writer.PropertyName("suspendReason");
                writer.Write(asset.SuspendReason == null ? string.Empty : asset.SuspendReason);
                writer.PropertyName("priceLimitPercent");
                writer.Write(asset.PriceLimitPercent);
                writer.PropertyName("dailyLimitUp");
                writer.Write(asset.DailyLimitUp);
                writer.PropertyName("dailyLimitDown");
                writer.Write(asset.DailyLimitDown);
                writer.PropertyName("isLocalListing");
                writer.Write(asset.IsLocalListing);
                // 契约 §二十四 v3.5：**已退市**（被并购吸收）。
                // 事故（玩家实测「两家公司合并后还在分开交易」）：领域层 0.5.4 就把被收购方
                // 标的标成退市了，但快照从来没下发这个标记 ⇒ 界面既无法置灰、也无法禁用下单，
                // 只能把它当一只普通股票列在行情里。每只标的 1 个键，契约 316 → 317 键
                // （tools\verify-snapshot.ps1 已同步）。
                writer.PropertyName("delisted");
                writer.Write(asset.Delisted);
                // 风险警示与退市（参照上交所/深交所规则）：每标的 9 个键。
                // 界面「风险警示与退市」区靠它们渲染状态列 / 整理期进度 / 禁开仓标记，
                // 不需要再推导 state 与 prefix 的对应关系（领域层是唯一事实来源）。
                // tools\verify-snapshot.ps1 已同步（319 → 328 键）。
                writer.PropertyName("riskState");
                writer.Write(asset.RiskState);
                writer.PropertyName("riskStateName");
                writer.Write(asset.RiskStateName == null ? string.Empty : asset.RiskStateName);
                writer.PropertyName("riskPrefix");
                writer.Write(asset.RiskPrefix == null ? string.Empty : asset.RiskPrefix);
                writer.PropertyName("riskReason");
                writer.Write(asset.RiskReason == null ? string.Empty : asset.RiskReason);
                writer.PropertyName("riskStateSinceDay");
                writer.Write(asset.RiskStateSinceDay);
                writer.PropertyName("riskDelistingDaysRemaining");
                writer.Write(asset.RiskDelistingDaysRemaining);
                writer.PropertyName("riskDelistingDayIndex");
                writer.Write(asset.RiskDelistingDayIndex);
                writer.PropertyName("riskDelistingLimited");
                writer.Write(asset.RiskDelistingLimited);
                writer.PropertyName("riskBlocksOpening");
                writer.Write(asset.RiskBlocksOpening);
                // ===== 股价异动监管（AbnormalMoveRules）=====
                // 6 个键：当前等级（0/1/2）、预告的剩余上距/下距（-1 无数据 / -2 已异动）、
                // 预告触发类型（none/deviation/turnover/triggered）、
                // **本组距离对应的窗口天数**（3 一般 ±20% / 5 严重 ±60%）、
                // 市民机构卖出锁定到期日（-1 无）。
                // ⚠️ 玩家不受锁定影响 —— 界面文案不得把它写成"你不能交易"。
                // abnormalWindowDays：两个距离取的是"3 日与 5 日里更近的那个"，
                // 缺了它界面只能笼统说"触发上涨异动"，说不清是 ±20% 还是 ±60% 口径
                // （严重异动要停牌核查 1 天 + 1.8 倍情绪冲击，后果差别极大）。
                // 每标的 1 个键（tools\verify-snapshot.ps1 已同步）。
                writer.PropertyName("abnormalMoveLevel");
                writer.Write(asset.AbnormalMoveLevel);
                writer.PropertyName("percentToUpTrigger");
                writer.Write(asset.PercentToUpTrigger);
                writer.PropertyName("percentToDownTrigger");
                writer.Write(asset.PercentToDownTrigger);
                writer.PropertyName("abnormalWindowDays");
                writer.Write(asset.AbnormalWindowDays);
                writer.PropertyName("forecastTriggerKind");
                writer.Write(asset.ForecastTriggerKind == null ? string.Empty : asset.ForecastTriggerKind);
                writer.PropertyName("abnormalLockedUntilDay");
                writer.Write(asset.AbnormalLockedUntilDay);
                // 新股上市（上市初期无涨跌幅 + 限售股）：每标的 6 个键。
                //
                // 界面的三处显示（「新股（剩余 N 日不限涨跌幅）」/「限售股 X 万股 / 占比 Y%
                // （解除日：第 D 天）」/ 自由流通股本做换手率分母）都**不能自己推**：
                // 剩余日数与解除日依赖"上市日 vs 当前游戏日"，自由流通依赖"总股本 − 限售股"。
                // 让前端重算就会与领域层口径分叉 ⇒ 逐项下发。328 → 334 键
                // （tools\verify-snapshot.ps1 已同步）。
                writer.PropertyName("listingNoLimitDays");
                writer.Write(asset.ListingNoLimitDays);
                writer.PropertyName("restrictedShares");
                writer.Write(asset.RestrictedShares);
                writer.PropertyName("restrictedPercent");
                writer.Write(asset.RestrictedPercent);
                writer.PropertyName("restrictedReleaseDay");
                writer.Write(asset.RestrictedReleaseDay);
                writer.PropertyName("freeFloatShares");
                writer.Write(asset.FreeFloatShares);
                writer.PropertyName("listingNotice");
                writer.Write(asset.ListingNotice == null ? string.Empty : asset.ListingNotice);
                // 股本事件公告（增发 / 回购注销）：与上市公告**分开**一个键，界面各显示一条。
                // 事故预防：混用 listingNotice 时，一次限售解禁公告会把"增发 X 万股、总股本由 A 增至 B"
                // 冲掉，玩家就再也看不到股本为什么变了。
                writer.PropertyName("capitalActionNotice");
                writer.Write(asset.CapitalActionNotice == null ? string.Empty : asset.CapitalActionNotice);
                // ===== 总股本硬约束（可买量）：每标的 3 个键 =====
                // 事故：玩家持仓可以超过总股本 —— 因为界面从来拿不到"还能买多少"，
                // 而领域层过去也没有闸门。现在闸门在 ShareSupplyRules，这里只把同一个算式的结果下发，
                // 界面**不许重算**（否则会出现"界面说能买 100 万、下单被拒"）。
                // availableShares = max(0, 总股本 − 限售股 − 市民持仓 − 玩家多头持仓)，向下取整。
                // 限售股已有 restrictedShares 键，因此"限售 R"不新增键。
                // 334 → 337 键（tools\verify-snapshot.ps1 已同步）。
                writer.PropertyName("availableShares");
                writer.Write(asset.AvailableShares);
                writer.PropertyName("heldByPlayer");
                writer.Write(asset.HeldByPlayer);
                writer.PropertyName("heldByCitizens");
                writer.Write(asset.HeldByCitizens);
                // ===== 下单单位（手）+ 板块准入门槛：每标的 5 个键 =====
                // 事故（玩家要求"所有数据必须真实接入"）：
                //   · 界面过去只能拿 `priceLimitPercent == 20` 反推"这是成长板" —— 而全市场默认幅度
                //     可被监管改写（默认改成 20% 时主板也会显示 20%）⇒ 反推必错；
                //   · "最低买多少股"过去根本没有数据源，只能靠玩家试错（点下去被拒才知道）。
                // 现在：board 是 `MarketAsset.Board` 枚举的代码（main / riskWarning / growth），
                // lotSizeShares / minBuyLots / minBuyShares 与下单闸门 `BoardAccessRules` **同一份算式**，
                // retailCanBuy 与市民分配的准入判定同源。界面**不许重算**任何一项。
                // 期货不是股份 ⇒ 手数三项下发 0（不适用），界面按 kind == stock 判断。
                // 366 → 371 键（tools\verify-snapshot.ps1 已同步）。
                writer.PropertyName("board");
                writer.Write(asset.Board == null ? string.Empty : asset.Board);
                writer.PropertyName("lotSizeShares");
                writer.Write(asset.LotSizeShares);
                writer.PropertyName("minBuyLots");
                writer.Write(asset.MinBuyLots);
                writer.PropertyName("minBuyShares");
                writer.Write(asset.MinBuyShares);
                writer.PropertyName("retailCanBuy");
                writer.Write(asset.RetailCanBuy);
                // 涨跌停封单（SEALED-ORDER-DESIGN.md §四）：每标的 4 个键。
                // 股数合计 + 市民占比（玩家占比 = 100 − 市民，因此不需要额外的玩家键）。
                // 不生效（自由市场 / 幅度 0）时恒为 0，界面按 priceLimitPercent <= 0 显示「—」。
                writer.PropertyName("sealedBuyVolume");
                writer.Write(asset.SealedBuyVolume);
                writer.PropertyName("sealedSellVolume");
                writer.Write(asset.SealedSellVolume);
                writer.PropertyName("sealedBuyCitizenPercent");
                writer.Write(asset.SealedBuyCitizenPercent);
                writer.PropertyName("sealedSellCitizenPercent");
                writer.Write(asset.SealedSellCitizenPercent);
                writer.PropertyName("sessionOpen");
                writer.Write(asset.SessionOpen);
                writer.PropertyName("sessionHigh");
                writer.Write(asset.SessionHigh);
                writer.PropertyName("sessionLow");
                writer.Write(asset.SessionLow);
                // 蜡烛数据用扁平数字数组传输，比对象数组紧凑得多。
                writer.PropertyName("candles");
                writer.ArrayBegin((uint)asset.Candles.Count);
                for (int candleIndex = 0; candleIndex < asset.Candles.Count; candleIndex++)
                {
                    writer.Write(asset.Candles[candleIndex]);
                }

                writer.ArrayEnd();
                // 与 candles 一一对应的时刻（游戏分钟，一根蜡烛一个数）。
                // 有了它界面才能按真实时间做 5/15/30/60 分钟重采样并画时间轴；
                // 没有它，"切换周期"只能按根数截窗口 ⇒ 所有周期看到同一串数据。
                writer.PropertyName("candleTimes");
                writer.ArrayBegin((uint)asset.CandleTimes.Count);
                for (int candleIndex = 0; candleIndex < asset.CandleTimes.Count; candleIndex++)
                {
                    writer.Write(asset.CandleTimes[candleIndex]);
                }

                writer.ArrayEnd();
                // 日线（每游戏日一根，含正在形成的今日那根）：日K / 周K 的数据源。
                writer.PropertyName("dailyCandles");
                writer.ArrayBegin((uint)asset.DailyCandles.Count);
                for (int candleIndex = 0; candleIndex < asset.DailyCandles.Count; candleIndex++)
                {
                    writer.Write(asset.DailyCandles[candleIndex]);
                }

                writer.ArrayEnd();
                writer.PropertyName("dailyCandleTimes");
                writer.ArrayBegin((uint)asset.DailyCandleTimes.Count);
                for (int candleIndex = 0; candleIndex < asset.DailyCandleTimes.Count; candleIndex++)
                {
                    writer.Write(asset.DailyCandleTimes[candleIndex]);
                }

                writer.ArrayEnd();
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static void WritePositions(IJsonWriter writer, ExchangeSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Positions.Count);
            for (int i = 0; i < snapshot.Positions.Count; i++)
            {
                PositionView position = snapshot.Positions[i];
                writer.TypeBegin("FinanceExchange.PositionView");
                writer.PropertyName("id");
                writer.Write(position.Id);
                writer.PropertyName("assetId");
                writer.Write(position.AssetId);
                writer.PropertyName("symbol");
                writer.Write(position.Symbol);
                writer.PropertyName("side");
                writer.Write(position.Side == PositionSide.Short ? "short" : "long");
                writer.PropertyName("quantity");
                writer.Write(position.Quantity);
                writer.PropertyName("entryPrice");
                writer.Write(position.EntryPrice);
                writer.PropertyName("markPrice");
                writer.Write(position.MarkPrice);
                writer.PropertyName("multiplier");
                writer.Write(position.Multiplier);
                writer.PropertyName("leverage");
                writer.Write(position.Leverage);
                writer.PropertyName("margin");
                writer.Write(position.Margin);
                writer.PropertyName("unrealizedPnl");
                writer.Write(position.UnrealizedPnl);
                writer.PropertyName("returnOnMargin");
                writer.Write(position.ReturnOnMargin);
                // 已被平仓竞价单 / 隔夜平仓单冻结的股数（可平仓量 = quantity − frozenQuantity）。
                writer.PropertyName("frozenQuantity");
                writer.Write(position.FrozenQuantity);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static void WriteFills(IJsonWriter writer, ExchangeSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Fills.Count);
            for (int i = 0; i < snapshot.Fills.Count; i++)
            {
                FillView fill = snapshot.Fills[i];
                writer.TypeBegin("FinanceExchange.FillView");
                writer.PropertyName("id");
                writer.Write(fill.Id);
                writer.PropertyName("symbol");
                writer.Write(fill.Symbol);
                writer.PropertyName("side");
                writer.Write(fill.Side == OrderSide.Short ? "short" : "long");
                writer.PropertyName("action");
                writer.Write(EnumName(fill.Action));
                writer.PropertyName("quantity");
                writer.Write(fill.Quantity);
                writer.PropertyName("price");
                writer.Write(fill.Price);
                writer.PropertyName("fee");
                writer.Write(fill.Fee);
                writer.PropertyName("regulatorTax");
                writer.Write(fill.RegulatorTax);
                writer.PropertyName("realizedPnl");
                writer.Write(fill.RealizedPnl);
                writer.PropertyName("dayIndex");
                writer.Write(fill.DayIndex);
                writer.PropertyName("message");
                writer.Write(fill.Message);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static void WriteFactors(IJsonWriter writer, ExchangeSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Factors.Count);
            for (int i = 0; i < snapshot.Factors.Count; i++)
            {
                FactorView factor = snapshot.Factors[i];
                writer.TypeBegin("FinanceExchange.FactorView");
                writer.PropertyName("factor");
                writer.Write(EnumName(factor.Factor));
                writer.PropertyName("label");
                writer.Write(factor.Label);
                writer.PropertyName("value");
                writer.Write(factor.Value);
                writer.PropertyName("impact");
                writer.Write(factor.Impact);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static string EnumName(FillAction action)
        {
            if (action == FillAction.Open)
            {
                return "open";
            }

            if (action == FillAction.Close)
            {
                return "close";
            }

            if (action == FillAction.Liquidation)
            {
                return "liquidation";
            }

            return "reset";
        }

        private static string EnumName(MarketFactor factor)
        {
            return factor.ToString();
        }
    }
}
