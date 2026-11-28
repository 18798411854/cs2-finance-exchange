using Colossal.UI.Binding;
using ExchangeBuilding.Domain;
using Game.UI;
using System;
using System.Collections.Generic;

namespace ExchangeBuilding
{
    /// <summary>
    /// 界面系统：只暴露**一个只读快照 + 一个触发器**（面板由别处实现）。
    ///
    /// 绑定约定（与主模组/其它子项目一致）：
    ///   值绑定  `ValueBinding&lt;BuildingSnapshot&gt;`  ↔ JS `bindValue("ExchangeBuilding", "snapshot", …)`
    ///   触发器  **`RawTriggerBinding`**               ↔ JS `trigger("ExchangeBuilding", "rescan")`
    /// **不要**在 JS 侧用 `bindTriggerWithArgs`（与 RawTriggerBinding 错配会被静默丢弃）。
    /// </summary>
    public sealed class BuildingUISystem : UISystemBase
    {
        private const string kGroup = "ExchangeBuilding";
        private const int kMinPushFrames = 10;

        private ValueBinding<BuildingSnapshot> m_SnapshotBinding;
        private int m_LastRevision = -1;
        private int m_LastPushFrame;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_SnapshotBinding = new ValueBinding<BuildingSnapshot>(
                kGroup,
                "snapshot",
                BuildingStore.BuildSnapshot(),
                new BuildingSnapshotWriter(),
                EqualityComparer<BuildingSnapshot>.Default);

            AddBinding(m_SnapshotBinding);

            // 重新探测/重建 prefab（换版本、装 DLC、或 prefab 登记失败后手动重试）。
            AddBinding(new RawTriggerBinding(kGroup, "rescan", OnRescan));
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();

            int revision = BuildingStore.Revision;
            if (revision == m_LastRevision)
            {
                return;
            }

            int frame = UnityEngine.Time.frameCount;
            if (frame - m_LastPushFrame < kMinPushFrames)
            {
                return;
            }

            m_LastRevision = revision;
            m_LastPushFrame = frame;
            m_SnapshotBinding.Update(BuildingStore.BuildSnapshot());
        }

        private static void OnRescan(IJsonReader reader)
        {
            try
            {
                BuildingStore.RequestRescan();
                BuildingStore.ReportMessage("已请求重新探测/重建交易中心 prefab，下一 tick 生效。");
            }
            catch (Exception exception)
            {
                Mod.log.Warn("rescan failed: " + exception.Message);
            }
        }
    }
}
