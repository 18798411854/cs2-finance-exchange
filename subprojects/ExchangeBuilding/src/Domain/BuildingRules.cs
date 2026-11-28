using System;
using System.Collections.Generic;
using System.Text;

namespace ExchangeBuilding.Domain
{
    /// <summary>候选建筑（枚举出来的只读快照）。</summary>
    public sealed class BuildingCandidate
    {
        public string Name;
        public int LotWidth;
        public int LotHeight;
        public float Height;
        public bool HasServiceObject;
        public bool HasUniqueObject;
        public bool HasServiceUpgrade;
        public bool HasSignatureBuilding;

        /// <summary>
        /// 是否带 <c>PlaceableObjectData</c>（**可手动放置**的标记，含建造费）。
        /// 只有它存在，建造工具与菜单才会接受这个 prefab。
        /// </summary>
        public bool HasPlaceableObject;

        /// <summary>
        /// 是否带 <c>SpawnableBuildingData</c>（**区划建筑**标记）。
        /// 有它 ⇒ 这类建筑只会随区划自动生成，**不会出现在手动建造菜单**。
        /// </summary>
        public bool HasSpawnableBuilding;

        /// <summary>
        /// 是否带 <c>UIObjectData</c> 且 <c>m_Group</c> 非空 ⇒ 在建造菜单里有归属分类。
        /// </summary>
        public bool HasUIGroup;

        /// <summary>
        /// 是否**自带** <c>Locked</c>（模板本身处于未解锁状态）。
        /// 这种模板派生出来的克隆体很可能也带上 Locked ⇒ 建造菜单永远看不到它，必须排除。
        /// </summary>
        public bool HasLocked;

        /// <summary>菜单分组名（如 LargeParks），仅日志与调试用。</summary>
        public string MenuGroupName = string.Empty;

        /// <summary>建造费（来自 <c>PlaceableObjectData.m_ConstructionCost</c>，仅日志用）。</summary>
        public int ConstructionCost;

        /// <summary>是否被判定为"区划专属"（有 SpawnableBuildingData）。</summary>
        public bool IsZoned()
        {
            return HasSpawnableBuilding;
        }

        public int LotArea()
        {
            return LotWidth * LotHeight;
        }

        public string LotText()
        {
            return LotWidth + "x" + LotHeight + " (" + LotArea() + " 格²)";
        }
    }

    /// <summary>
    /// 「每城一个」的判定结果。
    /// </summary>
    public sealed class PresenceDecision
    {
        /// <summary>城市里现有的交易中心数量（不含已摧毁/已删除）。</summary>
        public int Count;

        /// <summary>是否已有至少一座（⇒ 菜单应被遮蔽）。</summary>
        public bool HasAny;

        /// <summary>要保留的那座（最早建成的）。</summary>
        public EntityRef Keep;

        /// <summary>要拆除的多余座（保留最早）。</summary>
        public List<EntityRef> Remove;
    }

    /// <summary>
    /// 建筑的轻量引用（领域层不引用 Unity.Entities，用 index+version 表示）。
    /// </summary>
    public struct EntityRef
    {
        public int Index;
        public int Version;
        public int Sequence;

        public bool IsValid()
        {
            return Index >= 0;
        }

        public static EntityRef Invalid()
        {
            EntityRef reference = new EntityRef();
            reference.Index = -1;
            reference.Version = 0;
            reference.Sequence = -1;
            return reference;
        }
    }

    /// <summary>
    /// 交易中心的纯规则：模板挑选 + 每城一个 + 两条效果。
    ///
    /// 全部是**纯函数**，离线单测覆盖；游戏层只负责把真实数据喂进来、把结果照做。
    /// </summary>
    public static class BuildingRules
    {
        // =====================================================================
        // 模板挑选（探针两轮实测后定稿）
        // =====================================================================

        public static int LotArea(int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                return 0;
            }

            return width * height;
        }

        public static bool IsLotInRange(int width, int height)
        {
            int area = LotArea(width, height);
            return area >= BuildingCatalog.kMinLotArea && area <= BuildingCatalog.kMaxLotArea;
        }

        public static bool CountsHeight(float height)
        {
            return height > 0f && height < 500f;
        }

        public static bool IsHeightPreferred(float height)
        {
            return height >= BuildingCatalog.kMinPreferredHeight && height <= BuildingCatalog.kMaxPreferredHeight;
        }

        /// <summary>能否作为模板；不满足时给出原因（日志要能看懂）。</summary>
        public static bool IsUsable(BuildingCandidate candidate, out string reason)
        {
            reason = string.Empty;

            if (candidate == null)
            {
                reason = "null";
                return false;
            }

            if (string.IsNullOrEmpty(candidate.Name))
            {
                reason = "无名字";
                return false;
            }

            if (candidate.HasServiceUpgrade)
            {
                reason = "升级扩建件（不能独立存在）";
                return false;
            }

            if (candidate.HasSignatureBuilding)
            {
                reason = "签名建筑（带解锁/成就链）";
                return false;
            }

            if (candidate.HasUniqueObject)
            {
                reason = "已经是独特建筑";
                return false;
            }

            // 注意：**不能**因为带 ServiceObjectData 就否决 —— 公园/广场这类可放置的通用建筑
            // 同样带服务属性。真正的服务机构由下面的名字排除名单（FireStation/Police/Hospital…）挡住。

            if (BuildingCatalog.IsExcludedName(candidate.Name))
            {
                reason = "名字命中排除名单（独特功能/重工业/交通设施/住宅）";
                return false;
            }

            // ===== 可手动放置（这是玩家实测"菜单里找不到"的根因）=====
            // 注意：**不排除**自带 Locked 的模板。
            // 大量可手动放置的公园/广场本身就是 IsUnlockable（带 Locked），
            // 一旦在选型阶段拒掉，就会落到"一个模板都选不出来"。
            // 正确分工：**让 locked 模板进来** → 克隆之后由 StripLocked 摘掉 Locked → 菜单可见。
            if (candidate.IsZoned())
            {
                reason = "区划建筑（zoned growable）：只会随区划自动生成，不会出现在建造菜单";
                return false;
            }

            if (!candidate.HasPlaceableObject)
            {
                reason = "没有 PlaceableObjectData：不是可手动放置的建筑";
                return false;
            }

            if (!candidate.HasUIGroup)
            {
                reason = "没有 UIObjectData 菜单分组：菜单里没有它的位置";
                return false;
            }

            int area = candidate.LotArea();
            if (area < BuildingCatalog.kMinLotArea)
            {
                reason = "占地太小（" + area + " 格² < " + BuildingCatalog.kMinLotArea + "）";
                return false;
            }

            if (area > BuildingCatalog.kMaxLotArea)
            {
                reason = "占地太大（" + area + " 格² > " + BuildingCatalog.kMaxLotArea + "，巨型设施不要）";
                return false;
            }

            return true;
        }

        /// <summary>
        /// 打分：落在目标区间加分，按"离理想体量多远"扣分。
        /// **不用"越大越好"** —— 探针第一轮就是被巨型工业带偏的。
        /// </summary>
        public static int Score(BuildingCandidate candidate)
        {
            if (candidate == null)
            {
                return int.MinValue;
            }

            int area = candidate.LotArea();
            int score = 1000;

            int distance = area - BuildingCatalog.kIdealLotArea;
            if (distance < 0)
            {
                distance = -distance;
            }

            score -= distance * 10;

            // ===== 名字：机构感加分 / 装饰公园重罚（都不是排除，保证候选池不空）=====
            if (BuildingCatalog.IsDiscouragedName(candidate.Name))
            {
                score -= 5000;
            }

            if (BuildingCatalog.IsPreferredName(candidate.Name))
            {
                score += 800;
            }

            // ===== 高度：已知 < 20 m 重罚；≥ 35 m 加分 =====
            if (CountsHeight(candidate.Height))
            {
                if (candidate.Height < BuildingCatalog.kMinCredibleHeight)
                {
                    score -= 3000;
                }
                else if (candidate.Height >= 35f)
                {
                    score += 600;
                }
            }

            if (CountsHeight(candidate.Height) && IsHeightPreferred(candidate.Height))
            {
                score += 300;
            }

            // ===== 占地 ≥ 6x6（36 格²）加分：气派 =====
            if (candidate.LotArea() >= 36)
            {
                score += 400;
            }

            // 带服务属性（公园/广场也有）只轻微降权。
            if (candidate.HasServiceObject)
            {
                score -= 200;
            }

            int level = ParseTrailingLevel(candidate.Name);
            if (level > 0)
            {
                score += level * 50;
            }

            return score;
        }

        /// <summary>从 `..._L5_6x6` 这类名字里解析 L{n}；解析不到返回 0。</summary>
        public static int ParseTrailingLevel(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return 0;
            }

            int index = name.IndexOf("_L", StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return 0;
            }

            int value = 0;
            bool any = false;
            for (int i = index + 2; i < name.Length; i++)
            {
                char c = name[i];
                if (c < '0' || c > '9')
                {
                    break;
                }

                value = value * 10 + (c - '0');
                any = true;

                if (value > 99)
                {
                    return 0;
                }
            }

            return any ? value : 0;
        }

        /// <summary>
        /// 模板挑选的结果（含"来源"信息，便于日志与界面判断）。
        /// </summary>
        public sealed class TemplateChoice
        {
            /// <summary>候选列表里的下标；-1 表示没有可用模板。</summary>
            public int Index = -1;

            /// <summary>选中的 prefab 名（为空表示没选到）。</summary>
            public string Name = string.Empty;

            /// <summary>true = 用了显式覆盖名（设置里的 PreferredTemplateName）。</summary>
            public bool FromOverride;

            /// <summary>true = 填了覆盖名但没用上（不存在或不可用），已回退到打分。</summary>
            public bool OverrideMissed;

            /// <summary>覆盖名没生效时的原因（给 WARN 用）。</summary>
            public string OverrideMissedReason = string.Empty;
        }

        /// <summary>
        /// 带**显式覆盖**的模板挑选：
        ///   * 覆盖名非空且能精确匹配（忽略大小写）且该候选可用 ⇒ **就用它**（FromOverride = true）；
        ///   * 覆盖名匹配到了但不可用（区划建筑/带 signature 等）⇒ 回退打分并把原因放进 OverrideMissedReason；
        ///   * 覆盖名根本不存在 ⇒ 回退打分并标记 OverrideMissed。
        ///
        /// 这样玩家报一个 prefab 名，只需要改**一个字符串**，零代码风险。
        /// </summary>
        public static TemplateChoice Choose(List<BuildingCandidate> candidates, string overrideName)
        {
            TemplateChoice choice = new TemplateChoice();

            bool hasOverride = !string.IsNullOrEmpty(overrideName);
            if (hasOverride)
            {
                string wanted = overrideName.Trim();
                if (wanted.Length > 0)
                {
                    int matchedIndex = -1;
                    BuildingCandidate matched = null;
                    for (int i = 0; i < (candidates == null ? 0 : candidates.Count); i++)
                    {
                        BuildingCandidate candidate = candidates[i];
                        if (candidate != null
                            && string.Equals(candidate.Name, wanted, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedIndex = i;
                            matched = candidate;
                            break;
                        }
                    }

                    if (matchedIndex >= 0)
                    {
                        string reason;
                        if (IsUsable(matched, out reason))
                        {
                            choice.Index = matchedIndex;
                            choice.Name = matched.Name;
                            choice.FromOverride = true;
                            return choice;
                        }

                        choice.OverrideMissed = true;
                        choice.OverrideMissedReason = "覆盖名「" + wanted + "」存在但不可用：" + reason;
                    }
                    else
                    {
                        choice.OverrideMissed = true;
                        choice.OverrideMissedReason = "覆盖名「" + wanted + "」在建筑 prefab 里找不到";
                    }
                }
            }

            int best = PickBest(candidates);
            if (best >= 0)
            {
                choice.Index = best;
                choice.Name = candidates[best].Name;
            }

            return choice;
        }

        /// <summary>挑一个模板：优先"名字有机构气质"的候选，没有才降级。返回下标，-1 表示没有。</summary>
        public static int PickBest(List<BuildingCandidate> candidates)
        {
            int preferred = PickBestInternal(candidates, true);
            if (preferred >= 0)
            {
                return preferred;
            }

            return PickBestInternal(candidates, false);
        }

        private static int PickBestInternal(List<BuildingCandidate> candidates, bool requirePreferredName)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return -1;
            }

            int bestIndex = -1;
            int bestScore = int.MinValue;
            string bestName = null;

            for (int i = 0; i < candidates.Count; i++)
            {
                BuildingCandidate candidate = candidates[i];
                string reason;
                if (!IsUsable(candidate, out reason))
                {
                    continue;
                }

                if (requirePreferredName && !BuildingCatalog.IsPreferredName(candidate.Name))
                {
                    continue;
                }

                int score = Score(candidate);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIndex = i;
                    bestName = candidate.Name;
                    continue;
                }

                if (score == bestScore && bestIndex >= 0 && string.CompareOrdinal(candidate.Name, bestName) < 0)
                {
                    bestIndex = i;
                    bestName = candidate.Name;
                }
            }

            return bestIndex;
        }

        /// <summary>
        /// 为什么选中它 —— 给日志用的一句话（命中哪些加分 / 是否走了兜底）。
        /// </summary>
        public static string ExplainChoice(BuildingCandidate candidate, bool fromOverride)
        {
            if (candidate == null)
            {
                return "(none)";
            }

            StringBuilder builder = new StringBuilder();
            builder.Append(fromOverride ? "覆盖名命中" : "自动打分");

            if (BuildingCatalog.IsDiscouragedName(candidate.Name))
            {
                builder.Append(" | 含装饰/体育词(-5000)");
            }

            if (BuildingCatalog.IsPreferredName(candidate.Name))
            {
                builder.Append(" | 机构词(+800)");
            }

            if (CountsHeight(candidate.Height))
            {
                if (candidate.Height < BuildingCatalog.kMinCredibleHeight)
                {
                    builder.Append(" | 太矮(-3000)");
                }
                else if (candidate.Height >= 35f)
                {
                    builder.Append(" | 高度>=35m(+600)");
                }

                if (IsHeightPreferred(candidate.Height))
                {
                    builder.Append(" | 高度在30-80m(+300)");
                }
            }
            else
            {
                builder.Append(" | 高度未知");
            }

            if (candidate.LotArea() >= 36)
            {
                builder.Append(" | 占地>=6x6(+400)");
            }

            int distance = candidate.LotArea() - BuildingCatalog.kIdealLotArea;
            if (distance < 0)
            {
                distance = -distance;
            }

            builder.Append(" | 离理想48格2差" + distance + "(-" + (distance * 10) + ")");

            if (candidate.HasServiceObject)
            {
                builder.Append(" | 服务属性(-200)");
            }

            int level = ParseTrailingLevel(candidate.Name);
            if (level > 0)
            {
                builder.Append(" | 等级L" + level + "(+" + (level * 50) + ")");
            }

            builder.Append(" | 总分=" + Score(candidate));
            return builder.ToString();
        }

        /// <summary>
        /// 菜单分组该用哪个：优先模板自带的；模板没有就用兜底分组（`LargeParks`）。
        ///
        /// 为什么需要：`AddPrefab` 只建实体、不拷数据 ⇒ 克隆体的 `UIObjectData.m_Group`
        /// 可能为 `Entity.Null`（实测 `ChirperPark03` 就是这样）⇒ 建造菜单里**没有槽位** ⇒
        /// 玩家"可放置、已解锁、却永远找不到"。必须显式写入分组。
        /// </summary>
        public static bool ShouldUseFallbackMenuGroup(bool templateGroupIsNull)
        {
            return templateGroupIsNull;
        }

        public static string DescribeCandidate(BuildingCandidate candidate)
        {
            if (candidate == null)
            {
                return "(null)";
            }

            return candidate.Name
                + " | 占地 " + candidate.LotText()
                + " | 高 " + candidate.Height.ToString("0.0") + " m"
                + (candidate.HasServiceObject ? " service" : "")
                + (candidate.IsZoned() ? " zoned" : "")
                + (candidate.HasPlaceableObject ? " placeable" : " NOT-placeable")
                + " | score=" + Score(candidate);
        }

        // =====================================================================
        // 每城一个（A + B）
        // =====================================================================

        /// <summary>
        /// 由一组实体引用（已按"最早在前"排序）算出「保留最早、拆除多余」的决策。
        /// </summary>
        public static PresenceDecision Decide(List<EntityRef> sortedOldestFirst)
        {
            PresenceDecision decision = new PresenceDecision();
            decision.Remove = new List<EntityRef>();
            decision.Keep = EntityRef.Invalid();

            if (sortedOldestFirst == null || sortedOldestFirst.Count == 0)
            {
                decision.Count = 0;
                decision.HasAny = false;
                return decision;
            }

            decision.Count = sortedOldestFirst.Count;
            decision.HasAny = true;
            decision.Keep = sortedOldestFirst[0];

            for (int i = 1; i < sortedOldestFirst.Count; i++)
            {
                if (sortedOldestFirst[i].IsValid())
                {
                    decision.Remove.Add(sortedOldestFirst[i]);
                }
            }

            return decision;
        }

        /// <summary>
        /// 菜单是否应被遮蔽（方案 A）。
        ///
        /// **当前实现不使用它**：<see cref="BuildingCatalog.kUseLockedComponent"/> 冻结为 false。
        /// 保留这个纯函数只是为了让"当初的设计意图"有据可查、并锁住语义（有建筑才遮蔽）。
        /// </summary>
        public static bool ShouldLockMenu(int count)
        {
            return count > 0;
        }

        /// <summary>
        /// 是否应该把 prefab 上的 <c>Locked</c> 移除。
        ///
        /// 结论：**只要发现有就必须移除** —— `Exclude&lt;Locked&gt;` 只看组件存在性，
        /// 留着（哪怕是 disabled）建造菜单就看不到这个 prefab。
        /// </summary>
        public static bool ShouldStripLocked(bool hasLockedComponent)
        {
            return hasLockedComponent;
        }

        // =====================================================================
        // 等级与两条效果
        // =====================================================================

        /// <summary>
        /// 交易所等级 → 交易中心等级（0..5）。
        /// 没有主模组（交易所等级 &lt;= 0）⇒ 0；超出上限按 5 截断。
        /// </summary>
        public static int LevelFor(int exchangeLevel)
        {
            if (exchangeLevel <= 0)
            {
                return 0;
            }

            if (exchangeLevel > BuildingCatalog.kMaxLevel)
            {
                return BuildingCatalog.kMaxLevel;
            }

            return exchangeLevel;
        }

        /// <summary>交易手续费折扣（%）。</summary>
        public static double FeeDiscountPercent(int level)
        {
            return BuildingCatalog.EffectFor(level).FeeDiscountPercent;
        }

        /// <summary>市银行授信额度加成（%）。</summary>
        public static double CreditBonusPercent(int level)
        {
            return BuildingCatalog.EffectFor(level).CreditBonusPercent;
        }

        /// <summary>
        /// 生效折扣 = 登记折扣 × 设置里的"启用效果"闸门（关掉 ⇒ 0）。
        /// </summary>
        public static double EffectiveFeeDiscountPercent(int level, bool effectsEnabled)
        {
            return effectsEnabled ? FeeDiscountPercent(level) : 0d;
        }

        public static double EffectiveCreditBonusPercent(int level, bool effectsEnabled)
        {
            return effectsEnabled ? CreditBonusPercent(level) : 0d;
        }

        /// <summary>把"基础值 × (1 − 折扣%)"算成要写回主模组的值。</summary>
        public static double FeeAfterDiscount(double baseFeePercent, double discountPercent)
        {
            double safeBase = baseFeePercent < 0d ? 0d : baseFeePercent;
            double safeDiscount = discountPercent < 0d ? 0d : (discountPercent > 100d ? 100d : discountPercent);
            double value = safeBase * (1d - safeDiscount / 100d);
            return value < 0d ? 0d : value;
        }

        /// <summary>把"基础值 × (1 + 加成%)"算成要写回主模组的授信系数。</summary>
        public static double CreditFactorAfterBonus(double baseFactor, double bonusPercent)
        {
            double safeBase = baseFactor < 0d ? 0d : baseFactor;
            double safeBonus = bonusPercent < 0d ? 0d : (bonusPercent > 500d ? 500d : bonusPercent);
            return safeBase * (1d + safeBonus / 100d);
        }

        /// <summary>
        /// "基础值"的采用逻辑。
        ///
        /// 为什么需要它：我们**改的是主模组自己的设置项**（手续费率 / 授信系数），
        /// 如果不记住原始基础值，就无法在建筑消失或等级下降时**还原**，
        /// 也无法区分"玩家手动改了设置"和"我们自己写的"。
        ///
        /// 规则：当前值与**上次我们写入的值**不同 ⇒ 视为玩家改过 ⇒ 采用当前值作为新基础。
        /// </summary>
        public static double AdoptBase(double current, double lastApplied, double existingBase, bool hasBase)
        {
            if (!hasBase)
            {
                return current;
            }

            if (Math.Abs(current - lastApplied) > 0.000001d)
            {
                return current;
            }

            return existingBase;
        }

        /// <summary>两个浮点是否"相同到可以认为没被人动过"。</summary>
        public static bool NearlyEqual(double a, double b)
        {
            return Math.Abs(a - b) <= 0.000001d;
        }
    }
}
