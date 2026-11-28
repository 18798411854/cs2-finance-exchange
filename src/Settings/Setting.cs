using Colossal;
using Colossal.IO.AssetDatabase;
using FinanceExchange.Domain;
using Game.Modding;
using Game.Settings;
using Game.UI;
using Game.UI.Widgets;
using System.Collections.Generic;

namespace FinanceExchange
{
    [FileLocation("FinanceExchange")]
    [SettingsUIGroupOrder(kMarketGroup, kFeeGroup, kExchangeGroup)]
    [SettingsUIShowGroupName(kMarketGroup, kFeeGroup, kExchangeGroup)]
    public sealed class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kMarketGroup = "Market";
        public const string kFeeGroup = "Fees";
        public const string kExchangeGroup = "Exchange";

        public static Setting Current;

        public Setting(IMod mod) : base(mod)
        {
            Current = this;
        }

        // ===================== 市场运行 =====================

        [SettingsUISlider(min = 1, max = 50, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kMarketGroup)]
        public int MaxLeverage { get; set; } = 20;

        // 默认 5 游戏分钟一次报价，让蜡烛图刷新更快、走势更连贯；可调到 1 分钟。
        [SettingsUISlider(min = 1, max = 60, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kMarketGroup)]
        public int TickMinutes { get; set; } = 5;

        // ===================== 交易手续费 =====================
        // 口径（玩家 v0.5.5 复确认）：
        //   · **玩家自己的下单手续费固定为 0**，等同 CS1 原版无手续费体验。
        //     单一来源是 `TradeFeeOptions.ForPlayerSettings()`：下面两个字段
        //     （TradingFeePercent / MinimumFee）**只作历史存档字段保留**，
        //     `BuildOptions()` 不采用它们的值；面板内只作只读展示。
        //   · **市民费率可调**，入口在交易面板「资金」页签按「文本框 + 确定」手动输入
        //     （写入口 `ExchangeStore.TrySetCitizenFeePercent`，范围 0 ~ 2%）：
        //     面板里确定 ⇒ 写本属性 + `ApplyAndSave()` 持久化 + 立即下发领域层；
        //     运行期每个 tick 由 `FinanceExchangeRuntimeSystem` 用 `BuildOptions()` 再推一次。

        /// <summary>
        /// 玩家下单交易手续费率（%）。**历史存档字段：不生效**。
        /// 玩家手续费固定为 0（见 <see cref="TradeFeeOptions.ForPlayerSettings"/>），
        /// 保留属性只为老设置文件/老存档的键还能反序列化。
        /// </summary>
        [SettingsUIHidden]
        public float TradingFeePercent { get; set; } = 0f;

        /// <summary>每笔最低手续费。**历史存档字段：不生效**（固定 0，不参与计算）。</summary>
        [SettingsUIHidden]
        public int MinimumFee { get; set; } = 0;

        /// <summary>
        /// 市民（NPC）每笔交易的手续费率（%）。
        /// 该费用由「全民金融」附加模组从 ExchangeStore.CitizenFeePercent 读取后收取，
        /// 直接计入城市资金。设为 0 表示不向市民收费。
        /// </summary>
        [SettingsUISlider(min = 0f, max = 2f, step = 0.01f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kFeeGroup)]
        public float CitizenFeePercent { get; set; } = 0.05f;

        // ===================== 证券交易所 =====================
        // 对应 CS1 证券交易所的每周维护费与对金融办公楼的税率加成。

        [SettingsUISection(kSection, kExchangeGroup)]
        public bool EnableUpkeep { get; set; } = true;

        [SettingsUISection(kSection, kExchangeGroup)]
        public bool EnableTaxBonus { get; set; } = true;

        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int TaxBonusScalePercent { get; set; } = 100;

        // ===================== 交易时段（契约 §八）=====================
        //
        // ⚠️ 如实口径（README 与界面同步标注）：
        //   这里的"星期"由**游戏日历映射导出**（TimeSystem.GetCurrentDateTime().DayOfWeek），
        //   游戏本身不模拟"星期"这个社会概念；周期固定 7 天，**与现实日历、节假日无关**。
        //   又因为游戏日历是"年 + 年内第几天"，CreateDateTime 的 AddYears 进位（闰年）
        //   会让某一年内第 1 天的星期发生偏移 —— 确定性行为，不是 bug。
        //   **v0.5.5**：星期只用于显示（状态条上的"周几"），**不再参与交易闸门** ——
        //   周六周日与工作日走完全相同的日内时段（09:15–11:30 / 13:00–15:30 + 期货夜盘 21:00–02:30）。

        [SettingsUISection(kSection, kExchangeGroup)]
        public bool EnableTradingHours { get; set; } = true;

        // v0.5.5（玩家要求）：**取消「只有工作日才能交易」** —— 每天都按同一套日内时段运行。
        // 因此这条设置**不再出现在设置界面上**（[SettingsUIHidden]），也**不再被
        // BuildTradingSession 读取**；属性本身保留只为老设置文件/老存档的键不至于反序列化失败。
        [SettingsUIHidden]
        public bool CloseOnWeekends { get; set; } = false;

        /// <summary>上午开盘时刻（小时:分钟 各一个整数；默认 09:15）。</summary>
        [SettingsUISlider(min = 0, max = 23, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int MorningStartHour { get; set; } = 9;

        [SettingsUISlider(min = 0, max = 59, step = 5, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int MorningStartMinute { get; set; } = 15;

        [SettingsUISlider(min = 0, max = 23, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int MorningEndHour { get; set; } = 11;

        [SettingsUISlider(min = 0, max = 59, step = 5, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int MorningEndMinute { get; set; } = 30;

        [SettingsUISlider(min = 0, max = 23, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int AfternoonStartHour { get; set; } = 13;

        [SettingsUISlider(min = 0, max = 59, step = 5, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int AfternoonStartMinute { get; set; } = 0;

        [SettingsUISlider(min = 0, max = 23, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int AfternoonEndHour { get; set; } = 15;

        [SettingsUISlider(min = 0, max = 59, step = 5, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int AfternoonEndMinute { get; set; } = 30;

        // ===================== 突发事件（契约 §十 v1.4）=====================
        //
        // 模式三态：off（关闭） / random（随机发生，**默认**） / manual（玩家控制）。
        // 默认 **random 但低频**（当日概率 15%，间隔下限 2 游戏日、每日上限 1 个）：
        // 这是"市场有意外"的方向，同时用节流保证不会一天砸一堆；
        // manual 用于沙盒/测试，off 用于完全不想要事件的玩家。

        /// <summary>突发事件模式：off / random / manual。默认 <c>random</c>。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public string MarketEventMode { get; set; } = "random";

        /// <summary>随机模式的当日触发概率（0..1）。默认 0.15（低频）。</summary>
        [SettingsUISlider(min = 0f, max = 1f, step = 0.05f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float MarketEventProbability { get; set; } = 0.15f;

        // ===================== 估值上界锚的放松（契约 §十二 v2.0）=====================
        //
        // 棘轮护栏只阻止继续上涨、不追溯压低现价；锚**不是永久的**，会随时间向上放松，
        // 使基本面改善后价格能重新上行。放松上限 = 上界 × 锚最大放松倍数。
        // 把「锚最大放松倍数」调到 **1** 就等于**永久封顶**（最严）；「锚放松速度」调到 **0** 则不再随时间放松。

        /// <summary>锚放松速度（%/游戏日，默认 2）。0 ⇒ 不随时间放松。</summary>
        [SettingsUISlider(min = 0f, max = 10f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float AnchorRelaxPercentPerDay { get; set; } = 2f;

        /// <summary>锚最大放松倍数（1–10，默认 4）。1 ⇒ 永久封顶（价格不能超过上界）。</summary>
        [SettingsUISlider(min = 1f, max = 10f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int AnchorMaxRelaxMultiple { get; set; } = 4;

        // ===================== 面板显示模式 =====================

        /// <summary>
        /// 面板显示模式：<c>false</c> = 全屏（默认），<c>true</c> = 小窗口（整体等比缩放到屏幕的 62.5%）。
        /// 这是**纯界面偏好**，不影响任何交易/结算逻辑；由面板顶栏的「小窗 / 全屏」按钮切换，
        /// 写法与 <see cref="EnableTradingHours"/> 同源：面板按钮 → 触发器 → 写这里 + <c>ApplyAndSave()</c>。
        /// </summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool SmallWindowMode { get; set; } = false;

        /// <summary>
        /// **界面缩放百分比**（85–150，默认 100）：整个面板**等比放大**，
        /// 字号、间距、列宽一起放大 —— 4K / 高 DPI 屏幕上文字偏小时调大即可。
        ///
        /// 实现方式：面板锚点上的 <c>transform: scale()</c>（复用「小窗口」已在游戏内验证的
        /// 同一套机制），因此**不需要**把 300+ 处固定 px 字号改成 rem/calc。
        /// 纯界面偏好：不进快照（契约字段清单不变），不影响任何交易/结算逻辑；
        /// 改设置页或面板触发器都会 <c>ApplyAndSave()</c> 持久化，重进游戏保持。
        /// </summary>
        [SettingsUISlider(min = 85, max = 150, step = 5, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int UiScalePercent { get; set; } = 100;

        /// <summary>新手引导是否已完成；纯界面偏好，不进入交易快照。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool OnboardingCompleted { get; set; } = false;

        /// <summary>基金引导是否已完成；纯界面偏好，不进入交易快照。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool FundOnboardingCompleted { get; set; } = false;

        // ===================== 市银行（契约 §十八 v2.5）=====================

        /// <summary>市银行总开关（默认开）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool CityBankEnabled { get; set; } = true;

        /// <summary>存款利率基数（% 年化，0–15，默认 1.5）。</summary>
        [SettingsUISlider(min = 0f, max = 15f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float BankDepositRateBasePercent { get; set; } = 1.5f;

        /// <summary>借款利率基数（% 年化，0–50，默认 6）。</summary>
        [SettingsUISlider(min = 0f, max = 50f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float BankLoanRateBasePercent { get; set; } = 6f;

        /// <summary>信誉利差（0–20，默认 3）：信誉越好，存款利率越高、借款越低。</summary>
        [SettingsUISlider(min = 0f, max = 20f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float BankCreditSpreadPercent { get; set; } = 3f;

        /// <summary>授信额度系数（0–5，默认 0.25）：额度 = 市财政 × 系数 × (0.5 + 信誉)。</summary>
        [SettingsUISlider(min = 0f, max = 5f, step = 0.05f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float BankCreditLimitFactor { get; set; } = 0.5f;

        /// <summary>是否按游戏日结息（默认开）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool BankAccrueDaily { get; set; } = true;


        // ===================== 龙虎榜（契约 §二十一 v2.8）=====================

        /// <summary>龙虎榜开关（默认开；仍受「交易时段限制」总闸约束）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool LeaderboardEnabled { get; set; } = true;

        /// <summary>当日涨跌幅阈值（%，0.1-100，默认 7；达到即上榜）。</summary>
        [SettingsUISlider(min = 0.1f, max = 30f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float LeaderboardChangePercent { get; set; } = 7f;

        /// <summary>换手率阈值（%，0.1-100，默认 20）。</summary>
        [SettingsUISlider(min = 0.1f, max = 100f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float LeaderboardTurnoverPercent { get; set; } = 20f;

        /// <summary>连续 3 日累计涨跌幅阈值（%，0.1-300，默认 20）。</summary>
        [SettingsUISlider(min = 0.1f, max = 100f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float LeaderboardCumulativePercent { get; set; } = 20f;

        /// <summary>保留最近多少个交易日（1-120，默认 10）。</summary>
        [SettingsUISlider(min = 1f, max = 60f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int LeaderboardKeepDays { get; set; } = 10;

        /// <summary>玩家单笔成交达到多少金额才上「你的席位（个人）」（默认 100000）。</summary>
        [SettingsUISlider(min = 0f, max = 5000000f, step = 10000f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int LeaderboardPlayerSeatThreshold { get; set; } = 100000;

        /// <summary>每日最多上榜条数（Top N，1-50，默认 10）。契约 §二十一 v2.9。</summary>
        [SettingsUISlider(min = 1f, max = 50f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int LeaderboardMaxRows { get; set; } = 10;
        // ===================== 市债券（契约 §二十 v2.7）=====================

        /// <summary>市债券总开关（默认开）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool CityBondEnabled { get; set; } = true;

        /// <summary>票息基数（% 年化，0–20，默认 4）。</summary>
        [SettingsUISlider(min = 0f, max = 20f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float BondCouponBasePercent { get; set; } = 4f;

        /// <summary>票息随信誉的浮动（0–20，默认 4）：信誉差 ⇒ 票息高。</summary>
        [SettingsUISlider(min = 0f, max = 20f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float BondCouponCreditSpreadPercent { get; set; } = 4f;

        /// <summary>债券期限（游戏日，30–1080，默认 360）。</summary>
        [SettingsUISlider(min = 30f, max = 1080f, step = 30f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int BondTermDays { get; set; } = 360;

        /// <summary>发行系数（0–2，默认 0.5）：发行上限 = 市财政 × 系数。</summary>
        [SettingsUISlider(min = 0f, max = 2f, step = 0.05f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float BondIssueCapFactor { get; set; } = 0.5f;

        /// <summary>城市自动发行债券（默认开）：没有在发债券时自动发一笔，否则玩家无券可买。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool BondAutoIssue { get; set; } = true;

        /// <summary>市民参与债券交易的参与度（0–1，默认 0.5）。设 0 ⇒ 市民完全不参与。</summary>
        [SettingsUISlider(min = 0f, max = 1f, step = 0.05f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float BondCitizenParticipation { get; set; } = 0.5f;

        /// <summary>到期自动续发（默认关）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool BondAutoRenew { get; set; } = false;

        // ===================== 市民贷款 + 违约拍卖（契约 §二十三 v3.0）=====================

        /// <summary>市民贷款总开关（默认开）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool CitizenLoanEnabled { get; set; } = true;

        /// <summary>贷款利率（% 年化，0–50，默认 8）。利息归玩家。</summary>
        [SettingsUISlider(min = 0f, max = 50f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float LoanInterestPercent { get; set; } = 8f;

        /// <summary>贷款期限（游戏日，7–720，默认 90）。</summary>
        [SettingsUISlider(min = 7f, max = 720f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float LoanTermDays { get; set; } = 90f;

        /// <summary>违约金率（占本金 %，0–100，默认 5）。</summary>
        [SettingsUISlider(min = 0f, max = 100f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float LoanPenaltyPercent { get; set; } = 5f;

        /// <summary>宽限期（游戏日，0–180，默认 15）。宽限期内不得拍卖。</summary>
        [SettingsUISlider(min = 0f, max = 180f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int LoanGraceDays { get; set; } = 15;

        /// <summary>拍卖需玩家批准（默认关 = 自动处置；开 = 进队列等玩家点按钮）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool LoanRequireApproval { get; set; } = false;

        /// <summary>
        /// 贷款审批模式（0=自动，1=玩家审批）。独立于拍卖的「需批准」开关。
        /// **默认 = <see cref="FinanceExchange.Domain.LoanApprovalMode.ProductDefault"/>（玩家审批）**：
        /// Auto 模式是直接放贷、不产生申请单 ⇒ 市银行永远看不到「市民申请贷款」，
        /// 这正是玩家实测的回归（见 <c>LoanApprovalMode.ProductDefault</c> 的注释）。
        /// </summary>
        [SettingsUISlider(min = 0, max = 1, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int LoanApprovalMode { get; set; } = FinanceExchange.Domain.LoanApprovalMode.ProductDefault;

        /// <summary>放贷系数（0–1，默认 0.05）：本轮放贷本金 = 市财政 × 系数 × 参与度。</summary>
        [SettingsUISlider(min = 0f, max = 1f, step = 0.01f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float LoanLendingFactor { get; set; } = 0.05f;

        /// <summary>
        /// **逾期强制核销阈值**（游戏日，0–365，默认 90）—— 坏账核销（方案 A）。
        ///
        /// 逾期天数 ≥ 该值 ⇒ 未清偿本金 + 应收利息 + 应收违约金**一次性核销**进坏账，
        /// 并结清本轮贷款周期（`DueDay = -1`、`NextIssueDay = 结清日 + 30`），
        /// 使"永远收不回来"的坏账有明确终点、市民贷款周期能进入下一轮。
        ///
        /// **0 = 关闭核销**（行为与本轮之前完全一致）。纯设置项：**不进快照**（契约仍 272 键），
        /// 由游戏层每 tick 推入 <c>ExchangeStore.SetCitizenLoanWriteOffDays</c>。
        /// </summary>
        [SettingsUISlider(min = 0, max = 365, step = 5, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int LoanWriteOffDays { get; set; } = 90;

        // ===================== 收购 / 并购（契约 §二十四 v3.2）=====================

        /// <summary>并购总开关（默认开）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool MergerEnabled { get; set; } = true;

        /// <summary>并购必须玩家批准（默认开 ⇒ 绝不自动通过）。</summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool MergerApprovalRequired { get; set; } = true;

        /// <summary>收购溢价下限（%，0–50，默认 5）。</summary>
        [SettingsUISlider(min = 0f, max = 50f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float MergerMinPremiumPercent { get; set; } = 5f;

        /// <summary>收购溢价上限（%，0–50，默认 15）。</summary>
        [SettingsUISlider(min = 0f, max = 50f, step = 0.5f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public float MergerMaxPremiumPercent { get; set; } = 15f;

        /// <summary>同时最多几个待审提案（1–5，默认 2）。</summary>
        [SettingsUISlider(min = 1f, max = 5f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int MergerMaxPending { get; set; } = 2;

        /// <summary>驳回后的冷却天数（0–720，默认 60）。</summary>
        [SettingsUISlider(min = 0f, max = 720f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int MergerCooldownDays { get; set; } = 60;

        /// <summary>提案间隔（游戏日，1–120，默认 7）。</summary>
        [SettingsUISlider(min = 1f, max = 120f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int MergerProposeIntervalDays { get; set; } = 7;

        // ===================== 估值上界与回归（契约 §十二 v1.7）=====================
        //
        // 上界 = 价格相对 BasePrice 的绝对倍数天花板。原默认 50× 实测让 15/19 个标的
        // 一起顶在天花板上（玩家反馈"市场一直上涨"的直接成因）。现默认 **10×**：
        // 10 倍已足够表达"涨了 10 倍"的泡沫，同时明显低于原观感量级。

        /// <summary>价格相对基准价的绝对倍数上限（2–50，默认 10）。</summary>
        [SettingsUISlider(min = 2f, max = 50f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kExchangeGroup)]
        public int MaxValuationMultiple { get; set; } = 10;

        /// <summary>`r`n        /// 载入存档时把超过上界的旧价一次性拉回（**默认关**）`r`n        /// —— 棘轮护栏已能阻止价格继续上涨；一次性回归会把老存档里已在高位的账面**强行砍低**，`r`n        /// 属破坏性操作，故默认关闭，需要时由玩家显式开启。`r`n        /// </summary>
        [SettingsUISection(kSection, kExchangeGroup)]
        public bool RepairOvervaluedOnLoad { get; set; } = false;

        public override void SetDefaults()
        {
            AnchorRelaxPercentPerDay = 2f;
            AnchorMaxRelaxMultiple = 4;
            CityBankEnabled = true;
            BankDepositRateBasePercent = 1.5f;
            BankLoanRateBasePercent = 6f;
            BankCreditSpreadPercent = 3f;
            BankCreditLimitFactor = 0.5f;
            BankAccrueDaily = true;
            CityBondEnabled = true;
            BondCouponBasePercent = 4f;
            BondCouponCreditSpreadPercent = 4f;
            BondTermDays = 360;
            BondIssueCapFactor = 0.5f;
            BondAutoRenew = false;
            BondAutoIssue = true;
            BondCitizenParticipation = 0.5f;
            CitizenLoanEnabled = true;
            LoanInterestPercent = 8f;
            LoanTermDays = 90f;
            LoanPenaltyPercent = 5f;
            LoanGraceDays = 15;
            LoanRequireApproval = false;
            LoanLendingFactor = 0.05f;
            LoanWriteOffDays = 90;
            LoanApprovalMode = FinanceExchange.Domain.LoanApprovalMode.ProductDefault;
            MergerEnabled = true;
            MergerApprovalRequired = true;
            MergerMinPremiumPercent = 5f;
            MergerMaxPremiumPercent = 15f;
            MergerMaxPending = 2;
            MergerCooldownDays = 60;
            MergerProposeIntervalDays = 7;
            LeaderboardEnabled = true;
            LeaderboardChangePercent = 7f;
            LeaderboardTurnoverPercent = 20f;
            LeaderboardCumulativePercent = 20f;
            LeaderboardKeepDays = 10;
            LeaderboardPlayerSeatThreshold = 100000;
            LeaderboardMaxRows = 10;
            MaxLeverage = 20;
            TickMinutes = 5;
            TradingFeePercent = 0f;
            MinimumFee = 0;
            CitizenFeePercent = 0.05f;
            EnableUpkeep = true;
            EnableTaxBonus = true;
            TaxBonusScalePercent = 100;
            EnableTradingHours = true;
            CloseOnWeekends = false;   // v0.5.5：遗留字段，不再生效（每天都交易）
            MorningStartHour = 9;
            MorningStartMinute = 15;
            MorningEndHour = 11;
            MorningEndMinute = 30;
            AfternoonStartHour = 13;
            AfternoonStartMinute = 0;
            AfternoonEndHour = 15;
            AfternoonEndMinute = 30;
            // A009 审查（P4）：字段的默认值写在属性声明处，但 CS2 设置页的「恢复默认值」
            // 只调 SetDefaults() —— 漏掉的字段重置后仍保持当前值。此处补齐 8 个较新字段，
            // 取值与属性声明处的默认值逐项一致（引导完成态也一并回 false：重置=重新看引导）。
            SmallWindowMode = false;
            UiScalePercent = 100;
            OnboardingCompleted = false;
            FundOnboardingCompleted = false;
            MarketEventMode = "random";
            MarketEventProbability = 0.15f;
            MaxValuationMultiple = 10;
            RepairOvervaluedOnLoad = false;
        }

        /// <summary>
        /// 把交易时段设置打包成领域层的纯数据（契约 §八）。
        ///
        /// v0.5.5：`CloseOnWeekends` **不再下发**（该字段已失效，领域层也不再读它）；
        /// 周末与工作日走完全相同的日内时段。
        /// </summary>
        public TradingSessionSettings BuildTradingSession()
        {
            TradingSessionSettings sessions = new TradingSessionSettings();
            sessions.Enabled = EnableTradingHours;
            sessions.CloseOnWeekends = false;
            sessions.MorningStart = TradingSessionRules.ToMinutes(MorningStartHour, MorningStartMinute);
            sessions.MorningEnd = TradingSessionRules.ToMinutes(MorningEndHour, MorningEndMinute);
            sessions.AfternoonStart = TradingSessionRules.ToMinutes(AfternoonStartHour, AfternoonStartMinute);
            sessions.AfternoonEnd = TradingSessionRules.ToMinutes(AfternoonEndHour, AfternoonEndMinute);
            sessions.Normalize();
            return sessions;
        }

        /// <summary>把当前设置打包成领域层的运行选项。</summary>
        public ExchangeOptions BuildOptions()
        {
            ExchangeOptions options = new ExchangeOptions();
            options.MaxLeverage = MaxLeverage < 1 ? 1d : MaxLeverage;
            // 玩家下单交易手续费：**固定为 0**（玩家明确要求，等同 CS1 原版无手续费体验）。
            // 单一来源是 TradeFeeOptions.ForPlayerSettings —— 即使老设置文件里残留
            // 非 0 的 TradingFeePercent / MinimumFee，也一律被忽略（读档不会突然开始扣钱）。
            options.Fees = TradeFeeOptions.ForPlayerSettings(TradingFeePercent, MinimumFee);

            // 市民费率：面板手动输入的同一个值。范围夹取与拒绝逻辑在
            // ExchangeStore.TrySetCitizenFeePercent（单一来源），这里只兜底老设置文件的脏数据。
            double citizenFee = CitizenFeePercent;
            if (double.IsNaN(citizenFee) || citizenFee < ExchangeStore.MinCitizenFeePercent)
            {
                citizenFee = ExchangeStore.MinCitizenFeePercent;
            }

            if (citizenFee > ExchangeStore.MaxCitizenFeePercent)
            {
                citizenFee = ExchangeStore.MaxCitizenFeePercent;
            }

            options.CitizenFeePercent = citizenFee;
            options.EnableUpkeep = EnableUpkeep;
            options.EnableTaxBonus = EnableTaxBonus;
            options.TaxBonusScalePercent = TaxBonusScalePercent < 0 ? 0d : TaxBonusScalePercent;
            // 市民 / 机构真实资金池（改造 A）：**运行时开启，不是玩家开关**。
            // 这是系统模拟（收入 / 支出 / 买入缩量都由城市指标驱动），界面上没有按钮，
            // 因此这里直接置真，不暴露成 Setting 字段。关闭它只发生在"旧存档 / 领域单测"里
            //（未注资 ⇒ 走加钱之前的旧路径，逐位一致）。
            options.CitizenCashEnabled = true;
            return options;
        }
    }

    public sealed class LocaleZH : IDictionarySource
    {
        private readonly Setting m_Setting;

        public LocaleZH(Setting setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "天际线金融交易所（城市天际线 1 股票系统）" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "交易设置" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kMarketGroup), "市场运行" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kFeeGroup), "交易手续费" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kExchangeGroup), "证券交易所" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.MaxLeverage)), "最大杠杆" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.MaxLeverage)), "股票和期货订单允许使用的最高杠杆。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TickMinutes)), "行情更新间隔" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TickMinutes)), "每多少游戏分钟生成一次新报价。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TradingFeePercent)), "交易手续费率（%）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TradingFeePercent)), "按成交金额收取的手续费比例，开仓与平仓各收一次。城市天际线 1 原版不收取任何手续费，设为 0 即可还原原版体验。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.MinimumFee)), "每笔最低手续费" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.MinimumFee)), "单笔订单手续费不足该金额时按该金额收取，设为 0 表示不设下限。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CitizenFeePercent)), "市民交易手续费率（%）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CitizenFeePercent)), "向游戏内市民（NPC）的自动交易收取的手续费比例，按成交金额计算，费用直接计入城市资金。默认 0.05（即万分之五），设为 0 表示不向市民收费。需要同时启用「全民金融」附加模组。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EnableUpkeep)), "收取交易所维护费" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EnableUpkeep)), "按城市天际线 1 的证券交易所维护费标准收取（1 级每周 960，逐级提高到 5 级每周 2240）。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EnableTaxBonus)), "启用税率加成" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EnableTaxBonus)), "按交易所等级为金融办公楼提供 2% 至 6% 的税收加成，与城市天际线 1 一致。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TaxBonusScalePercent)), "税率加成强度（%）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TaxBonusScalePercent)), "城市天际线 2 的办公税基与 1 代不同，可用该系数缩放税率加成的实际收入；100% 为标准强度，0% 等同于关闭。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.OnboardingCompleted)), "已完成新手引导" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.OnboardingCompleted)), "勾选后不再自动显示新手引导；取消勾选可在下次打开交易所时重播，也可直接点击面板顶栏的「引导」。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.FundOnboardingCompleted)), "已完成基金引导" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.FundOnboardingCompleted)), "勾选后首次进入「资管」页不再自动显示基金引导；也可在资管页点「引导」重播。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.LoanWriteOffDays)), "坏账核销阈值（逾期天数）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.LoanWriteOffDays)), "市民贷款逾期达到该天数后，未清偿本金、应收利息与应收违约金会被一次性核销为坏账，并结清本轮贷款周期（冷却 30 天后可再次放贷）。设为 0 表示关闭核销。" },
            };
        }

        public void Unload()
        {
        }
    }

    public sealed class LocaleEN : IDictionarySource
    {
        private readonly Setting m_Setting;

        public LocaleEN(Setting setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Skyline Finance Exchange (Cities: Skylines 1 stock system)" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "Trading" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kMarketGroup), "Market" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kFeeGroup), "Trading fees" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kExchangeGroup), "Stock Exchange" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.MaxLeverage)), "Maximum leverage" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.MaxLeverage)), "Highest leverage allowed for stock and futures orders." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TickMinutes)), "Quote interval" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TickMinutes)), "Game minutes between new market quotes." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TradingFeePercent)), "Trading fee (%)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TradingFeePercent)), "Fee charged on notional value when opening and closing a position. Cities: Skylines 1 charged no fees at all; set this to 0 to restore the original behaviour." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.MinimumFee)), "Minimum fee per order" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.MinimumFee)), "Fee floor for a single order. Set to 0 for no minimum." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CitizenFeePercent)), "Citizen trading fee (%)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CitizenFeePercent)), "Fee charged on simulated citizens' automatic trades, based on traded value. The fee goes straight into the city budget. Default 0.05 (5 basis points); set to 0 to charge citizens nothing. Requires the Citizen Finance add-on to be enabled." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EnableUpkeep)), "Charge exchange upkeep" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EnableUpkeep)), "Uses the Cities: Skylines 1 Stock Exchange upkeep values (960 per week at level 1 up to 2240 at level 5)." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EnableTaxBonus)), "Enable tax bonus" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EnableTaxBonus)), "Grants the Cities: Skylines 1 tax bonus of 2% to 6% for financial offices, based on the exchange level." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TaxBonusScalePercent)), "Tax bonus scale (%)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TaxBonusScalePercent)), "Scales the tax bonus payout because the office tax base differs between Cities: Skylines 1 and 2. 100% is the standard strength, 0% disables the payout." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.OnboardingCompleted)), "Onboarding completed" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.OnboardingCompleted)), "When enabled, the onboarding guide no longer opens automatically. Disable it to replay on the next visit, or use the Guide button in the panel toolbar." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.FundOnboardingCompleted)), "Fund guide completed" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.FundOnboardingCompleted)), "When enabled, the fund guide no longer opens automatically on first visit to the Fund tab. Use the Guide button on that tab to replay it." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.LoanWriteOffDays)), "Bad-debt write-off threshold (overdue days)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.LoanWriteOffDays)), "Once a citizen loan is overdue by this many days, the unpaid principal, receivable interest and receivable penalty are written off as bad debt in one step and the loan cycle is settled (a new loan may be issued after a 30-day cooldown). Set to 0 to disable the write-off." },
            };
        }

        public void Unload()
        {
        }
    }
}
