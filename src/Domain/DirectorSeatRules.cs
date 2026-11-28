using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **董事席位 / 入董**（玩法 A，口径定稿 2026-11-06）—— 纯计算，不碰任何引擎状态。
    ///
    /// ⚠️ **命名纪律（2026-11-06 复核后改）**：本类**不叫"举牌"**。模组里的"举牌"已经被
    /// <c>BlockHolderLockRules</c> 占用，指的是"持股 ≥5% ⇒ 自动锁 10 天不许卖"（**被动**惩罚）。
    /// 本类做的是**主动**行为：够 5% 后玩家自己去占一个董事席位、拿到一票否决权。
    /// 两件事共享同一个 5% 门槛，但是两套状态机，**不许互相推断**（席位在不在 ≠ 有没有被锁）。
    ///
    /// 为什么必须有它：玩家买到 5% 以上时，现实里会进董事会并影响公司决策，而模组里
    /// 大股东与小股东的唯一区别只是"数字更大"。缺了这一段，重仓就没有身份感。
    ///
    /// 口径（每条都能被单测钉死）：
    ///
    /// ① **门槛是持股比例 5%**（<see cref="kThresholdPercent"/>），按"玩家多头股数 ÷ 自由流通股本"算，
    ///    与浮盈、成本无关 —— 席位表达的是"你在股权结构里的位置"，不是"你有钱"。
    /// ② **每个标的只有一个席位**（<see cref="kSeatsPerAsset"/>）：不是一人一票的议会，
    ///    而是"谁先举牌谁占位"。做多的玩家可以互相挤，但同一时刻只有一家能坐。
    /// ③ **权限只有一件事：对下一次资本动作行使一票否决**，配额 <see cref="kVetoPerSeat"/> 次、
    ///    每 <see cref="kVetoRefreshDays"/> 个游戏日恢复一次。
    ///
    /// ⚠️ **故意不给分红定价权**（口径 A 的硬边界）：股息率是锚在标的上的稳定哈希（3%~6%/年，
    /// 见 <c>DividendRules</c>），玩家若能改它就等于能改除权幅度，会连锁影响市民到账与价格地板；
    /// 那不是一个"按钮"，那是改写经济模型的后门。所以本类不提供任何 SetDividend 之类的入口。
    /// </summary>
    public static class DirectorSeatRules
    {
        /// <summary>举牌门槛：持股占自由流通股本 5%。</summary>
        public const double kThresholdPercent = 5.0d;

        /// <summary>每个标的的席位数：1（先举牌者占位）。</summary>
        public const int kSeatsPerAsset = 1;

        /// <summary>一个席位的手否决次数配额。</summary>
        public const int kVetoPerSeat = 1;

        /// <summary>否决配额恢复间隔（游戏日）：30 天 ≈ 一个季度，与派息节奏同量级，玩家能形成周期感。</summary>
        public const int kVetoRefreshDays = 30;

        /// <summary>界面最多展示多少条席位记录（cap 常量，口径见 _shared 的批次表：cap 必须写理由）。</summary>
        public const int kMaxRows = 16;

        /// <summary>持股比例（百分数）。流通股本非正时返回 0，绝不返回 100 —— 否则未上市标的会白送席位。</summary>
        public static double OwnershipPercent(long playerShares, long floatShares)
        {
            if (playerShares <= 0L || floatShares <= 0L)
            {
                return 0d;
            }

            return (double)playerShares * 100d / (double)floatShares;
        }

        /// <summary>是否够到举牌门槛。用 >= 而不是 >：恰好 5% 就该给（玩家会自己数）。</summary>
        public static bool MeetsThreshold(long playerShares, long floatShares)
        {
            return OwnershipPercent(playerShares, floatShares) >= kThresholdPercent;
        }

        /// <summary>
        /// 能不能举牌。<paramref name="reason"/> 给出**可以直接显示给玩家**的中文原因
        /// （界面空态与灰按钮都要用它，不能再由前端编文案）。
        /// </summary>
        public static bool CanClaim(DirectorSeatAsset asset, long playerShares, long floatShares, out string reason)
        {
            reason = string.Empty;

            if (asset == null)
            {
                reason = "标的不可举牌";
                return false;
            }

            if (asset.HasSeat)
            {
                reason = "该标的已有董事席位（每标的仅一席）";
                return false;
            }

            if (floatShares <= 0L)
            {
                reason = "自由流通股本未知，暂不开放举牌";
                return false;
            }

            double percent = OwnershipPercent(playerShares, floatShares);
            if (percent < kThresholdPercent)
            {
                reason = "持股 " + percent.ToString("0.00") + "%，未达 " +
                         ((int)kThresholdPercent).ToString() + "% 门槛";
                return false;
            }

            return true;
        }

        /// <summary>占席：记录占位日并立刻给满配额（第一次否决是即时的，否则玩家会觉得"举了个寂寞"）。</summary>
        public static void Claim(DirectorSeatAsset asset, int day, long playerShares, double percentAtClaim)
        {
            if (asset == null)
            {
                return;
            }

            asset.HasSeat = true;
            asset.SeatDay = day;
            asset.VetoLeft = kVetoPerSeat;
            asset.NextVetoReadyDay = day;
            asset.PercentAtClaim = Math.Round(percentAtClaim, 2);
            asset.SharesAtClaim = playerShares;
        }

        /// <summary>否决是否可用（含到期恢复）。到期恢复在这里惰性完成，不需要单独的日结循环。</summary>
        public static bool CanVeto(DirectorSeatAsset asset, int day)
        {
            if (asset == null || !asset.HasSeat)
            {
                return false;
            }

            if (asset.VetoLeft <= 0 && day >= asset.NextVetoReadyDay)
            {
                asset.VetoLeft = kVetoPerSeat;
            }

            return asset.VetoLeft > 0;
        }

        /// <summary>
        /// **举旗**（arm）：消耗一次配额，声明"该标的下一次资本动作将被拦下"。
        ///
        /// 为什么不是"传一个 actionId 进来"：<c>CapitalActionRules</c> 的行动记录没有稳定 id
        /// （只有 DayIndex / Revision / AssetId / Kind），自造 id 会让否决与引擎真正要执行的那条对不上，
        /// 否决就成了一张空头支票。所以改成"按标的武装"，由引擎在执行前消费。
        /// </summary>
        public static bool ArmVeto(DirectorSeatAsset seat, int day, string actionLabel)
        {
            if (!CanVeto(seat, day))
            {
                return false;
            }

            seat.VetoLeft -= 1;
            seat.VetoUsedCount += 1;
            seat.ArmedDay = day;
            seat.ArmedLabel = actionLabel ?? string.Empty;
            seat.NextVetoReadyDay = day + kVetoRefreshDays;
            return true;
        }

        /// <summary>是否已举旗待拦（引擎执行资本动作前先问这一句）。</summary>
        public static bool IsArmed(DirectorSeatAsset seat)
        {
            return seat != null && seat.HasSeat && seat.ArmedDay >= 0;
        }

        /// <summary>
        /// 引擎在执行该标的的资本动作前调用：若已举旗则**拦下**并清空武装，返回 true。
        /// 记录被拦下的动作名与日号，供审计与界面回显（席位卡片要能说清"我否掉了什么"）。
        /// </summary>
        public static bool TryConsumeVeto(DirectorSeatAsset seat, int day, string actionLabel)
        {
            if (!IsArmed(seat))
            {
                return false;
            }

            seat.BlockedActionId = actionLabel ?? string.Empty;
            seat.BlockedDay = day;
            seat.ArmedDay = -1;
            seat.ArmedLabel = string.Empty;
            return true;
        }

        /// <summary>席位摘要（供 writer 下发 ext.boardSeat；本类不直接写快照）。</summary>
        public static string Describe(DirectorSeatAsset asset)
        {
            if (asset == null || !asset.HasSeat)
            {
                return string.Empty;
            }

            return asset.Symbol + " 席位（第 " + asset.SeatDay + " 日举牌，" +
                   asset.PercentAtClaim.ToString("0.00") + "%）：可否决 " + asset.VetoLeft + " 次";
        }
    }

    /// <summary>单个标的的席位状态（引擎侧持有，字段名即存档字段）。</summary>
    public class DirectorSeatAsset
    {
        public string AssetId = string.Empty;
        public string Symbol = string.Empty;
        public bool HasSeat;
        public int SeatDay;
        public int VetoLeft;
        public int VetoUsedCount;
        public int NextVetoReadyDay;
        /// <summary>已举旗待拦的日号（-1 = 未举旗）。引擎执行资本动作前消费它。</summary>
        public int ArmedDay = -1;

        /// <summary>举旗时玩家看到的动作名（回显用）。</summary>
        public string ArmedLabel = string.Empty;

        /// <summary>被拦下的那个动作名（审计/回显）。</summary>
        public string BlockedActionId = string.Empty;

        /// <summary>拦下动作的日号（-1 = 从未拦过）。</summary>
        public int BlockedDay = -1;
        public long SharesAtClaim;
        public double PercentAtClaim;
    }

    /// <summary>
    /// 董事席位的**只读视图行**（写快照用，字段名逐字对齐 ui/src/exchange/types.ts 的 DirectorSeatRowView）。
    /// 与 <see cref="DirectorSeatAsset"/>（引擎状态、存盘）分开：状态可以带内部字段，
    /// 视图只放前端要显示的，避免把审计用的东西漏进快照。
    /// </summary>
    public sealed class DirectorSeatRow
    {
        public string AssetId;
        public string Symbol;
        public int SeatDay;
        public double PercentAtClaim;
        public int VetoLeft;
        public int VetoUsedCount;
        public int NextReadyDay;
        public bool Armed;
        public string ArmedLabel;
        public string BlockedActionId;
        public int BlockedDay;
        public double ThresholdPercent;
        public int RefreshDays;

        public DirectorSeatRow()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            ArmedLabel = string.Empty;
            BlockedActionId = string.Empty;
            BlockedDay = -1;
            ThresholdPercent = 5.0d;
            RefreshDays = 30;
        }
    }

    /// <summary>举牌总状态（只增字段即向后兼容，不需要升 kSchemaVersion）。</summary>
    public class DirectorSeatStateData
    {
        public List<DirectorSeatAsset> Assets = new List<DirectorSeatAsset>();

        public void EnsureInitialized()
        {
            if (Assets == null)
            {
                Assets = new List<DirectorSeatAsset>();
            }
        }

        public DirectorSeatAsset EnsureAsset(string assetId, string symbol)
        {
            EnsureInitialized();

            for (int i = 0; i < Assets.Count; i++)
            {
                if (string.Equals(Assets[i].AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return Assets[i];
                }
            }

            DirectorSeatAsset created = new DirectorSeatAsset();
            created.AssetId = assetId ?? string.Empty;
            created.Symbol = symbol ?? string.Empty;
            Assets.Add(created);
            return created;
        }

        public DirectorSeatAsset Find(string assetId)
        {
            EnsureInitialized();

            for (int i = 0; i < Assets.Count; i++)
            {
                if (string.Equals(Assets[i].AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return Assets[i];
                }
            }

            return null;
        }
    }
}
