using ExchangeBuilding.Domain;
using Game;
using Game.City;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Entities;

namespace ExchangeBuilding
{
    /// <summary>落盘信封（只存"我们改过主模组设置的基线"，建筑本身在游戏存档里）。</summary>
    [Serializable]
    internal sealed class BuildingSaveFile
    {
        public int Version;
        public string CityName;
        public string SavedAtUtc;
        public BuildingState State;
    }

    /// <summary>
    /// 交易中心运行时系统。
    ///
    /// 每 tick 的顺序：
    ///   ① 确保 prefab 就绪（幂等；固定名；显式写几何）—— 读档后也能确定性重建；
    ///   ② 数城里现有的交易中心，**保留最早一座**、其余发 `Destroy` 事件拆除（方案 B）；
    ///   ③ 菜单可见性：**从不使用 `Locked`**（`Exclude<Locked>` 只看组件存在性），只在发现遗留时移除；
    ///   ④ 交易所等级 → 交易中心等级 → 两条效果写回主模组（手续费折扣 / 授信加成）；
    ///   ⑤ 把观测结果写进领域层，供快照/面板读取；定期落盘基线。
    ///
    /// **不放置建筑、不改主模组源码**；一切失败只降级。
    /// </summary>
    public sealed class ExchangeBuildingRuntimeSystem : GameSystemBase
    {
        private const int kAutosaveFrames = 1800;
        private const int kEntityQueryRefreshFrames = 30;

        private PrefabSystem m_PrefabSystem;
        private SimulationSystem m_SimulationSystem;

        private EntityQuery m_BuildingQuery;
        private EntityQuery m_DestroyedQuery;

        private readonly ExchangeBuildingPrefabs m_Prefabs = new ExchangeBuildingPrefabs();

        private string m_LoadedCity = string.Empty;
        private bool m_LoadAttempted;
        private bool m_Dirty;
        private int m_NextSaveFrame = -1;
        private int m_NextEnsureFrame = -1;
        private bool m_MenuLocked; // 恒为 false：菜单遮蔽方案已废弃
        private bool m_PlaceableWarned;
        private readonly TemplateRetryPolicy m_Retry = new TemplateRetryPolicy();
        private int m_LastExtrasRemoved;

        protected override void OnCreate()
        {
            base.OnCreate();

            try
            {
                m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
                m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();

                m_BuildingQuery = GetEntityQuery(
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.Exclude<Destroyed>(),
                    ComponentType.Exclude<Deleted>(),
                    ComponentType.Exclude<Temp>());

                m_DestroyedQuery = GetEntityQuery(ComponentType.ReadOnly<Destroyed>());
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("OnCreate degraded: " + exception.Message);
            }
        }

        protected override void OnUpdate()
        {
            try
            {
                Tick();
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("tick failed (ignored): " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        private void Tick()
        {
            Setting setting = Setting.Current;
            if (setting == null)
            {
                return;
            }

            int frame = m_SimulationSystem == null ? 0 : (int)m_SimulationSystem.frameIndex;

            // 城建名（用于按城市分文件存基线）
            string cityName = SafeCityName();
            if (!string.Equals(m_LoadedCity, cityName, StringComparison.Ordinal))
            {
                m_LoadedCity = cityName;
                m_LoadAttempted = false;
            }

            if (!m_LoadAttempted && !string.IsNullOrEmpty(m_LoadedCity))
            {
                m_LoadAttempted = true;
                LoadState(m_LoadedCity);
                BuildingStore.SetCityName(m_LoadedCity);
            }

            if (!setting.Enabled)
            {
                // 关掉时也要把效果还原（否则玩家以为已经恢复默认了）。
                ApplyEffects(setting, 0, false);
                BuildingStore.SetRuntime(0, 0, false, FinanceBridge.IsReady, 0d, 0d);
                return;
            }

            bool rescanRequested = BuildingStore.ConsumeRescan();
            if (rescanRequested)
            {
                m_NextEnsureFrame = -1;
                m_Retry.Reset();
                m_PlaceableWarned = false;
            }

            // **只在帧门到期时**才尝试登记：否则失败时每 tick 都会重试、把日志刷爆。
            if (m_NextEnsureFrame < 0 || frame >= m_NextEnsureFrame)
            {
                m_Prefabs.Ensure(EntityManager, m_PrefabSystem, rescanRequested, setting.PreferredTemplateName, setting.UseCustomPrefab);

                if (m_Prefabs.Ready)
                {
                    m_Retry.Reset();
                    m_NextEnsureFrame = frame + kEntityQueryRefreshFrames;
                }
                else
                {
                    // 退避重试：5s → 10s → 20s → 30s（封顶），并且**同一原因只告警一次**。
                    m_NextEnsureFrame = m_Retry.NextFrame(frame);
                    AssertFailureNotice();
                }

                BuildingStore.SetPrefabInfo(
                    m_Prefabs.Ready,
                    m_Prefabs.TemplateName,
                    m_Prefabs.TemplateLotText,
                    m_Prefabs.TemplateHeight,
                    m_Prefabs.Placeable,
                    m_Prefabs.MenuGroupName);

                // 玩家实测故障的前置拦截：不可放置就直说，别让他在菜单里白找。
                if (m_Prefabs.Ready && !m_Prefabs.Placeable && !m_PlaceableWarned)
                {
                    m_PlaceableWarned = true;
                    BuildingStore.ReportMessage("交易中心 prefab 已生成但**不可手动放置**（当前模板是区划建筑）。"
                        + "日志里有「prefab 可放置 = false」，请把该行反馈给作者。");
                }
            }

            // ② 每城一个（A+B）
            List<EntityRef> owned = CollectOwnedBuildings();
            PresenceDecision decision = BuildingRules.Decide(owned);

            if (setting.AutoDemolishExtras && decision.Remove.Count > 0)
            {
                for (int i = 0; i < decision.Remove.Count; i++)
                {
                    if (DestroyExtra(decision.Remove[i]))
                    {
                        BuildingStore.CountExtraRemoved();
                        m_Dirty = true;
                    }
                }

                if (decision.Remove.Count > m_LastExtrasRemoved)
                {
                    m_LastExtrasRemoved = decision.Remove.Count;
                    BuildingStore.ReportMessage("检测到 " + decision.Count
                        + " 座交易中心（每城只允许一座）⇒ 已拆除多余的 " + decision.Remove.Count + " 座，保留最早的一座。");
                }
            }

            // ③ 菜单可见性：**不再使用 Locked**
            //
            // 实测结论：ECS 的 `Exclude<Locked>` 按**组件存在性**过滤，不看启用状态，
            // 所以给 prefab 加 Locked（哪怕 disabled）会让建造菜单永远看不到它 —— 这就是
            // 玩家两次"找不到交易中心"的根因。现在改成：**从不加锁**，并顺手清掉遗留的。
            m_MenuLocked = false;
            if (m_Prefabs.PrefabEntity != Entity.Null && m_Prefabs.LockedNow)
            {
                ExchangeBuildingPrefabs.StripLocked(EntityManager, m_Prefabs.PrefabEntity);
                m_Prefabs.LockedNow = false;
            }

            // ④ 等级与效果
            int exchangeLevel = FinanceBridge.ExchangeLevel();
            int level = decision.Count > 0 ? BuildingRules.LevelFor(exchangeLevel) : 0;
            ApplyEffects(setting, level, true);

            // ⑤ 观测
            double fee;
            double credit;
            FinanceBridge.TryReadFeePercent(out fee);
            FinanceBridge.TryReadCreditFactor(out credit);

            BuildingStore.SetRuntime(
                decision.Count,
                exchangeLevel,
                m_MenuLocked,
                FinanceBridge.IsReady,
                fee,
                credit);

            AutoSave(frame);
        }

        /// <summary>
        /// 失败告警：**同一原因只报一次**，并把重试节奏写进日志（免得出现"每 100ms 一条"的刷屏）。
        /// </summary>
        private void AssertFailureNotice()
        {
            string reason = m_Prefabs.LastFailureReason;
            if (string.IsNullOrEmpty(reason))
            {
                reason = "交易中心 prefab 未就绪（原因未知）";
            }

            if (!m_Retry.ShouldWarn(reason))
            {
                return;
            }

            ModDiagnostics.Warn(reason);
            ModDiagnostics.Warn("已进入退避重试（5s→10s→20s→30s，封顶）；这条告警**只打一次**，"
                + "之后不会再刷屏。若一直失败，请把这段日志发回。");
        }

        // =====================================================================
        // 效果下发
        // =====================================================================

        /// <summary>
        /// 把两条效果写回主模组。
        ///
        /// **基线采用**（关键）：我们改的是主模组自己的设置项，必须记住原始基础值才能还原、
        /// 也才能区分"玩家手动改了设置"与"我们自己写的"（见 <see cref="BuildingRules.AdoptBase"/>）。
        /// </summary>
        private void ApplyEffects(Setting setting, int level, bool active)
        {
            bool hasFeeBase;
            double feeBase;
            double feeApplied;
            bool hasCreditBase;
            double creditBase;
            double creditApplied;
            BuildingStore.ReadBaselines(out hasFeeBase, out feeBase, out feeApplied,
                out hasCreditBase, out creditBase, out creditApplied);

            bool effectsEnabled = active && setting.EffectsEnabled;
            double discount = BuildingRules.EffectiveFeeDiscountPercent(level, effectsEnabled);
            double bonus = BuildingRules.EffectiveCreditBonusPercent(level, effectsEnabled);

            // ---- 手续费 ----
            double currentFee;
            if (!FinanceBridge.TryReadFeePercent(out currentFee))
            {
                return; // 主模组未连接：什么都不做（绝不把 0 当成真实值写回去）
            }

            double adoptedFeeBase = BuildingRules.AdoptBase(currentFee, feeApplied, feeBase, hasFeeBase);
            double desiredFee = BuildingRules.FeeAfterDiscount(adoptedFeeBase, discount);
            if (!BuildingRules.NearlyEqual(currentFee, desiredFee))
            {
                if (FinanceBridge.TryWriteFeePercent(desiredFee))
                {
                    BuildingStore.RecordAppliedFees(adoptedFeeBase, desiredFee);
                    m_Dirty = true;
                }
            }
            else
            {
                BuildingStore.RecordAppliedFees(adoptedFeeBase, currentFee);
            }

            // ---- 授信 ----
            double currentCredit;
            if (!FinanceBridge.TryReadCreditFactor(out currentCredit))
            {
                return;
            }

            double adoptedCreditBase = BuildingRules.AdoptBase(currentCredit, creditApplied, creditBase, hasCreditBase);
            double desiredCredit = BuildingRules.CreditFactorAfterBonus(adoptedCreditBase, bonus);
            if (!BuildingRules.NearlyEqual(currentCredit, desiredCredit))
            {
                if (FinanceBridge.TryWriteCreditFactor(desiredCredit))
                {
                    BuildingStore.RecordAppliedCredit(adoptedCreditBase, desiredCredit);
                    m_Dirty = true;
                }
            }
            else
            {
                BuildingStore.RecordAppliedCredit(adoptedCreditBase, currentCredit);
            }
        }

        // =====================================================================
        // 每城一个
        // =====================================================================

        /// <summary>收集"我们的"交易中心（按建成顺序，最早的在前）。</summary>
        private List<EntityRef> CollectOwnedBuildings()
        {
            List<EntityRef> list = new List<EntityRef>();
            if (m_Prefabs.PrefabEntity == Entity.Null || m_BuildingQuery == null)
            {
                return list;
            }

            try
            {
                NativeArray<Entity> entities = m_BuildingQuery.ToEntityArray(Allocator.Temp);
                try
                {
                    for (int i = 0; i < entities.Length; i++)
                    {
                        PrefabRef prefabRef;
                        try
                        {
                            prefabRef = EntityManager.GetComponentData<PrefabRef>(entities[i]);
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        if (prefabRef.m_Prefab != m_Prefabs.PrefabEntity)
                        {
                            continue;
                        }

                        EntityRef reference = new EntityRef();
                        reference.Index = entities[i].Index;
                        reference.Version = entities[i].Version;
                        // 实体 Index 单调增 ⇒ 用它当"建成顺序"的稳定近似。
                        reference.Sequence = entities[i].Index;
                        list.Add(reference);
                    }
                }
                finally
                {
                    entities.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("收集交易中心失败: " + exception.Message);
            }

            list.Sort(CompareBySequence);
            return list;
        }

        private static int CompareBySequence(EntityRef a, EntityRef b)
        {
            if (a.Sequence != b.Sequence)
            {
                return a.Sequence.CompareTo(b.Sequence);
            }

            return a.Index.CompareTo(b.Index);
        }

        /// <summary>发 <c>Destroy</c> 子事件拆掉一座多余建筑（走游戏自己的摧毁管线）。</summary>
        private bool DestroyExtra(EntityRef reference)
        {
            try
            {
                Entity entity = new Entity();
                entity.Index = reference.Index;
                entity.Version = reference.Version;

                if (!EntityManager.Exists(entity))
                {
                    return false;
                }

                Entity destroyEvent = EntityManager.CreateEntity(
                    ComponentType.ReadWrite<Game.Common.Event>(),
                    ComponentType.ReadWrite<Game.Objects.Destroy>());

                EntityManager.SetComponentData(destroyEvent, new Game.Objects.Destroy(entity, Entity.Null));
                ModDiagnostics.Info("拆除多余交易中心: Entity(Index=" + reference.Index + ")");
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("拆除多余交易中心失败: " + exception.Message);
                return false;
            }
        }

        // =====================================================================
        // 存档（只存基线）
        // =====================================================================

        private string SafeCityName()
        {
            try
            {
                CityConfigurationSystem city = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
                return city == null || city.cityName == null ? string.Empty : city.cityName;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static string FolderPath()
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(userProfile, "AppData", "LocalLow", "Colossal Order", "Cities Skylines II", "ExchangeBuilding");
        }

        private static string PathFor(string cityName)
        {
            string slug = "unnamed";
            if (!string.IsNullOrEmpty(cityName))
            {
                StringBuilder builder = new StringBuilder();
                for (int i = 0; i < cityName.Length && builder.Length < 64; i++)
                {
                    char c = cityName[i];
                    builder.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ' ' ? c : '_');
                }

                string trimmed = builder.ToString().Trim();
                if (trimmed.Length > 0)
                {
                    slug = trimmed;
                }
            }

            return Path.Combine(FolderPath(), slug + ".json");
        }

        private void LoadState(string cityName)
        {
            try
            {
                string path = PathFor(cityName);
                if (!File.Exists(path))
                {
                    BuildingStore.Reset(cityName);
                    return;
                }

                BuildingSaveFile file = JsonConvert.DeserializeObject<BuildingSaveFile>(File.ReadAllText(path, Encoding.UTF8));
                if (file == null || file.State == null)
                {
                    BuildingStore.Reset(cityName);
                    return;
                }

                BuildingStore.ImportState(file.State);
                ModDiagnostics.Info("基线已载入: " + path);
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("基线载入失败(按全新处理): " + exception.Message);
                BuildingStore.Reset(cityName);
            }
        }

        private void AutoSave(int frame)
        {
            if (!m_Dirty || string.IsNullOrEmpty(m_LoadedCity))
            {
                return;
            }

            if (m_NextSaveFrame > 0 && frame < m_NextSaveFrame)
            {
                return;
            }

            m_NextSaveFrame = frame + kAutosaveFrames;

            try
            {
                BuildingSaveFile file = new BuildingSaveFile();
                file.Version = 1;
                file.CityName = m_LoadedCity;
                file.SavedAtUtc = DateTime.UtcNow.ToString("o");
                file.State = BuildingStore.ExportState();

                string path = PathFor(m_LoadedCity);
                Directory.CreateDirectory(FolderPath());
                File.WriteAllText(path, JsonConvert.SerializeObject(file, Formatting.Indented), new UTF8Encoding(false));
                m_Dirty = false;
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("基线保存失败: " + exception.Message);
            }
        }
    }
}
