using ExchangeExtension.Domain;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Companies;
using Game.Objects;
using Transform = Game.Objects.Transform;
using Game.Tools;
using Game.Zones;
using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace ExchangeExtension
{
    /// <summary>
    /// 「点击上市公司名字 → 相机飞到它的地块」（玩家 2026-11-04 需求，T-20261104-364）。
    ///
    /// 2026-11-05 修复（玩家实测：点了没反应）：
    ///   ① **业权链路写错了**：初版只查 `Owner`，但 CS2 里公司是建筑的 `Game.Buildings.Renter`
    ///      缓冲成员（`m_Renter`），不是 Owner —— 所以 `premises` 恒为 0，永远走到
    ///      「名下暂无可定位的地块业权」那条降级文案。现在先走 Renter，再退 Owner。
    ///   ② **坐标改走 `Game.Objects.Transform.m_Position`**（建筑实体一定有），
    ///      SubBlock→Block 只作兜底（街景/混合用地常缺）。
    ///   ③ 每一步都写 Info 日志（玩家点一次就能从日志判断死在哪一环），
    ///      并打印相机 pivot 的前后值，证明到底有没有写进去。
    ///
    /// 线程模型：UI 触发器只做 <see cref="ExtensionStore.RequestLocate"/> 入队；
    /// ECS 读取在 ExtensionRuntimeSystem 的主线程 OnUpdate 消费，绝不在 UI 线程碰 EntityManager。
    /// </summary>
    internal sealed class CompanyLocator
    {
        private readonly World m_World;
        /// <summary>定位后收近到的视野距离（米）；仅在当前比它更远时才收。</summary>
        private const float kLocateZoomTarget = 260f;

        private EntityQuery m_CompanyQuery;
        private EntityQuery m_RenterQuery;
        private EntityQuery m_OwnerQuery;
        private bool m_QueryReady;

        public CompanyLocator(World world)
        {
            m_World = world;
        }

        /// <summary>
        /// 执行一次定位，返回可直接进面板状态行的中文文案（成功与失败都有明确口径）。
        /// 任何一步失败都不动相机，绝不抛异常。
        /// </summary>
        public string Locate(string companyId)
        {
            try
            {
                int entityIndex = ListingSystem.EntityIndexFromCompanyId(companyId);
                if (entityIndex < 0)
                {
                    Log("locate: 无法解析 companyId=" + companyId);
                    return "无法解析该公司标识。";
                }

                if (m_World == null || !m_World.IsCreated)
                {
                    return "世界尚未就绪，稍后再试。";
                }

                // 每次点击都重建查询：读档 / 换城后 EntityManager 是新的，缓存的 EntityQuery
                // 会继续指向旧世界 ⇒ 恒返回 0 个实体，表现为"点了没反应"（2026-11-05 实测）。
                // 玩家点击是低频操作，重建一次全量查询的代价可以忽略。
                m_QueryReady = false;
                EnsureQueries();
                EntityManager entityManager = m_World.EntityManager;

                NativeArray<Entity> allCompanies = m_CompanyQuery.ToEntityArray(Allocator.Temp);
                int companyCount = allCompanies.Length;
                allCompanies.Dispose();
                Log("lookup index=" + entityIndex + " (" + companyId + ") companies=" + companyCount);

                if (!CompanyExists(entityManager, entityIndex, out Entity company))
                {
                    Log("locate: 公司实体不存在 index=" + entityIndex + " (" + companyId + ")");
                    return "该公司已不在本市经营（破产或迁出），无法定位。";
                }

                int premises;
                float3 target;
                string chain;
                if (!TryFindPremises(entityManager, company, out premises, out target, out chain))
                {
                    Log("locate: 无坐标 index=" + entityIndex + " premises=" + premises + " chain=" + chain);
                    if (premises == 0)
                    {
                        return "该公司名下暂无可定位的地块业权（混合用地或居家办公）。";
                    }

                    return "地块坐标暂不可用（业权建筑 " + premises + " 处，但均未挂接坐标）。";
                }

                CameraController camera = UnityEngine.Object.FindObjectOfType<CameraController>();
                if (camera == null)
                {
                    Log("locate: 相机实例为空（非地图视图）");
                    return "相机不可用：请回到地图视图后再试。";
                }

                Vector3 before = camera.pivot;
                float zoomBefore = camera.zoom;
                camera.pivot = new Vector3(target.x, target.y, target.z);

                // 视野优化：玩家通常在很远的俯瞰视角点名字，只挪 pivot 会「飞到一个看不清的小点」。
                // 只在拉得过远时收近（不动已经较近的视角，避免每次点击都强行改构图）。
                if (zoomBefore > kLocateZoomTarget)
                {
                    camera.zoom = kLocateZoomTarget;
                }

                Vector3 after = camera.pivot;
                float zoomAfter = camera.zoom;

                Log("locate ok: " + companyId + " chain=" + chain + " premises=" + premises
                    + " target=(" + target.x.ToString("0.##") + "," + target.y.ToString("0.##") + "," + target.z.ToString("0.##") + ")"
                    + " pivot " + Fmt(before) + " -> " + Fmt(after)
                    + " zoom " + zoomBefore.ToString("0.#") + " -> " + zoomAfter.ToString("0.#"));

                return "已定位到该公司地块（" + (chain == "renter" ? "经营场所" : "业权") + " " + premises + " 处）。";
            }
            catch (Exception exception)
            {
                Log("locate: 异常 " + exception.GetType().Name + ": " + exception.Message);
                return "定位失败，请稍后重试。";
            }
        }

        private static string Fmt(Vector3 v)
        {
            return "(" + v.x.ToString("0.##") + "," + v.y.ToString("0.##") + "," + v.z.ToString("0.##") + ")";
        }

        private static void Log(string message)
        {
            Mod.log.Info("[定位] " + message);
        }

        private void EnsureQueries()
        {
            if (m_QueryReady)
            {
                return;
            }

            EntityManager entityManager = m_World.EntityManager;
            m_CompanyQuery = entityManager.CreateEntityQuery(
                ComponentType.ReadOnly<CompanyData>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_RenterQuery = entityManager.CreateEntityQuery(
                ComponentType.ReadOnly<Renter>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_OwnerQuery = entityManager.CreateEntityQuery(
                ComponentType.ReadOnly<Owner>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_QueryReady = true;
        }

        private bool CompanyExists(EntityManager entityManager, int entityIndex, out Entity company)
        {
            company = Entity.Null;
            NativeArray<Entity> companies = m_CompanyQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < companies.Length; i++)
                {
                    if (companies[i].Index == entityIndex && entityManager.Exists(companies[i]))
                    {
                        company = companies[i];
                        return true;
                    }
                }
            }
            finally
            {
                companies.Dispose();
            }

            return false;
        }

        /// <summary>
        /// 找公司所在的建筑并取坐标。先走 Renter（公司的真实归属），再退 Owner（兼容自持物业）。
        /// premises 即使找不到坐标也会被填上，便于区分「没有场所」与「有场所但没坐标」。
        /// </summary>
        private bool TryFindPremises(
            EntityManager entityManager,
            Entity company,
            out int premises,
            out float3 position,
            out string chain)
        {
            premises = 0;
            position = default;
            chain = "renter";
            if (ScanRenterChain(entityManager, company, ref premises, ref position))
            {
                return true;
            }

            chain = "owner";
            if (ScanOwnerChain(entityManager, company, ref premises, ref position))
            {
                return true;
            }

            return false;
        }

        private bool ScanRenterChain(EntityManager entityManager, Entity company, ref int premises, ref float3 position)
        {
            bool hasTarget = false;
            NativeArray<Entity> buildings = m_RenterQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < buildings.Length; i++)
                {
                    Entity building = buildings[i];
                    DynamicBuffer<Renter> renters = entityManager.GetBuffer<Renter>(building, true);
                    bool matched = false;
                    for (int r = 0; r < renters.Length; r++)
                    {
                        Entity renter = renters[r].m_Renter;
                        if (renter == company)
                        {
                            matched = true;
                            break;
                        }
                    }

                    if (!matched)
                    {
                        continue;
                    }

                    premises += 1;
                    if (hasTarget)
                    {
                        continue;
                    }

                    if (TryGetBuildingPosition(entityManager, building, out float3 candidate))
                    {
                        position = candidate;
                        hasTarget = true;
                    }
                }
            }
            finally
            {
                buildings.Dispose();
            }

            return hasTarget;
        }

        private bool ScanOwnerChain(EntityManager entityManager, Entity company, ref int premises, ref float3 position)
        {
            bool hasTarget = false;
            NativeArray<Entity> holders = m_OwnerQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < holders.Length; i++)
                {
                    Entity holder = holders[i];
                    Owner owner = entityManager.GetComponentData<Owner>(holder);
                    if (owner.m_Owner != company)
                    {
                        continue;
                    }

                    premises += 1;
                    if (hasTarget)
                    {
                        continue;
                    }

                    if (TryGetBuildingPosition(entityManager, holder, out float3 candidate))
                    {
                        position = candidate;
                        hasTarget = true;
                    }
                }
            }
            finally
            {
                holders.Dispose();
            }

            return hasTarget;
        }

        /// <summary>建筑坐标：Transform 优先（一定有），SubBlock→Block 兜底。</summary>
        private static bool TryGetBuildingPosition(EntityManager entityManager, Entity entity, out float3 position)
        {
            position = default;
            if (entityManager.HasComponent<Transform>(entity))
            {
                position = entityManager.GetComponentData<Transform>(entity).m_Position;
                return true;
            }

            if (!entityManager.HasBuffer<SubBlock>(entity))
            {
                return false;
            }

            DynamicBuffer<SubBlock> subBlocks = entityManager.GetBuffer<SubBlock>(entity, true);
            for (int i = 0; i < subBlocks.Length; i++)
            {
                Entity block = subBlocks[i].m_SubBlock;
                if (block == Entity.Null || !entityManager.Exists(block) || !entityManager.HasComponent<Block>(block))
                {
                    continue;
                }

                position = entityManager.GetComponentData<Block>(block).m_Position;
                return true;
            }

            return false;
        }
    }
}