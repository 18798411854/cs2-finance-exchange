using System;
using System.Collections.Generic;

namespace ExchangeExtension.Domain
{
    /// <summary>
    /// 「风险警示」页签的**展示口径规则**（纯函数，可单测，不依赖 Unity / 主模组）。
    ///
    /// 为什么必须有这一层（本轮修复的 bug）：
    /// 主模组有**两套**"退市"标记 ——
    ///   · <c>AssetQuote.RiskState</c> = 监管语义状态机（0 正常 / 1 ST / 2 *ST / 3 退市整理 / 4 终止上市）；
    ///   · <c>AssetQuote.Delisted</c>  = 底层"停止交易"标记（并购吸收 ⇒ true；整理期满 ⇒ true）。
    /// 并购退市的标的**只置 Delisted=true**，<c>RiskState</c> 仍是 0（主模组
    /// <c>ExchangeStore.SettleRiskWarning</c> 显式跳过"Delisted 但 RiskState 仍 Normal"的标的，
    /// 所以它永远停在 0）。子项目以前的镜像只搬了 <c>RiskState</c>，于是玩家在页签里看到的
    /// 被并购退市的公司一直显示「正常上市」—— 这就是"股票退市以后界面没有更新"。
    ///
    /// 本类只做三件事，全部是纯函数，界面**不重算**：
    ///   1. <see cref="DisplayState"/>：把 (RiskState, Delisted) 折算成一个可显示的 0..4；
    ///   2. <see cref="IsMergerDelisted"/>：区分"被并购退市"与"第 4 档终止上市"，用于「已退市（被并购）」后缀；
    ///   3. <see cref="VisibleActionCodes"/>：按状态给出**真正打得动**的按钮集合
    ///      （已退市 ⇒ 只剩「重组上市」；整理期 ⇒ 同上，因为主模组对整理期会拒绝 ST / *ST / 再退市 / 摘帽）。
    ///
    /// ⚠️ 这里**不新增任何风险状态**、不改判定阈值、不改主模组的任何语义：只做展示口径归一。
    /// </summary>
    public static class RiskMirrorRules
    {
        // ===== 状态码（与主模组 RiskWarningState 的冻结取值逐位一致）=====
        public const int kStateNormal = 0;
        public const int kStateSt = 1;
        public const int kStateStarSt = 2;
        public const int kStateDelisting = 3;
        public const int kStateDelisted = 4;

        // ===== 行按钮的操作代码（冻结字符串；界面按代码挑已有的 MiniButton 渲染）=====
        /// <summary>实施其他风险警示（ST）。</summary>
        public const string kActionSt = "st";

        /// <summary>实施退市风险警示（*ST）。</summary>
        public const string kActionStarSt = "starSt";

        /// <summary>强制退市（进入退市整理期）。</summary>
        public const string kActionDelist = "delist";

        /// <summary>摘帽 / 强制摘帽（撤销 ST / *ST）。</summary>
        public const string kActionRemoveWarning = "removeWarning";

        /// <summary>批准重组上市（借壳）。</summary>
        public const string kActionRestructure = "restructure";

        /// <summary>正常 / ST / *ST 三档可用的全部按钮（顺序即界面渲染顺序）。</summary>
        private static readonly string[] kAllActions =
        {
            kActionSt,
            kActionStarSt,
            kActionDelist,
            kActionRemoveWarning,
            kActionRestructure,
        };

        /// <summary>退市流程中（整理期 / 已退市）只保留「重组上市」。</summary>
        private static readonly string[] kRestructureOnly = { kActionRestructure };

        /// <summary>
        /// 该标的**是否已停止交易**（第 4 档 or 底层 Delisted）。
        /// </summary>
        public static bool IsDelisted(int state, bool delisted)
        {
            return state == kStateDelisted || delisted;
        }

        /// <summary>
        /// **是否是"被并购退市"**：底层已退市，但监管状态机没走到第 4 档（通常仍是 0）。
        ///
        /// 界面据此把标签写成「已退市（被并购）」，与走完整理期的「已退市」区分开 ——
        /// 两者的原因完全不同（一个是换股吸收，一个是退市整理期届满）。
        /// </summary>
        public static bool IsMergerDelisted(int state, bool delisted)
        {
            return delisted && state != kStateDelisted;
        }

        /// <summary>
        /// **展示状态**（0..4）：底层已退市的一律折算成 4（已退市），其余原样。
        ///
        /// 为什么必须折算：界面只有 5 个标签、摘要也只统计这 5 档。若把
        /// (Delisted=true, RiskState=0) 原样当 0 显示，玩家看到的就是"正常上市"，
        /// 而它其实已经不能交易了 —— 那正是本条 bug 报告的内容。
        /// </summary>
        public static int DisplayState(int state, bool delisted)
        {
            if (delisted)
            {
                return kStateDelisted;
            }

            // 未知 / 越界的状态码一律回落成"正常"：宁可少标一个风险，也不能显示成乱码档位。
            if (state < kStateNormal || state > kStateDelisted)
            {
                return kStateNormal;
            }

            return state;
        }

        /// <summary>
        /// 该行**应当显示的操作按钮代码**（顺序即渲染顺序）。
        ///
        /// 规则来自主模组的实际裁决（照抄会失败的地方就不要给玩家按钮）：
        ///   · 已退市（第 4 档 / Delisted）⇒ <c>ManualSetRiskState</c> / <c>ForceDelist</c> /
        ///     <c>RemoveRiskWarning</c> 全部拒绝（"该标的已退市"），只留「重组上市」；
        ///   · 退市整理期（第 3 档）⇒ 同样只留「重组上市」（"已在退市整理期"）；
        ///   · 其余（正常 / ST / *ST）⇒ 全部按钮照旧，行为与改动前一致。
        /// </summary>
        public static string[] VisibleActionCodes(int displayState)
        {
            if (displayState == kStateDelisted || displayState == kStateDelisting)
            {
                return kRestructureOnly;
            }

            return kAllActions;
        }

        /// <summary>重载：直接吃主模组的两栏原始数据。</summary>
        public static string[] VisibleActionCodes(int state, bool delisted)
        {
            return VisibleActionCodes(DisplayState(state, delisted));
        }

        /// <summary>把按钮代码数组转成视图用的 List（快照里是数组，避免界面拿到 null）。</summary>
        public static List<string> VisibleActionList(int state, bool delisted)
        {
            string[] codes = VisibleActionCodes(state, delisted);
            List<string> list = new List<string>(codes.Length);
            for (int i = 0; i < codes.Length; i++)
            {
                list.Add(codes[i]);
            }

            return list;
        }

        /// <summary>某个按钮代码是否在可见集合里（界面判按钮、测试判断言都用同一个入口）。</summary>
        public static bool AllowsAction(int state, bool delisted, string actionCode)
        {
            if (string.IsNullOrEmpty(actionCode))
            {
                return false;
            }

            string[] codes = VisibleActionCodes(state, delisted);
            for (int i = 0; i < codes.Length; i++)
            {
                if (string.Equals(codes[i], actionCode, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 摘要计数用的档位键（与界面的 5 个摘要项一一对应）：
        /// <c>normal / st / starSt / delisting / delisted</c>。
        ///
        /// 存在的意义：把"哪一档"这件事收在领域层，界面只负责把数字染成对应颜色 ——
        /// 否则 (Delisted=true, RiskState=0) 这种组合会在界面侧被算进 normal。
        /// </summary>
        public static string SummaryKey(int state, bool delisted)
        {
            switch (DisplayState(state, delisted))
            {
                case kStateSt:
                    return "st";
                case kStateStarSt:
                    return "starSt";
                case kStateDelisting:
                    return "delisting";
                case kStateDelisted:
                    return "delisted";
                default:
                    return "normal";
            }
        }
    }
}
