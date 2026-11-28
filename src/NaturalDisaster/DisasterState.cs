using System;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster.Domain
{
    /// <summary>
    /// 调度器的持久状态（**进存档**）。
    ///
    /// 种子与计数器一起进存档 ⇒ 读档不会刷新随机结果（照抄主模组
    /// MarketEventState 的确定性种子设计，避免"读档刷灾害"）。
    /// </summary>
    [Serializable]
    public sealed class SchedulerState
    {
        public string Mode;
        public int Seed;
        public int RollCounter;

        /// <summary>计数所属的游戏日（跨天清零）。</summary>
        public int CurrentDay;

        public int TriggersToday;
        public int ManualToday;
        public int RandomToday;

        /// <summary>最近一次成功触发的游戏日；从未触发为 -1。</summary>
        public int LastTriggerDay;

        /// <summary>最近一次成功触发的帧号；从未触发为 -1（用于手动连点冷却）。</summary>
        public int LastTriggerFrame;

        /// <summary>累计触发次数。</summary>
        public int TotalTriggered;

        /// <summary>最近一次掷出的点数；-1 表示当天尚未掷骰。</summary>
        public double LastRoll;

        public SchedulerState()
        {
            Mode = DisasterMode.Manual;
            Seed = 20261114;
            RollCounter = 0;
            CurrentDay = -1;
            LastRoll = -1d;
            LastTriggerDay = -1;
            LastTriggerFrame = -1;
        }

        public void EnsureInitialized()
        {
            Mode = DisasterMode.Normalize(Mode);
            if (Seed == 0)
            {
                Seed = 20261114;
            }

            if (LastTriggerDay == 0 && LastTriggerFrame == 0 && TotalTriggered == 0)
            {
                // 新建存档：让「从未触发」保持 -1，否则首次冷却判定会误判。
                LastTriggerDay = -1;
                LastTriggerFrame = -1;
            }
        }

        public SchedulerState Clone()
        {
            SchedulerState copy = (SchedulerState)MemberwiseClone();
            return copy;
        }
    }

    /// <summary>
    /// 一条灾害公示记录（**进存档**；界面按新→旧显示）。
    ///
    /// 字段设计目标：只看这条记录就能回答"什么时候、什么灾害、多严重、
    /// 打在哪、影响了多少建筑、影响哪些产业与标的、市场怎么反应、是真的还是模拟的"。
    /// </summary>
    [Serializable]
    public sealed class DisasterRecord
    {
        public int Seq;
        public string KindId;
        public string NameZh;
        public string NameEn;

        /// <summary>true = 模拟灾害（界面与记录都必须显式标注）。</summary>
        public bool Simulated;

        public int Severity;

        // ===== 时间与地点 =====
        public int DayIndex;
        public int Year;
        public int DayOfYear;
        public int Hour;
        public int Minute;
        public double OriginX;
        public double OriginZ;
        public double Radius;

        /// <summary>是否由玩家手动触发（false = 随机调度）。</summary>
        public bool Manual;

        // ===== 游戏侧实际效果 =====
        public int TargetsRequested;
        public int TargetsSelected;
        public int DestroyedObserved;
        public int IgnitedObserved;

        /// <summary>是否真的在游戏里落地（false = 只做了市场层，游戏侧未生效）。</summary>
        public bool GameSideApplied;

        /// <summary>游戏侧落地失败/降级的原因（中文）。</summary>
        public string GameSideNoteZh;

        /// <summary>游戏侧落地失败/降级的原因（英文）。</summary>
        public string GameSideNoteEn;

        /// <summary>实际使用的真实 prefab 名（模拟灾害为空串）。</summary>
        public string PrefabName;

        // ===== 产业 =====
        public string[] Industries;

        // ===== 市场侧 =====
        public string MarketChannel;
        public int MarketPlanCount;
        public double MarketMagnitude;
        public string MarketTarget;
        public string[] MarketCatalogIds;
        public string[] Assets;
        public bool BridgeConnected;
        public string MarketNoteZh;

        public DisasterRecord()
        {
            KindId = string.Empty;
            NameZh = string.Empty;
            NameEn = string.Empty;
            Industries = new string[0];
            MarketChannel = MarketShockChannel.None;
            MarketCatalogIds = new string[0];
            Assets = new string[0];
            MarketTarget = string.Empty;
            MarketNoteZh = string.Empty;
            GameSideNoteZh = string.Empty;
            GameSideNoteEn = string.Empty;
            PrefabName = string.Empty;
        }

        public DisasterRecord Clone()
        {
            DisasterRecord copy = (DisasterRecord)MemberwiseClone();
            copy.Industries = CloneStrings(Industries);
            copy.MarketCatalogIds = CloneStrings(MarketCatalogIds);
            copy.Assets = CloneStrings(Assets);
            return copy;
        }

        /// <summary>记录的一句话摘要（界面列表用）。</summary>
        public string SummaryZh()
        {
            string severity = DisasterSeverity.LabelZh(Severity);
            string kind = Simulated ? "模拟" : "真实";
            return severity + "·" + kind + "·" + NameZh;
        }

        private static string[] CloneStrings(string[] source)
        {
            if (source == null)
            {
                return new string[0];
            }

            string[] copy = new string[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }
    }

    /// <summary>一次等待执行的触发请求（UI 线程写入，模拟线程消费）。</summary>
    public sealed class PendingTrigger
    {
        public string KindId;
        public int Severity;

        /// <summary>true = 玩家手动；false = 随机调度。</summary>
        public bool Manual;
    }

    /// <summary>某个灾害当前**在游戏里**是否可用（由运行时 prefab 枚举填写）。</summary>
    public sealed class DisasterAvailability
    {
        public string KindId;
        public bool Available;
        public string PrefabName;

        /// <summary>不可用时的原因（中文，界面直接显示）。</summary>
        public string ReasonZh;

        public string ReasonEn;

        public DisasterAvailability()
        {
            KindId = string.Empty;
            PrefabName = string.Empty;
            ReasonZh = string.Empty;
            ReasonEn = string.Empty;
        }
    }

    /// <summary>本模组能观测到的「游戏自身灾害活动」计数（节流用）。</summary>
    public sealed class GameDisasterActivity
    {
        /// <summary>正在生效的气象现象数（龙卷风 / 冰雹 / 雷暴）。</summary>
        public int ActivePhenomena;

        /// <summary>正在燃烧的建筑/树木数。</summary>
        public int BurningObjects;

        /// <summary>被淹没的对象数。</summary>
        public int FloodedObjects;

        /// <summary>整城被摧毁建筑总数（我们不做增量归因，只显示）。</summary>
        public int DestroyedObjects;

        public int Total()
        {
            return ActivePhenomena + BurningObjects + FloodedObjects;
        }

        /// <summary>压成一行给界面显示。</summary>
        public string DescribeZh()
        {
            return "气象 " + ActivePhenomena + " · 燃烧 " + BurningObjects
                + " · 淹没 " + FloodedObjects + " · 废墟 " + DestroyedObjects;
        }
    }

    /// <summary>
    /// 本模组的持久状态（**进存档**）。
    ///
    /// 注意：**只存我们自己的东西**。绝不往游戏的灾害事件实体上挂自定义组件
    /// （那些实体会进存档并被游戏系统接管，挂自定义组件有序列化风险）。
    /// </summary>
    [Serializable]
    public sealed class DisasterState
    {
        public string CityName;
        public SchedulerState Scheduler;
        public List<DisasterRecord> Records;

        /// <summary>记录序号分配器（保证界面上的序号稳定递增）。</summary>
        public int NextSeq;

        /// <summary>累计统计（界面页脚显示）。</summary>
        public int TotalApplied;
        public int TotalDestroyed;
        public int TotalMarketShocks;

        /// <summary>历史记录保留上限（超出后丢弃最旧的）。</summary>
        public const int kMaxRecords = 60;

        public DisasterState()
        {
            CityName = "New City";
            Scheduler = new SchedulerState();
            Records = new List<DisasterRecord>();
            NextSeq = 1;
        }

        public void EnsureInitialized()
        {
            if (Scheduler == null)
            {
                Scheduler = new SchedulerState();
            }

            Scheduler.EnsureInitialized();

            if (Records == null)
            {
                Records = new List<DisasterRecord>();
            }

            if (NextSeq <= 0)
            {
                NextSeq = 1;
            }
        }

        /// <summary>插入一条记录（新记录在**最前**，超出上限丢弃最旧）。</summary>
        public void AddRecord(DisasterRecord record)
        {
            if (record == null)
            {
                return;
            }

            EnsureInitialized();
            record.Seq = NextSeq;
            NextSeq += 1;

            Records.Insert(0, record);
            while (Records.Count > kMaxRecords)
            {
                Records.RemoveAt(Records.Count - 1);
            }
        }
    }
}
