using Game.Prefabs;
using FinanceExchange.NaturalDisaster.Domain;
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;

namespace FinanceExchange.NaturalDisaster
{
    /// <summary>枚举到的一个候选 prefab（名字 + 实体）。</summary>
    internal struct DisasterPrefabEntry
    {
        public string Name;
        public Entity Entity;
    }

    /// <summary>
    /// 运行时 prefab 枚举的结论：哪个灾害对应哪个真实 prefab 实体。
    ///
    /// **为什么必须运行时枚举**：灾害 prefab 属于美术资产（在 .cok 资源包里），
    /// 不在 Game.dll 里，静态反编译看不到。枚举同时带来两个好处：
    ///   1. 自动适配游戏版本与 DLC（新 prefab 出现能匹配到；缺失时如实报告"未找到"）；
    ///   2. 遵守 <c>Game.Prefabs.Locked</c>（未解锁内容不触发，与游戏自己的生成器一致）。
    /// </summary>
    internal sealed class DisasterPrefabCatalog
    {
        private readonly Dictionary<string, Entity> m_Entities =
            new Dictionary<string, Entity>(StringComparer.Ordinal);

        private readonly Dictionary<string, string> m_Names =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private readonly Dictionary<string, string> m_Reasons =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>模拟灾害的摧毁来源 prefab（<c>Game.Events.Destruction</c> 类事件）。</summary>
        public Entity DestructionSource = Entity.Null;

        public string DestructionSourceName = string.Empty;

        /// <summary>扫描到的候选 prefab 总数（各族合计）。</summary>
        public int ScannedTotal;

        /// <summary>成功归类的灾害数。</summary>
        public int MatchedTotal;

        /// <summary>一行扫描结论（界面"游戏内探测"区块显示，也是游戏内验证的第一步）。</summary>
        public string ScanText = string.Empty;

        /// <summary>命中该灾害的 prefab 实体；未命中返回 <see cref="Entity.Null"/>。</summary>
        public Entity EntityFor(string kindId)
        {
            Entity entity;
            if (kindId != null && m_Entities.TryGetValue(kindId, out entity))
            {
                return entity;
            }

            return Entity.Null;
        }

        /// <summary>命中该灾害的 prefab 名（未命中为空串）。</summary>
        public string NameFor(string kindId)
        {
            string name;
            if (kindId != null && m_Names.TryGetValue(kindId, out name))
            {
                return name;
            }

            return string.Empty;
        }

        public string ReasonFor(string kindId)
        {
            string reason;
            if (kindId != null && m_Reasons.TryGetValue(kindId, out reason))
            {
                return reason;
            }

            return string.Empty;
        }

        public void Add(string kindId, Entity entity, string prefabName)
        {
            m_Entities[kindId] = entity;
            m_Names[kindId] = prefabName == null ? string.Empty : prefabName;
            MatchedTotal += 1;
        }

        public void SetReason(string kindId, string reason)
        {
            if (kindId != null)
            {
                m_Reasons[kindId] = reason == null ? string.Empty : reason;
            }
        }

        /// <summary>把结论转成界面用的可用性列表。</summary>
        public List<DisasterAvailability> ToAvailability(bool allowRealWeather)
        {
            List<DisasterAvailability> list = new List<DisasterAvailability>();
            DisasterDefinition[] definitions = DisasterCatalog.All();
            for (int i = 0; i < definitions.Length; i++)
            {
                DisasterDefinition definition = definitions[i];
                DisasterAvailability availability = new DisasterAvailability();
                availability.KindId = definition.Id;
                availability.PrefabName = NameFor(definition.Id);

                if (definition.Simulated)
                {
                    // 模拟灾害不需要自己的 prefab；摧毁来源 prefab 是否存在只影响"摧毁原因"文案。
                    availability.Available = true;
                    availability.ReasonZh = string.Empty;
                    availability.ReasonEn = string.Empty;
                    if (DestructionSource == Entity.Null)
                    {
                        availability.ReasonZh = "未找到游戏的「摧毁」类事件 prefab，"
                            + "将退化为无来源摧毁（建筑的「摧毁原因」文案可能显示未知）。功能仍可用。";
                        availability.ReasonEn = "No destruction event prefab was found; destroy events are sent "
                            + "without a source, so the 'destroyed by' text may read unknown. Still functional.";
                    }

                    list.Add(availability);
                    continue;
                }

                if (!allowRealWeather && definition.Family == DisasterFamily.Weather)
                {
                    availability.Available = false;
                    availability.ReasonZh = "设置里关闭了真实气象灾害。";
                    availability.ReasonEn = "Real weather disasters are disabled in the settings.";
                    list.Add(availability);
                    continue;
                }

                Entity entity = EntityFor(definition.Id);
                if (entity != Entity.Null)
                {
                    availability.Available = true;
                    availability.ReasonZh = string.Empty;
                    availability.ReasonEn = string.Empty;
                }
                else
                {
                    availability.Available = false;
                    string reason = ReasonFor(definition.Id);
                    availability.ReasonZh = string.IsNullOrEmpty(reason)
                        ? "未在当前游戏内容中找到对应灾害 prefab（本版本可能没有该灾害）。"
                        : reason;
                    availability.ReasonEn = "No matching disaster prefab was found in this game version.";
                }

                list.Add(availability);
            }

            return list;
        }
    }

    /// <summary>
    /// 灾害 prefab 枚举器。
    ///
    /// 查询形状**逐字照抄游戏自己的生成器**（证据见 docs/IL-EVIDENCE.md §5.1）：
    /// <c>WeatherHazardSystem.m_PhenomenonQuery = ReadOnly&lt;EventData&gt; + ReadOnly&lt;WeatherPhenomenonData&gt; + Exclude&lt;Locked&gt;</c>。
    /// 只要带 <c>EventData</c> 的就是「事件 prefab」（运行中的事件实例没有 EventData），
    /// 因此同一张查询就能把 prefab 与实例区分开。
    /// </summary>
    internal static class DisasterPrefabScanner
    {
        /// <summary>
        /// 扫描一次。任何一步失败都退化成"什么都没找到"，绝不抛异常。
        /// </summary>
        public static DisasterPrefabCatalog Scan(
            EntityManager entityManager,
            PrefabSystem prefabSystem,
            bool allowRealWeather)
        {
            DisasterPrefabCatalog catalog = new DisasterPrefabCatalog();

            try
            {
                // 被语义排除的候选（例如车辆失控事故：它也带 FireData，但不是建筑/森林火灾）。
                List<string> excluded = new List<string>();

                List<DisasterPrefabEntry> weather = ScanFamily(
                    entityManager, prefabSystem, DisasterFamily.Weather, excluded,
                    ComponentType.ReadOnly<EventData>(),
                    ComponentType.ReadOnly<WeatherPhenomenonData>(),
                    catalog);

                List<DisasterPrefabEntry> fire = ScanFamily(
                    entityManager, prefabSystem, DisasterFamily.Fire, excluded,
                    ComponentType.ReadOnly<EventData>(),
                    ComponentType.ReadOnly<FireData>(),
                    catalog);

                List<DisasterPrefabEntry> water = ScanFamily(
                    entityManager, prefabSystem, DisasterFamily.Water, excluded,
                    ComponentType.ReadOnly<EventData>(),
                    ComponentType.ReadOnly<WaterLevelChangeData>(),
                    catalog);

                // 摧毁来源（模拟灾害用）：Game.Events.Destruction 类事件。
                List<DisasterPrefabEntry> destruction = ScanFamily(
                    entityManager, prefabSystem, DisasterFamily.Ground, excluded,
                    ComponentType.ReadOnly<EventData>(),
                    ComponentType.ReadOnly<DestructionData>(),
                    catalog);

                ResolveDestructionSource(destruction, catalog);

                List<string> extras = new List<string>();
                Dictionary<string, List<DisasterPrefabEntry>> byFamily =
                    new Dictionary<string, List<DisasterPrefabEntry>>(StringComparer.Ordinal);
                byFamily[DisasterFamily.Weather] = weather;
                byFamily[DisasterFamily.Fire] = fire;
                byFamily[DisasterFamily.Water] = water;

                DisasterDefinition[] definitions = DisasterCatalog.All();
                for (int i = 0; i < definitions.Length; i++)
                {
                    DisasterDefinition definition = definitions[i];
                    if (definition.Simulated)
                    {
                        continue;
                    }

                    List<DisasterPrefabEntry> candidates;
                    if (!byFamily.TryGetValue(definition.Family, out candidates) || candidates.Count == 0)
                    {
                        catalog.SetReason(definition.Id,
                            "本游戏内容里没有「" + DisasterCatalog.FamilyLabelZh(definition.Family)
                            + "」族的事件 prefab。");
                        continue;
                    }

                    // 已经归类的候选不再重复参与匹配（同一 prefab 只服务一个灾害）。
                    List<DisasterPrefabEntry> free = new List<DisasterPrefabEntry>();
                    for (int c = 0; c < candidates.Count; c++)
                    {
                        if (!IsClaimed(catalog, candidates[c].Name))
                        {
                            free.Add(candidates[c]);
                        }
                    }

                    DisasterPrefabEntry matched;
                    if (!MatchKeyword(free, definition.PrefabKeywords, out matched))
                    {
                        catalog.SetReason(definition.Id,
                            "同族候选未命中关键字（" + definition.PrefabKeywords + "）；候选："
                            + JoinNames(free) + "。可在 Mod 日志里核对 prefab 名。");
                        continue;
                    }

                    catalog.Add(definition.Id, matched.Entity, matched.Name);
                }

                // 未归类候选如实列出：换版本 / 装 DLC 后能一眼看出新增了什么。
                DisasterDefinition[] all = DisasterCatalog.All();
                for (int f = 0; f < 3; f++)
                {
                    string family = f == 0 ? DisasterFamily.Weather
                        : (f == 1 ? DisasterFamily.Fire : DisasterFamily.Water);
                    List<DisasterPrefabEntry> list = byFamily[family];
                    for (int c = 0; c < list.Count; c++)
                    {
                        if (!IsClaimed(catalog, list[c].Name))
                        {
                            extras.Add(list[c].Name);
                        }
                    }
                }

                List<string> lines = new List<string>();
                lines.Add("候选 prefab " + catalog.ScannedTotal + " 个，归类成功 " + catalog.MatchedTotal + " 个");
                lines.Add("气象：" + JoinNames(weather));
                lines.Add("火灾：" + JoinNames(fire));
                lines.Add("水患：" + JoinNames(water));
                lines.Add("摧毁来源：" + (catalog.DestructionSource == Entity.Null
                    ? "未找到（降级为无来源摧毁）"
                    : catalog.DestructionSourceName));
                if (extras.Count > 0)
                {
                    lines.Add("未归类候选：" + JoinPlain(extras));
                }

                if (excluded.Count > 0)
                {
                    lines.Add("已排除（语义不符，不参与匹配）：" + JoinPlain(excluded));
                }

                if (!allowRealWeather)
                {
                    lines.Add("（设置已关闭真实气象灾害，气象项不会触发）");
                }

                catalog.ScanText = string.Join("；", lines.ToArray());
            }
            catch (Exception exception)
            {
                catalog.ScanText = "扫描失败（已安全降级）：" + exception.GetType().Name + ": " + exception.Message;
                ModDiagnostics.Warn("Prefab scan failed: " + exception.Message);
            }

            return catalog;
        }

        /// <summary>扫一族：返回该族全部候选 prefab（按名字排序，保证结果确定）。</summary>
        private static List<DisasterPrefabEntry> ScanFamily(
            EntityManager entityManager,
            PrefabSystem prefabSystem,
            string family,
            List<string> excluded,
            ComponentType eventData,
            ComponentType familyData,
            DisasterPrefabCatalog catalog)
        {
            List<DisasterPrefabEntry> entries = new List<DisasterPrefabEntry>();

            try
            {
                EntityQuery query = entityManager.CreateEntityQuery(
                    eventData,
                    familyData,
                    ComponentType.Exclude<Locked>());

                NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
                try
                {
                    catalog.ScannedTotal += entities.Length;
                    for (int i = 0; i < entities.Length; i++)
                    {
                        string name = SafeName(prefabSystem, entities[i]);
                        if (string.IsNullOrEmpty(name))
                        {
                            continue;
                        }

                        // 语义排除：名字对得上但**不是**这类灾害（见 IsExcludedFromFamily）。
                        if (IsExcludedFromFamily(family, name))
                        {
                            if (excluded != null)
                            {
                                excluded.Add(name);
                            }

                            continue;
                        }

                        DisasterPrefabEntry entry = new DisasterPrefabEntry();
                        entry.Name = name;
                        entry.Entity = entities[i];
                        entries.Add(entry);
                    }
                }
                finally
                {
                    entities.Dispose();
                    query.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Prefab scan (family) skipped: " + exception.Message);
            }

            entries.Sort(CompareEntries);
            return entries;
        }

        private static int CompareEntries(DisasterPrefabEntry a, DisasterPrefabEntry b)
        {
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 火灾族里**语义不符**的候选关键字（命中即从候选里剔除）。
        ///
        /// 依据：游戏内实测 `Prefab scan` 输出显示火灾族候选是
        /// `Building Fire / Forest Fire / Lightning Strike / Lose Control Accident`。
        /// 后两者带 `Game.Prefabs.FireData` 是因为它们确实会「起火」
        /// （雷击点燃、车辆失控撞车后起火），但它们**不是建筑/森林火灾**：
        ///   * `Lightning Strike` 已经由气象族（雷暴）认领；
        ///   * `Lose Control Accident` 是**车辆事故**，由游戏自己的
        ///     `AccidentVehicleSystem` 负责点火，语义上不属于自然灾害，
        ///     因此**从火灾族剔除**，也不做成独立灾害（本模组只做自然灾害）。
        /// 剔除而不是靠关键字不匹配来"碰巧避开"——后者一旦有人加宽关键字就会静默错配。
        /// </summary>
        private static readonly string[] kFireFamilyExclusions = new string[]
        {
            "lose control",
            "losecontrol",
            "accident",
            "vehicle",
            "traffic",
            "crash"
        };

        private static bool IsExcludedFromFamily(string family, string prefabName)
        {
            if (!string.Equals(family, DisasterFamily.Fire, StringComparison.Ordinal))
            {
                return false;
            }

            if (string.IsNullOrEmpty(prefabName))
            {
                return false;
            }

            for (int i = 0; i < kFireFamilyExclusions.Length; i++)
            {
                if (prefabName.IndexOf(kFireFamilyExclusions[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>该 prefab 名是否已被某个灾害占用。</summary>
        private static bool IsClaimed(DisasterPrefabCatalog catalog, string prefabName)
        {
            DisasterDefinition[] definitions = DisasterCatalog.All();
            for (int i = 0; i < definitions.Length; i++)
            {
                string matched = catalog.NameFor(definitions[i].Id);
                if (!string.IsNullOrEmpty(matched)
                    && string.Equals(matched, prefabName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 关键字匹配：<paramref name="keywords"/> 是逗号分隔的候选关键字，任一命中即算匹配。
        /// 多个候选同时命中时取**名字最短**的那个（例如 "Tornado" 优先于 "Tornado Warning"）。
        /// </summary>
        private static bool MatchKeyword(
            List<DisasterPrefabEntry> candidates,
            string keywords,
            out DisasterPrefabEntry matched)
        {
            matched = new DisasterPrefabEntry();
            if (candidates == null || candidates.Count == 0)
            {
                return false;
            }

            string[] parts = string.IsNullOrEmpty(keywords) ? new string[0] : keywords.Split(',');

            for (int i = 0; i < candidates.Count; i++)
            {
                DisasterPrefabEntry candidate = candidates[i];

                bool hit = false;
                for (int k = 0; k < parts.Length; k++)
                {
                    string keyword = parts[k].Trim();
                    if (keyword.Length == 0)
                    {
                        continue;
                    }

                    if (candidate.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hit = true;
                        break;
                    }
                }

                if (!hit)
                {
                    continue;
                }

                if (matched.Name == null || candidate.Name.Length < matched.Name.Length)
                {
                    matched = candidate;
                }
            }

            return matched.Name != null;
        }

        /// <summary>
        /// 选一个「摧毁来源」prefab：优先名字里带 destruction / collapse / debris 的，
        /// 否则用第一个候选。找不到就保持 <see cref="Entity.Null"/>（降级：无来源摧毁）。
        /// </summary>
        private static void ResolveDestructionSource(
            List<DisasterPrefabEntry> destruction,
            DisasterPrefabCatalog catalog)
        {
            if (destruction == null || destruction.Count == 0)
            {
                return;
            }

            DisasterPrefabEntry chosen = destruction[0];
            for (int i = 0; i < destruction.Count; i++)
            {
                string name = destruction[i].Name;
                if (name.IndexOf("destruction", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("collapse", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("debris", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    chosen = destruction[i];
                    break;
                }
            }

            catalog.DestructionSource = chosen.Entity;
            catalog.DestructionSourceName = chosen.Name;
        }

        private static string SafeName(PrefabSystem prefabSystem, Entity entity)
        {
            if (prefabSystem == null || entity == Entity.Null)
            {
                return string.Empty;
            }

            try
            {
                return prefabSystem.GetPrefabName(entity);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static string JoinNames(List<DisasterPrefabEntry> values)
        {
            if (values == null || values.Count == 0)
            {
                return "无候选";
            }

            string text = string.Empty;
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    text += " / ";
                }

                text += values[i].Name;
            }

            return text;
        }

        private static string JoinPlain(List<string> values)
        {
            if (values == null || values.Count == 0)
            {
                return "—";
            }

            string text = string.Empty;
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    text += " / ";
                }

                text += values[i];
            }

            return text;
        }
    }
}
