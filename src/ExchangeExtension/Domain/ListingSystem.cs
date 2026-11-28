using System;
using System.Collections.Generic;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>上市申请的处理状态。</summary>
    public static class CandidateStatus
    {
        /// <summary>申请 → 待审批队列。</summary>
        public const string Pending = "pending";

        /// <summary>审批通过并已注册到主模组（计入已上市清单）。</summary>
        public const string Listed = "listed";

        /// <summary>审批通过，但注册到主模组失败（保留在队列里等待重试）。</summary>
        public const string Approved = "approved";

        /// <summary>已驳回。</summary>
        public const string Rejected = "rejected";
    }

    /// <summary>
    /// 一家候选公司（由游戏层的公司扫描登记）。
    /// <see cref="CompanyId"/> 必须**稳定**：同一家公司每次扫描都得到同一个 id，
    /// 这样 <c>RegisterListedCompany</c> 的幂等约束才成立。
    /// </summary>
    [Serializable]
    public sealed class CompanyCandidate
    {
        /// <summary>稳定唯一 id（游戏层用实体 Index 生成，形如 COMP000123）。</summary>
        public string CompanyId;

        /// <summary>显示名（取不到真实品牌名时用稳定的降级名）。</summary>
        public string Name;

        /// <summary>行业/板块（中文，如「工业」「商业」「办公」「仓储」）。</summary>
        public string Sector;

        /// <summary>规模代理：员工容量（WorkProvider.m_MaxWorkers）。</summary>
        public int Scale;

        /// <summary>实际员工数（Employee 子实体计数，扫描时限流采样）。</summary>
        public int Employees;

        /// <summary>建议交易代码（全局唯一、递增）。</summary>
        public string SuggestedSymbol;

        /// <summary>建议发行价（由规模与波动推出）。</summary>
        public double SuggestedPrice;

        /// <summary>建议波动率。</summary>
        public double SuggestedVolatility;

        /// <summary>市场深度代理（员工容量 × 系数）。</summary>
        public double SuggestedDepth;

        /// <summary>是否已达门槛。</summary>
        public bool Eligible;

        /// <summary>未达门槛的原因文案（达标时为空串）。</summary>
        public string Reason;

        /// <summary>见 <see cref="CandidateStatus"/>。</summary>
        public string Status;

        /// <summary>首次登记的游戏日。</summary>
        public int RegisteredDay;

        /// <summary>最近一次扫描更新的游戏日。</summary>
        public int LastSeenDay;

        // ===== 游戏公司实体绑定（玩家核查项）=====
        /// <summary>
        /// 扫描时的游戏公司实体 Index（`CompanyIdFor` 就是从它派生的）；-1 = 未知。
        /// **只存不判**：判定在主模组（<c>ExchangeStore.LinkListedCompanyEntity</c>），
        /// 这样领域层与游戏层永远同一套口径。
        /// </summary>
        public int EntityIndex = -1;

        /// <summary>扫描时的游戏公司实体 Version；与 Index 一起才能确认"还是不是同一家公司"。</summary>
        public int EntityVersion = -1;

        public CompanyCandidate()
        {
            CompanyId = string.Empty;
            Name = string.Empty;
            Sector = string.Empty;
            SuggestedSymbol = string.Empty;
            Reason = string.Empty;
            Status = CandidateStatus.Pending;
        }

        public CompanyCandidate Clone()
        {
            return (CompanyCandidate)MemberwiseClone();
        }
    }

    /// <summary>已上市公司（含上市游戏日与当前价）。</summary>
    [Serializable]
    public sealed class ListedCompany
    {
        public string CompanyId;
        public string Symbol;
        public string Name;
        public string Sector;

        /// <summary>上市游戏日。</summary>
        public int DayIndex;

        /// <summary>发行价（基准价）。</summary>
        public double IssuePrice;

        /// <summary>当前价（由主模组行情回报）。</summary>
        public double Price;

        /// <summary>相对发行价的涨跌幅（%）。</summary>
        public double ChangePercent;

        /// <summary>是否已成功调用主模组注册接口。</summary>
        public bool Registered;

        /// <summary>注册失败原因（成功时为空串）。</summary>
        public string Error;

        // ===== 游戏公司实体绑定（玩家核查项）=====
        //
        // ⚠️ 这里是**镜像**：绑定与"连续未见"判定的权威在主模组（MarketAsset.ListedEntity*）。
        // 本记录只负责两件事：① 注册时把实体 Index/Version 当参数传过去；
        // ② 面板显示/改名后不被游戏名覆盖时的本地判断（PlayerRenamed）。

        /// <summary>上市时绑定的游戏公司实体 Index；-1 = 未绑定。</summary>
        public int EntityIndex = -1;

        /// <summary>上市时绑定的游戏公司实体 Version；-1 = 未绑定。</summary>
        public int EntityVersion = -1;

        /// <summary>最近一次扫描命中该实体的游戏日；-1 = 从未命中。</summary>
        public int LastSeenDay = -1;

        /// <summary>玩家是否手动改过名；true ⇒ 游戏名不再覆盖本记录的 Name。</summary>
        public bool PlayerRenamed;

        public ListedCompany()
        {
            CompanyId = string.Empty;
            Symbol = string.Empty;
            Name = string.Empty;
            Sector = string.Empty;
            Error = string.Empty;
        }

        public ListedCompany Clone()
        {
            return (ListedCompany)MemberwiseClone();
        }
    }

    /// <summary>
    /// 上市系统：候选公司登记表、规模评估、门槛判定、申请 → 待审批队列、审批通过/驳回。
    /// 纯规则，可单测。
    /// </summary>
    public static class ListingSystem
    {
        /// <summary>默认规模门槛（员工容量）。已确认为 200，并做成设置项。</summary>
        public const int kDefaultThreshold = 200;

        /// <summary>员工数达到容量的多少比例才算「用工饱满」（仅用于文案）。</summary>
        public const double kStaffedRatio = 0.5d;

        /// <summary>规模门槛的合法区间。</summary>
        public const int kMinThreshold = 1;
        public const int kMaxThreshold = 100000;

        /// <summary>交易代码前缀。</summary>
        public const string kSymbolPrefix = "LCL";

        /// <summary>
        /// 未绑定游戏实体的哨兵值（与主模组 <c>ListedCompanyLink.kUnbound</c> 同为 -1）。
        /// 本类的字面量不引用主模组领域层，保持"扩展领域层可独立编译 / 可单测"。
        /// </summary>
        public const int kUnboundEntity = -1;

        /// <summary>
        /// 候选公司**连续多少日没被扫描到**就不再允许审批上市。
        /// ⚠️ 与主模组 <c>ListedCompanyLink.kMissingDaysBeforeSuspend</c> 同值（5），但**用途不同**：
        /// 那个管"已上市公司停牌"，这个管"过期候选不许新审批"。要改就两处一起改。
        /// </summary>
        public const int kStaleCandidateDays = 5;

        /// <summary>稳定 id 前缀。</summary>
        public const string kCompanyIdPrefix = "COMP";

        /// <summary>由实体序号生成稳定的 companyId（同一公司永远得到同一个 id）。</summary>
        public static string CompanyIdFor(int entityIndex)
        {
            int index = entityIndex < 0 ? 0 : entityIndex;
            return kCompanyIdPrefix + index.ToString("D6");
        }

        /// <summary>由序号生成交易代码。</summary>
        public static string SymbolFor(int symbolIndex)
        {
            int index = symbolIndex < 1 ? 1 : symbolIndex;
            return kSymbolPrefix + index.ToString();
        }

        /// <summary>规模门槛判定。</summary>
        public static bool IsEligible(int scale, int threshold)
        {
            int gate = threshold <= 0 ? kDefaultThreshold : threshold;
            return scale >= gate;
        }

        /// <summary>未达门槛的原因文案（达标时返回空串）。</summary>
        public static string ReasonFor(int scale, int threshold)
        {
            if (IsEligible(scale, threshold))
            {
                return string.Empty;
            }

            int gate = threshold <= 0 ? kDefaultThreshold : threshold;
            return "员工容量 " + scale + " < 门槛 " + gate;
        }

        /// <summary>
        /// 按规模推导建议发行价。规模是企业体量的代理，
        /// 用平方根压缩量纲，保证同一规模永远得到同一个价格（可复现）。
        /// </summary>
        public static double SuggestedPrice(int scale)
        {
            double value = scale < 0 ? 0d : scale;
            double price = 5d + Math.Sqrt(value) * 0.9d;
            return ExtensionRules.Clamp(price, 1d, 100000d);
        }

        /// <summary>
        /// 按规模推导建议市场深度（未平仓规模代理）。
        ///
        /// 口径见 <see cref="ListingValuation"/>：原先 25×scale 让本地公司市值比内置标的低
        /// 1~2 个数量级（指数里几乎不可见，scale=10000 仅 0.078%）；现按
        /// <see cref="ListingValuation.kDepthPerScale"/> = 800 标定，三档规模与内置标的同量级。
        /// ⚠️ 只改这一个口径：股本仍由 `MarketEngine.EnsureShares` 反推，
        ///    限售 / 换手率 / 异动 / 龙虎榜 全部自动跟着市值走。
        /// </summary>
        public static double SuggestedDepth(int scale)
        {
            return ListingValuation.DepthFor(scale);
        }

        /// <summary>按规模推导建议波动率（规模越大越稳）。</summary>
        public static double SuggestedVolatility(int scale)
        {
            double value = scale < 0 ? 0d : scale;
            double volatility = 0.25d / (1d + Math.Sqrt(value) / 10d);
            return ExtensionRules.Clamp(volatility, 0.01d, 0.5d);
        }

        /// <summary>
        /// 登记（或刷新）一家候选公司。**幂等**：同一 companyId 重复登记只更新度量，
        /// 不新增条目，也不会覆盖已上市/已驳回的状态。
        /// </summary>
        /// <param name="state">监管状态。</param>
        /// <param name="companyId">稳定 id。</param>
        /// <param name="name">显示名。</param>
        /// <param name="sector">行业。</param>
        /// <param name="scale">规模（员工容量）。</param>
        /// <param name="employees">实际员工数。</param>
        /// <param name="dayIndex">当前游戏日。</param>
        /// <param name="added">true 表示本次新增，false 表示刷新了已有条目。</param>
        public static bool Register(
            RegulationState state,
            string companyId,
            string name,
            string sector,
            int scale,
            int employees,
            int dayIndex,
            out bool added)
        {
            // 保留旧签名（其它调用方零影响）：不传实体 = 未绑定。
            return Register(
                state, companyId, name, sector, scale, employees, dayIndex,
                kUnboundEntity, kUnboundEntity, out added);
        }

        /// <summary>
        /// 登记（或刷新）一家候选公司，并记下它的**游戏实体引用**（Index + Version）。
        /// 与旧重载同一套幂等语义；多出来的两栏只用于"这家公司还是不是同一家"的判定。
        /// </summary>
        public static bool Register(
            RegulationState state,
            string companyId,
            string name,
            string sector,
            int scale,
            int employees,
            int dayIndex,
            int entityIndex,
            int entityVersion,
            out bool added)
        {
            added = false;
            if (state == null || string.IsNullOrEmpty(companyId))
            {
                return false;
            }

            state.EnsureInitialized();

            int threshold = state.ListingThreshold;
            CompanyCandidate existing = FindCandidate(state, companyId);
            if (existing != null)
            {
                if (!string.IsNullOrEmpty(name))
                {
                    existing.Name = name;
                }

                if (!string.IsNullOrEmpty(sector))
                {
                    existing.Sector = sector;
                }

                existing.Scale = scale;
                existing.Employees = employees;
                existing.LastSeenDay = dayIndex;
                existing.EntityIndex = entityIndex;
                existing.EntityVersion = entityVersion;
                existing.Eligible = IsEligible(scale, threshold);
                existing.Reason = ReasonFor(scale, threshold);
                return true;
            }

            CompanyCandidate candidate = new CompanyCandidate();
            candidate.CompanyId = companyId;
            candidate.Name = string.IsNullOrEmpty(name) ? companyId : name;
            candidate.Sector = string.IsNullOrEmpty(sector) ? "其他" : sector;
            candidate.Scale = scale;
            candidate.Employees = employees;
            candidate.EntityIndex = entityIndex;
            candidate.EntityVersion = entityVersion;
            candidate.Status = CandidateStatus.Pending;
            candidate.RegisteredDay = dayIndex;
            candidate.LastSeenDay = dayIndex;
            candidate.Eligible = IsEligible(scale, threshold);
            candidate.Reason = ReasonFor(scale, threshold);
            candidate.SuggestedPrice = SuggestedPrice(scale);
            candidate.SuggestedDepth = SuggestedDepth(scale);
            candidate.SuggestedVolatility = SuggestedVolatility(scale);

            // 交易代码只在**新增**时分配，保证同一公司代码稳定不漂移。
            candidate.SuggestedSymbol = SymbolFor(state.NextSymbolIndex);
            state.NextSymbolIndex = state.NextSymbolIndex + 1;

            state.Candidates.Add(candidate);
            added = true;
            return true;
        }

        /// <summary>
        /// 待审批队列：**只列"待审批"状态**的申请。
        /// 审批通过但尚未在上市清单里的（理论上的中间态）以及已上市/已驳回的都不列出，
        /// 这与契约 §2 的 `listings.pending`（待审批队列）语义一致。
        /// </summary>
        public static List<CompanyCandidate> Pending(RegulationState state)
        {
            List<CompanyCandidate> pending = new List<CompanyCandidate>();
            if (state == null || state.Candidates == null)
            {
                return pending;
            }

            for (int i = 0; i < state.Candidates.Count; i++)
            {
                CompanyCandidate candidate = state.Candidates[i];
                if (candidate == null)
                {
                    continue;
                }

                if (!string.Equals(candidate.Status, CandidateStatus.Pending, StringComparison.Ordinal))
                {
                    continue;
                }

                pending.Add(candidate);
            }

            return pending;
        }

        /// <summary>
        /// 申请已批准、但注册到主模组尚未成功的公司。
        /// 游戏层用它做重试；界面**不应该**把它们放回待审批队列。
        /// </summary>
        public static List<CompanyCandidate> AwaitingRegistration(RegulationState state)
        {
            List<CompanyCandidate> waiting = new List<CompanyCandidate>();
            if (state == null || state.Candidates == null)
            {
                return waiting;
            }

            for (int i = 0; i < state.Candidates.Count; i++)
            {
                CompanyCandidate candidate = state.Candidates[i];
                if (candidate == null)
                {
                    continue;
                }

                if (string.Equals(candidate.Status, CandidateStatus.Approved, StringComparison.Ordinal))
                {
                    waiting.Add(candidate);
                }
            }

            return waiting;
        }

        /// <summary>已上市清单。</summary>
        public static List<ListedCompany> Listed(RegulationState state)
        {
            List<ListedCompany> listed = new List<ListedCompany>();
            if (state == null || state.Listed == null)
            {
                return listed;
            }

            for (int i = 0; i < state.Listed.Count; i++)
            {
                if (state.Listed[i] != null)
                {
                    listed.Add(state.Listed[i]);
                }
            }

            return listed;
        }

        public static CompanyCandidate FindCandidate(RegulationState state, string companyId)
        {
            if (state == null || state.Candidates == null || string.IsNullOrEmpty(companyId))
            {
                return null;
            }

            for (int i = 0; i < state.Candidates.Count; i++)
            {
                CompanyCandidate candidate = state.Candidates[i];
                if (candidate != null && string.Equals(candidate.CompanyId, companyId, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }

            return null;
        }

        public static ListedCompany FindListed(RegulationState state, string companyId)
        {
            if (state == null || state.Listed == null || string.IsNullOrEmpty(companyId))
            {
                return null;
            }

            for (int i = 0; i < state.Listed.Count; i++)
            {
                ListedCompany listed = state.Listed[i];
                if (listed != null && string.Equals(listed.CompanyId, companyId, StringComparison.Ordinal))
                {
                    return listed;
                }
            }

            return null;
        }

        /// <summary>
        /// 改名：把已上市公司记录里的 <see cref="ListedCompany.Name"/> 换成 <paramref name="newName"/>。
        ///
        /// **纯规则**：长度 / 控制字符 / 重名等校验由**主模组** <c>ExchangeStore.RenameListedCompany</c>
        /// 负责（它是名字的唯一事实来源），这里只做「去首尾空白 + 写进面板记录」，
        /// 让面板在改名成功后下一帧就显示新名字。
        /// 找不到该公司、或新名字去空白后为空 ⇒ 返回 false 且**不动任何数据**。
        /// </summary>
        public static bool RenameListed(RegulationState state, string companyId, string newName)
        {
            ListedCompany listed = FindListed(state, companyId);
            if (listed == null)
            {
                return false;
            }

            string trimmed = newName == null ? string.Empty : newName.Trim();
            if (trimmed.Length == 0)
            {
                return false;
            }

            listed.Name = trimmed;
            // 玩家改过名 ⇒ 打标记：此后**游戏内改名不再覆盖**这一栏
            //（主模组那边同名标记是 MarketAsset.ListedPlayerRenamed，两边一起置位）。
            listed.PlayerRenamed = true;
            return true;
        }

        /// <summary>
        /// **一键审批**：批准所有**已达门槛且尚未上市**的公司。
        ///
        /// 语义（界面的「一键审批」按钮）：
        /// <list type="bullet">
        /// <item><description>未达门槛 → **跳过**（计入 <paramref name="skipped"/>）；</description></item>
        /// <item><description>已上市 / 已批准待注册 / 已驳回 → **跳过**（幂等，绝不重复登记）；</description></item>
        /// <item><description>其余达标公司 → 全部批准（走 <see cref="Approve"/>，行为与单个批准完全一致）。</description></item>
        /// </list>
        ///
        /// <paramref name="maxBatch"/> &gt; 0 时单次最多批准这么多家（界面可分批调用并显示进度）。
        /// 返回本次批准的家数。
        /// </summary>
        public static int ApproveEligible(
            RegulationState state, int dayIndex, int maxBatch, out int approved, out int skipped)
        {
            approved = 0;
            skipped = 0;

            if (state == null)
            {
                return 0;
            }

            state.EnsureInitialized();

            int limit = maxBatch <= 0 ? int.MaxValue : maxBatch;
            int total = state.Candidates == null ? 0 : state.Candidates.Count;

            for (int i = 0; i < total; i++)
            {
                CompanyCandidate candidate = state.Candidates[i];
                if (candidate == null)
                {
                    continue;
                }

                if (!IsEligible(candidate.Scale, state.ListingThreshold))
                {
                    skipped += 1;
                    continue;
                }

                if (string.Equals(candidate.Status, CandidateStatus.Listed, StringComparison.Ordinal)
                    || string.Equals(candidate.Status, CandidateStatus.Approved, StringComparison.Ordinal)
                    || string.Equals(candidate.Status, CandidateStatus.Rejected, StringComparison.Ordinal))
                {
                    // 幂等：已上市 / 待注册 / 已驳回 都不再动。
                    skipped += 1;
                    continue;
                }

                if (approved >= limit)
                {
                    // 本批额度用完：剩下的留到下一批（界面据此显示进度）。
                    skipped += 1;
                    continue;
                }

                string error;
                if (Approve(state, candidate.CompanyId, dayIndex, out error))
                {
                    approved += 1;
                }
                else
                {
                    skipped += 1;
                }
            }

            return approved;
        }

        /// <summary>
        /// 审批通过。**幂等**：已上市/已注册的重复调用返回 false，且不重复登记。
        /// 首次通过时把状态置为 <see cref="CandidateStatus.Approved"/> 并写入已上市清单，
        /// 注册结果由 <see cref="MarkRegistration"/> 回填。
        /// </summary>
        public static bool Approve(RegulationState state, string companyId, int dayIndex, out string error)
        {
            error = string.Empty;

            if (state == null)
            {
                error = "状态未初始化";
                return false;
            }

            CompanyCandidate candidate = FindCandidate(state, companyId);
            if (candidate == null)
            {
                error = "未找到该公司申请";
                return false;
            }

            if (string.Equals(candidate.Status, CandidateStatus.Listed, StringComparison.Ordinal))
            {
                error = "该公司已上市";
                return false;
            }

            if (string.Equals(candidate.Status, CandidateStatus.Rejected, StringComparison.Ordinal))
            {
                error = "该公司申请已被驳回";
                return false;
            }

            if (string.Equals(candidate.Status, CandidateStatus.Approved, StringComparison.Ordinal))
            {
                // 已批准但注册尚未成功（主模组缺失等），允许重试注册，但不算新的通过。
                error = "已在待注册队列中";
                return false;
            }

            if (!candidate.Eligible)
            {
                error = "未达规模门槛：" + candidate.Reason;
                return false;
            }

            // 过期候选**不许**上市（玩家核查项 ⑤）：
            // 候选池是持久化快照，公司消失后条目**不会被自动删除**（扫描只增不删）。
            // 不拦的话，玩家可以在若干天后把一家"早已不在城里"的公司审批上市 ——
            // 那就又变回"凭空造一家"（审计第 ⑤ 问的缺口）。
            // 轮转扫描保证正常公司每 ceil(N/400) 天被扫到一次，因此连续 5 天没扫到
            // 基本可以断定它不在了。LastSeenDay <= 0 = 旧存档/未知 ⇒ **不拦**（兼容优先）。
            if (candidate.LastSeenDay > 0
                && dayIndex > candidate.LastSeenDay
                && dayIndex - candidate.LastSeenDay >= kStaleCandidateDays)
            {
                error = "该公司已连续 " + (dayIndex - candidate.LastSeenDay)
                    + " 个游戏日未被扫描到（可能已不存在），请驳回或等下次扫描";
                return false;
            }

            candidate.Status = CandidateStatus.Approved;

            ListedCompany listed = new ListedCompany();
            listed.CompanyId = candidate.CompanyId;
            listed.Symbol = candidate.SuggestedSymbol;
            listed.Name = candidate.Name;
            listed.Sector = candidate.Sector;
            listed.DayIndex = dayIndex;
            listed.IssuePrice = candidate.SuggestedPrice;
            listed.Price = candidate.SuggestedPrice;
            listed.ChangePercent = 0d;
            listed.Registered = false;
            // 实体绑定随候选一起带进"已上市"记录：注册到主模组时要用它，
            // 否则主模组只能拿到一个未绑定的公司（上市公司就又变回"纯账目"了）。
            listed.EntityIndex = candidate.EntityIndex;
            listed.EntityVersion = candidate.EntityVersion;
            listed.LastSeenDay = candidate.LastSeenDay;
            state.Listed.Add(listed);
            return true;
        }

        /// <summary>
        /// 回填注册结果：成功则标记为「已上市」，失败则保留在待注册队列里等下次重试。
        /// </summary>
        public static bool MarkRegistration(RegulationState state, string companyId, bool registered, string error)
        {
            if (state == null || string.IsNullOrEmpty(companyId))
            {
                return false;
            }

            CompanyCandidate candidate = FindCandidate(state, companyId);
            ListedCompany listed = FindListed(state, companyId);
            if (listed == null)
            {
                return false;
            }

            listed.Registered = registered;
            listed.Error = registered ? string.Empty : (error == null ? string.Empty : error);

            if (candidate != null)
            {
                candidate.Status = registered ? CandidateStatus.Listed : CandidateStatus.Approved;
            }

            return true;
        }

        /// <summary>
        /// **扫描命中一家公司**（玩家核查项）：登记/刷新候选；若它**已上市**，再同步
        /// "今天见到它"的三件事 —— 实体引用、计时器、面板名字。
        ///
        /// 输出：
        /// <paramref name="listed"/> = 它是否已在上市清单里（调用方据此决定要不要走桥接）；
        /// <paramref name="nameChanged"/> = 面板名是否被游戏名刷新了
        /// （玩家改过名的**不会**被刷新，见 <see cref="ListedCompany.PlayerRenamed"/>）。
        ///
        /// ⚠️ 本方法**纯规则**：只改内存里的登记表，绝不调主模组 / 桥接
        /// （跨层调用由游戏层的 CompanyScanner 负责）。
        /// </summary>
        public static bool Touch(
            RegulationState state,
            string companyId,
            string name,
            string sector,
            int scale,
            int employees,
            int entityIndex,
            int entityVersion,
            int dayIndex,
            out bool added,
            out bool listed,
            out bool nameChanged)
        {
            listed = false;
            nameChanged = false;

            if (!Register(
                    state, companyId, name, sector, scale, employees, dayIndex,
                    entityIndex, entityVersion, out added))
            {
                return false;
            }

            ListedCompany record = FindListed(state, companyId);
            if (record == null)
            {
                return true;
            }

            listed = true;

            // 实体被替换（同 Index 不同 Version = Index 被新公司复用；或 Index 直接变了）：
            // 判定与停牌**都归主模组**，这里刻意**不覆盖**镜像、也不改名字 ——
            // 否则面板会拿"新公司"的名字盖在那条已经该停牌的老标的上。
            bool replaced = (record.EntityIndex >= 0 && record.EntityIndex != entityIndex)
                || (record.EntityIndex == entityIndex
                    && record.EntityVersion >= 0
                    && entityVersion >= 0
                    && record.EntityVersion != entityVersion);
            if (replaced)
            {
                return true;
            }

            record.EntityIndex = entityIndex;
            record.EntityVersion = entityVersion;
            record.LastSeenDay = dayIndex;

            string trimmed = name == null ? string.Empty : name.Trim();
            if (!record.PlayerRenamed
                && trimmed.Length > 0
                && !string.Equals(record.Name, trimmed, StringComparison.Ordinal))
            {
                record.Name = trimmed;
                nameChanged = true;
            }

            return true;
        }

        /// <summary>
        /// 驳回申请。**幂等**：已驳回返回 false；已上市公司不可驳回。
        /// </summary>
        public static bool Reject(RegulationState state, string companyId, out string error)
        {
            error = string.Empty;

            if (state == null)
            {
                error = "状态未初始化";
                return false;
            }

            CompanyCandidate candidate = FindCandidate(state, companyId);
            if (candidate == null)
            {
                error = "未找到该公司申请";
                return false;
            }

            if (string.Equals(candidate.Status, CandidateStatus.Listed, StringComparison.Ordinal))
            {
                error = "该公司已上市，不能驳回";
                return false;
            }

            if (string.Equals(candidate.Status, CandidateStatus.Rejected, StringComparison.Ordinal))
            {
                error = "该公司申请已被驳回";
                return false;
            }

            if (string.Equals(candidate.Status, CandidateStatus.Approved, StringComparison.Ordinal))
            {
                error = "该公司已批准，不能驳回";
                return false;
            }

            candidate.Status = CandidateStatus.Rejected;
            return true;
        }

        /// <summary>
        /// 用主模组行情刷新已上市公司的现价与涨跌幅。
        /// 传 <paramref name="found"/> = false 表示主模组未返回该标的，保持原值不动。
        /// </summary>
        public static bool UpdateQuote(RegulationState state, string companyId, double price, bool found)
        {
            if (!found)
            {
                return false;
            }

            ListedCompany listed = FindListed(state, companyId);
            if (listed == null)
            {
                return false;
            }

            listed.Price = price;
            if (listed.IssuePrice > 0.000001d)
            {
                listed.ChangePercent = (price - listed.IssuePrice) / listed.IssuePrice * 100d;
            }
            else
            {
                listed.ChangePercent = 0d;
            }

            return true;
        }

        /// <summary>把门槛夹到合法区间。</summary>
        public static int NormalizeThreshold(int threshold)
        {
            return (int)ExtensionRules.Clamp(threshold, kMinThreshold, kMaxThreshold);
        }
    }
}
