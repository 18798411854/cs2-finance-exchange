# 上市公司「点击定位」设计（T-20261104-364）

> 作者：wb · 2026-11-04 22:5x · 基线 v0.6.7
> 玩家需求原话：*"想要一个可以定位追踪本地上市企业的功能，最好是点击上市公司名字就可以找到该公司在城市哪个位置"*
> 本文游戏 API 事实全部经 **dnfile 静态解析 + dotnet 编译探针**（探针已清理）双重核验，
> 不执行任何游戏代码；剩余不确定项集中在 §五，留给带游戏的验证窗口。不动主模组 `src/Domain`，不改版本号。

---

## 一、可行性结论

**可做，且不需要主模组任何改动。** 链路四段都有游戏原生 API：

```
面板点名字 → companyId 反解公司实体 → 带 Owner=公司 的建筑 → 建筑地块世界坐标 → 相机跳过去
```

## 二、已核验的游戏 API 事实（Game.dll @ dnfile + 编译探针）

| # | 事实 | 证据 |
|---|---|---|
| A | companyId = `COMP + entity.Index（D6）`，**可反解**出公司实体索引 | `ListingSystem.cs:153 CompanyIdFor` |
| B | **建筑 → 公司业权**：`Game.Common.Owner` 组件，唯一字段 `m_Owner : Unity.Entities.Entity`（签名 blob `06 11 82 e1` 解码 = TypeRef Entity ✓） | dnfile 解析 + 探针 `typeof(Owner)` 编译通过 |
| C | **地块中心坐标**：`Game.Zones.Block` 组件字段 `m_Position : float3`（签名 `06 11 81 49` = Unity.Mathematics.float3 ✓）、`m_Direction : float3`、`m_Size` | dnfile 解析 |
| D | **建筑 → sub-block 链**：`Game.Zones.SubBlock` 组件 `m_SubBlock : Entity` | dnfile 解析（挂在哪些实体上待游戏内枚举确认，见 §五-2） |
| E | **相机**：`Game.CameraController` 是 **MonoBehaviour**（Extends=UnityEngine.MonoBehaviour），`position / zoom / pivot` 都是**实例属性**，可读写；探针 `FindObjectOfType<CameraController>()` → `cam.position = …; cam.zoom = 30f` **编译通过** | 探针 + 编译器（比记忆靠谱：此前社区流传的"静态 API"说法不成立） |
| F | **不存在** `TileManager` / `ToolManager` / `Game.Net.Building` / `GetBlockLayout`（全托管 DLL 类型清单核对）——旧版设计稿凭印象写的这些 API 已全部剔除 | dnfile 全量遍历 |
| G | UI→C# 通道现成：`RawTriggerBinding(kGroup,…)` ↔ `trigger(...)`（禁 bindTriggerWithArgs 教训在 `bindings.ts` 头注释） | `ExtensionUISystem.cs:43` |
| H | 构建链可用：`dotnet 7.0.410` + `Directory.Build.props` 自动探测 Game.dll（D 盘命中），基线构建 0 警告 0 错误 | 实测 `dotnet build` exit 0 |

## 三之二、API 最终定稿（编译探针逐项验证，探针已清理）

| 结论 | 说明 |
|---|---|
| **业权方向是 建筑→公司** | 每个建筑实体挂 `Owner`（**IComponentData**，单 `m_Owner: Entity` = 业主公司/市民）。定位需**反向**：扫全部带 Owner 的建筑，按 `m_Owner.Index+Version` 归组出公司索引→建筑列表（一次遍历，惰性重建）。 |
| **`TileManager.GetBlockLayout` 不存在**（初稿凭印象写错，已证伪） | 托管 DLL 全类型清单里没有 TileManager。坐标链改为：**建筑 → `SubBlock`（IBufferElementData，`m_SubBlock: Entity`）→ 区块实体 → `Block`（IComponentData，`m_Position: float3`）**。三组件接口分类已用泛型约束探针验证通过。 |
| **相机 = 实例 API** | `Game.CameraController` 是 `MonoBehaviour`（静态属性不存在，探针 CS0120 证实）。定位用 `FindObjectOfType<CameraController>()` 拿实例，写 `pivot`（轨道相机注视地面点）为主、`position` 为备选；`zoom` 保持不变。**具体哪个生效留游戏内验证**（§五-1）。 |
| **`QuadTreeBoundsXZ` 不可用作组件读取**（探针 CS0315：非 IComponentData，类别不明） | 已从方案中剔除。 |
| 实体防复用假阳性 | `Entity.Index` 单独不可信（世界内可回收），一律 **Index+Version 双查** `entityManager.Exists(entity)`。 |

## 四、方案（定稿）

### 3.1 领域层（ListingSystem.cs）

新增纯函数（领域层不引 Unity，输入是已经算好的索引）：

```
public static int EntityIndexFromCompanyId(string companyId)  // 校验 COMP+D6，失败返回 -1
```

### 3.2 游戏层：`CompanyLocator.cs`（新文件，src/Game）

```
internal sealed class CompanyLocator
{
    // 惰性索引：companyEntityIndex → List<buildingEntityIndex>
    //   来源：EntityQuery(Owner) 全建筑遍历（Owner.m_Owner.Index 归组）
    //   重建时机：首次调用 / 每日节流 / Deleted 计数变化 / 读档复位
    //   成本：O(带业权建筑数)，一次性主线程遍历，不逐帧

    public LocateResult Locate(int companyEntityIndex)
    //  ① 公司实体存在性校验（Index+Version 双查，防实体复用假阳性）
    //  ② 索引查业权建筑列表；空 ⇒ LocateResult.NoPremises
    //  ③ 建筑 → SubBlock/Block 链取 m_Position（§五-2 定稿）
    //  ④ CameraController（FindObjectOfType，缓存实例，失效时重找）
    //     cam.position = 目标水平坐标 + 合理 Y；zoom 钳到街区可读档
    //  ⑤ 返回 Located / 原因
}
```

### 3.3 UI（ListingTab.tsx + bindings.ts + ExtensionUISystem.cs）

- 「已上市清单」公司名（`:224 listedName` 列）改为可点击：
  `trigger("ExchangeExtension", "locateCompany", companyId)`；
  候选表（待审批）同样可点（公司实体在申请阶段已存在）。
- `ExtensionUISystem` 注册 `RawTriggerBinding(kGroup,"locateCompany",OnLocateCompany)` →
  `EntityIndexFromCompanyId` → `CompanyLocator.Locate` → 失败原因经 `ExtensionStore.ReportMessage`
  回写消息槽（改名功能同款反馈机制）。
- 名字旁可选角标 `×N`（业权建筑数量，来自索引表），有信息量且零额外成本。

### 3.4 契约与存档影响

- 快照 **0 新键**（定位是瞬时动作，无状态）⇒ 不碰 401 核心键，也不占 T-360 `ext.*` 区。
- 缓存**不进存档**（实体索引跨读档无意义）；读档完成事件复位缓存即可。

## 四、边界与降级（诚实口径）

| 情况 | 表现 |
|---|---|
| 公司实体已消失（破产搬迁，Index 被复用） | Version 校验失败 ⇒"该公司已不在本市经营"，置灰 |
| 无业权建筑（混合用地/居家办公） | "未登记固定办公地"提示 |
| 地块链取不到坐标（理论不该发生） | "地块信息不可用"提示 |
| CameraController 实例为空（非游戏场景） | 静默禁用入口 |
| 多处业权建筑 | 定位第一处 + `×N` 角标 |

## 五、待游戏内验证清单（需要开游戏，归 DSH 窗口）

1. **相机写入语义**：直接 set `position` 是否瞬移可接受；若跳变生硬，探 `TryMatchPosition`
   （签名参数是 `IGameCameraController`，非 Vector3，编译器已给出）或分帧插值。
2. **建筑→坐标链定稿**：`SubBlock.m_SubBlock` 实际挂载位置与到 `Block`（有 `m_Position`）的
   正确走法——用一次性枚举工具（`/debug 打印带 Owner 建筑的组件清单`）确认；
   备选：探针里已见到 `GetCellCenter` 类系统（`Game.Simulation.*ToGridSystem`），可作为平行路线。
3. **大城索引耗时**：预估毫秒级，实测确认是否需要分帧。
4. zoom 落点档位（街区可读 ≈ 探针里 zoomRange 的实际数值）。

## 六、工作量拆解

| 步 | 内容 | 量 | 归属建议 |
|---|---|---|---|
| 1 | `EntityIndexFromCompanyId` + 单测 | 小 | wb 可直接做（域层纯函数，在 T-359 文档口径内）|
| 2 | `CompanyLocator.cs`（含 §五-2 定稿） | 中 | DSH（需开游戏验证坐标链）|
| 3 | 触发器注册 + bindings.ts + ListingTab 点击态 | 小 | wb 可与 1 同批 |
| 4 | 实城试点 + 相机手感调参 | 中 | DSH（游戏窗口）|

## 七、给 DSH 的一句话

功能成立、API 非推测（B/C/E 三条硬证据见 §二），**唯一真正的未知数只剩建筑→坐标链的走法（§五-2）**——
这是整条链最短的一环，枚举一次就能定稿；定稿后全套实现估计一个下午。
本设计文档取代早前一版凭社区印象写的草稿（TileManager/静态相机 API 等说法已证伪并清除）。
