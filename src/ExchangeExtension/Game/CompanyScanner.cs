using FinanceExchange.ExchangeExtension.Domain;
using Game.Common;
using Game.Companies;
using Game.Tools;
using System;
using Unity.Collections;
using Unity.Entities;

namespace FinanceExchange.ExchangeExtension
{
    /// <summary>
    /// 本地公司扫描：为上市系统提供候选公司登记表。
    ///
    /// **数据来源（已用 Cecil 对 Game.dll 现场确认）**：
    ///   * 规模代理 → <c>Game.Companies.WorkProvider.m_MaxWorkers</c>（Int32，员工容量）；
    ///   * 实际员工数 → <c>Game.Companies.Employee</c> 动态缓冲区长度（m_Worker / m_Level）；
    ///   * 行业 → 公司实体上挂的公司类型组件（<c>OfficeCompany</c> / <c>CommercialCompany</c> /
    ///     <c>IndustrialCompany</c> / <c>ExtractorCompany</c> / <c>StorageCompany</c>）；
    ///     这些组件正是由 <c>Game.Prefabs.CompanyPrefab</c> 的 archetype 决定的，因此
    ///     等价于 prefab 的区类型，但**不需要 PrefabSystem 与 prefab 实体仍然存在**；
    ///   * 公司名 → <c>Game.UI.NameSystem.GetName(entity, false)</c>。其内部逻辑（IL 已核对）为
    ///     <c>CompanyData.m_Brand</c> → <c>NameSystem.GetId(brand, true)</c> → 本地化 ID；
    ///     本类用 <c>Colossal.Localization.LocalizationManager.activeDictionary.TryGetValue</c>
    ///     把 ID 翻成显示名（见 LocalizationResolver）。
    ///
    /// **降级策略**：任何一步失败都会退化为「区域 + 行业 + 实体序号」的**稳定生成名**
    /// （同一家公司每次扫描得到同一个名字），**绝不抛异常、绝不阻塞游戏**。
    ///
    /// **限流**：每游戏日最多扫描一次，且单次最多处理 <see cref="kMaxPerScan"/> 家公司。
    /// </summary>
    internal sealed class CompanyScanner
    {
        /// <summary>
        /// 单次扫描处理的公司上限，防止大地图卡帧。
        /// <c>internal</c>：运行时系统要把它作为"扫描覆盖率"上报给主模组，
        /// 让停牌判定窗口随城市规模自适应（<c>ListedCompanyLink.EffectiveMissingDaysBeforeSuspend</c>）。
        /// </summary>
        internal const int kMaxPerScan = 400;

        /// <summary>名字解析的每日预算（本地化查询比实体遍历贵）。</summary>
        private const int kNameBudgetPerScan = 120;

        private readonly World m_World;
        private EntityQuery m_CompanyQuery;
        private bool m_QueryReady;

        private int m_LastScanDay = int.MinValue;
        private int m_LastRegisteredCount;

        /// <summary>最近一次扫描看到的公司总数（停牌窗口自适应的依据，0 = 未知）。</summary>
        private int m_LastScanTotal;

        /// <summary>
        /// 轮转起点（玩家核查项）：与 <see cref="kMaxPerScan"/> 配套，
        /// 保证公司数超过单次上限时**所有**公司都会在若干天内被扫到。
        /// </summary>
        private int m_ScanOffset;

        public CompanyScanner(World world)
        {
            m_World = world;
        }

        /// <summary>最近一次扫描新增登记的公司数。</summary>
        public int LastRegisteredCount
        {
            get { return m_LastRegisteredCount; }
        }

        /// <summary>
        /// 最近一次扫描**看到的公司总数**（不是处理数）：停牌窗口自适应的依据。
        /// 0 = 还没扫过 / 扫描失败。
        /// </summary>
        public int LastScanTotal
        {
            get { return m_LastScanTotal; }
        }

        /// <summary>该游戏日是否已经扫过（供运行时系统决定要不要再扫）。</summary>
        public bool Scanned(int dayIndex)
        {
            return m_LastScanDay == dayIndex;
        }

        /// <summary>
        /// 执行一次扫描。**只在游戏日切换时调用**（调用方可先用 <see cref="Scanned"/> 判断）。
        /// </summary>
        public int Scan(int dayIndex)
        {
            m_LastRegisteredCount = 0;
            m_LastScanTotal = 0;
            m_LastScanDay = dayIndex;

            if (m_World == null || !m_World.IsCreated)
            {
                return 0;
            }

            try
            {
                if (!m_QueryReady)
                {
                    // 公司实体都带 CompanyData；员工容量在 WorkProvider 上。
                    m_CompanyQuery = m_World.EntityManager.CreateEntityQuery(
                        ComponentType.ReadOnly<CompanyData>(),
                        ComponentType.ReadOnly<WorkProvider>(),
                        ComponentType.Exclude<Deleted>(),
                        ComponentType.Exclude<Temp>());
                    m_QueryReady = true;
                }

                NativeArray<Entity> entities = m_CompanyQuery.ToEntityArray(Allocator.Temp);
                try
                {
                    EntityManager entityManager = m_World.EntityManager;
                    int nameBudget = kNameBudgetPerScan;
                    int count = 0;
                    int limit = entities.Length < kMaxPerScan ? entities.Length : kMaxPerScan;

                    // 公司总数（不是本次处理数）：主模组据此算停牌窗口，见 LastScanTotal。
                    m_LastScanTotal = entities.Length;

                    for (int step = 0; step < limit; step++)
                    {
                        // ⚠️ **轮转窗口**（玩家核查项的前提，别改回 for i < limit）：
                        // 旧实现每天只取查询结果的前 400 家，公司数 > 400 的城市里
                        // 其余公司**永远轮不到扫描** ⇒ 它们会连续"未被看到"，
                        // 于是"连续 5 日未见 ⇒ 停牌"会把它们全部**误停牌**（越大的城市误伤越多）。
                        // 现在每天从上次停下的位置继续，N 家公司在 ceil(N/400) 天内都会被看到。
                        int i = entities.Length == 0 ? 0 : (m_ScanOffset + step) % entities.Length;
                        Entity entity = entities[i];
                        if (entity == Entity.Null || !entityManager.Exists(entity))
                        {
                            continue;
                        }

                        if (!entityManager.HasComponent<WorkProvider>(entity)
                            || !entityManager.HasComponent<CompanyData>(entity))
                        {
                            continue;
                        }

                        WorkProvider provider = entityManager.GetComponentData<WorkProvider>(entity);
                        int scale = provider.m_MaxWorkers;

                        int employees = 0;
                        if (entityManager.HasBuffer<Employee>(entity))
                        {
                            employees = entityManager.GetBuffer<Employee>(entity, true).Length;
                        }

                        string companyId = ListingSystem.CompanyIdFor(entity.Index);
                        string sector = ResolveSector(entityManager, entity);

                        string name = null;
                        if (nameBudget > 0)
                        {
                            name = LocalizationResolver.TryResolveCompanyName(m_World, entity, entity.Index, sector);
                            nameBudget -= 1;
                        }

                        if (string.IsNullOrEmpty(name))
                        {
                            // 降级：稳定的生成名（不依赖本地化与 prefab 名称）。
                            name = FallbackName(sector, entity.Index);
                            ModDiagnostics.InfoThrottled("Company name fallback: " + companyId + " = " + name);
                        }
                        else
                        {
                            // 节流输出真名，便于在日志里直接核对（有预算上限，不会刷屏）。
                            ModDiagnostics.InfoThrottled("Company name resolved: " + companyId + " = " + name);
                        }

                        bool listed;
                        bool nameChanged;
                        if (ExtensionStore.TouchCompany(
                                companyId,
                                name,
                                sector,
                                scale,
                                employees,
                                entity.Index,
                                entity.Version,
                                dayIndex,
                                out listed,
                                out nameChanged))
                        {
                            count += 1;
                        }

                        // ===== 已上市公司的"实体还在不在"复核（玩家核查项）=====
                        // 判定权威在主模组（ListedCompanyLink）：版本变了 ⇒ 它自己停牌。
                        if (listed)
                        {
                            bool entityReplaced;
                            string bindError;
                            ExchangeBridge.TryLinkListedCompanyEntity(
                                companyId, entity.Index, entity.Version, name, sector, out entityReplaced, out bindError);

                            // 计时器清零：连续未见 = 从今天往后再数 5 天（阈值归主模组裁定）。
                            string seenError;
                            ExchangeBridge.TryNoteListedCompanySeen(companyId, dayIndex, out seenError);

                            // 游戏内改名 ⇒ 同步显示名；玩家改过名的会被主模组拒绝（返回 false，无害）。
                            if (nameChanged)
                            {
                                string syncError;
                                ExchangeBridge.TrySyncListedCompanyName(companyId, name, out syncError);
                            }
                        }
                    }

                    m_LastRegisteredCount = count;
                    // 下一日从这次停下的位置继续（与上面的轮转窗口配套）。
                    m_ScanOffset = entities.Length == 0 ? 0 : (m_ScanOffset + limit) % entities.Length;
                    return count;
                }
                finally
                {
                    entities.Dispose();
                }
            }
            catch (Exception exception)
            {
                // 扫描失败不能影响游戏循环：记录一次并保持上一次的登记表。
                ModDiagnostics.InfoThrottled("Company scan failed: " + exception.GetType().Name + ": " + exception.Message);
                return 0;
            }
        }

        /// <summary>
        /// 行业判定：按公司实体上挂的类型组件划分。
        /// 这些组件由 <c>CompanyPrefab</c> 的 archetype 决定，等价于 prefab 的区类型。
        /// </summary>
        private static string ResolveSector(EntityManager entityManager, Entity entity)
        {
            try
            {
                if (entityManager.HasComponent<OfficeCompany>(entity))
                {
                    return "办公";
                }

                if (entityManager.HasComponent<CommercialCompany>(entity))
                {
                    return "商业";
                }

                if (entityManager.HasComponent<ExtractorCompany>(entity)
                    || entityManager.HasComponent<ProcessingCompany>(entity)
                    || entityManager.HasComponent<IndustrialCompany>(entity))
                {
                    return "工业";
                }

                if (entityManager.HasComponent<StorageCompany>(entity))
                {
                    return "仓储";
                }

                if (entityManager.HasComponent<TransportCompany>(entity))
                {
                    return "运输";
                }

                if (entityManager.HasComponent<ResourceSeller>(entity))
                {
                    return "贸易";
                }

                if (entityManager.HasComponent<BuyingCompany>(entity))
                {
                    return "服务";
                }

                if (entityManager.HasComponent<Game.Net.OutsideConnection>(entity))
                {
                    return "对外";
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Sector resolve failed: " + exception.Message);
            }

            return "其他";
        }

        /// <summary>
        /// 稳定的降级名称：「本区第 N 家 + 行业 + 企业」。序号用实体 Index，因此同名公司不会漂移。
        /// </summary>
        public static string FallbackName(string sector, int entityIndex)
        {
            string prefix = string.IsNullOrEmpty(sector) ? "其他" : sector;
            int index = entityIndex < 0 ? 0 : entityIndex;
            return "本区第 " + index.ToString() + " 家" + prefix + "企业";
        }
    }
}
