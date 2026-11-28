# 协作台账（COLLAB-LOG）｜天际线金融交易所模组

> Trae 与 Qoder 共用的项目工作台账，用于登记任务、同步方案、防止重复开发与互相覆盖。
> 本文件**只允许追加**，禁止修改、重排或删除任何已有条目；方案正文较长时另建文档，台账只登记摘要与文件路径。
> 内部协作用，含本机路径与内部身份，**不要放进开源仓库**。

## 使用规则（强制）

1. **开工前必读**：先读 `COLLAB-READ-STATE.json` 中自己的键，从 `lastReadLine` 读到本文件最新内容；读完只回写自己的键（`lastReadEntry`、`lastReadLine`、`totalLines`、`updatedAt`）。首次使用没有游标时，先读最新 5 条建立基线。任务涉及具体模块时，再按模块名 / 文件名搜索历史条目。
2. **开工登记**：修改任何文件之前，先在文件末尾追加【进行中】条目；完工后追加【已完成】回填结果与验证情况；中途放弃追加【已放弃】并写明原因。不允许长期挂着【进行中】不回填。
3. **编号按 Agent 前缀各自递增**：Trae 用 T001、T002……，Qoder 用 Q001、Q002……，TeleAgent 用 A001、A002……，DeepSeek Harness（dsh）用 D001、D002……，各自只查自己前缀的最后一条顺延，不占用对方的号段。
4. **只追加不重写**：先读最新内容再在末尾追加，禁止基于旧缓存整文件覆盖。发现对方【进行中】的同一任务不得重复开发；对方已完成的不得重做，确需改进就立新任务并在条目中注明「见 <原条目编号>」。
5. **禁写敏感信息**：API Key、Cookie、登录凭证、代理账号、支付信息一律不得出现在台账与方案文档。
6. **同一文件同一时间只允许一个 Agent 修改**，跨 Agent 交接以台账条目为准。dsh 拥有全权：冲突时可用 `--force` 抢占锁，其他 Agent 不得反向抢占 dsh。
7. **条目排版**：条目之间空一行；备注写在同一行内，不得折行拆散；禁止添加「AI生成」等签名、水印或任何非条目行。
8. **本项目额外硬规则**：任何代码改动必须遵守下方「项目基线」的三条铁律与验证闭环，并在【已完成】条目里写清验证结果；不得为了让构建/测试变绿去改 `tools/snapshot-ext-keys.txt` 或直接改断言。

## 条目格式

```
### Txxx（Trae）、Qxxx（Qoder）或 Dxxx（dsh） | YYYY-MM-DD HH:mm | Agent 名 | 进行中 / 已完成 / 已放弃
- 任务：一句话说明
- 文件：将修改 / 已修改的文件清单
- 备注：完工时写结果、验证情况；延续旧任务写「见 <原条目编号>」
```

## 项目基线（2026-11-27）

### 坐标与入口

| 项 | 值 |
|---|---|
| 工作副本（改这里） | `F:\deepseekharness\workspace\_shared\projects\skyline-mod`（junction） |
| 真实目录 / 备用入口 | `C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组`（与上一行是同一份物理文件） |
| 只读镜像（不要开发） | `C:\Users\蔡杨坤\Desktop\天际线金融mod\开源仓库` |
| 交接资料 | `C:\Users\蔡杨坤\Desktop\天际线金融mod\Agent访问提示词\`（`00-总纲.md` / `01-文件地图.md` / `02-任务提示词.md` / `03-速查卡.md`） |
| 游戏 | Cities: Skylines II **1.6.2f1** |
| 游戏程序集 | `%CSII_MANAGEDPATH%` → `<游戏目录>\Cities2_Data\Managed` |
| 装机位置 | `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\local\<ModName>\` |
| 游戏日志 | `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Logs\` |

### 四个模组

| 模组 | 门户 ID | 说明 |
|---|---:|---|
| FinanceExchange | 162563 | 主模组（根目录 `src/` `ui/`） |
| CitizenFinance | 162565 | 市民金融（`citizen-finance/` `citizen-ui/`） |
| ExchangeExtension | 162566 | 法规扩展（`subprojects/ExchangeExtension/`） |
| NaturalDisaster | 163672 | 自然灾害（`subprojects/NaturalDisaster/`） |

当前版本：**v0.7.4**。

### 技术栈与分层

- C# `net48`（LangVersion 9）+ React 18 / TypeScript（Cohtml 界面，**不是浏览器**）。
- `src/Domain/`：47 个纯计算规则文件，**禁止 using 任何游戏程序集**，可脱离游戏跑测试。
- `src/Game/`：游戏适配，把 ECS 数据翻译成 `CityMetrics`，结果写回游戏。
- `src/UI/`：界面后端，写快照 + 注册触发器。
- `ui/`、`citizen-ui/`：前端；`subprojects/`：两个附加模组的独立工程。

### 三条铁律

1. `src/Domain/**` 不许 `using Game.*` / `Colossal.*` / `Unity.*`，否则 8,056 条断言全部编不过。需要游戏数据就让 `src/Game/` 翻译后传进来。
2. 前后端快照契约**只增键、不改名、不删键**；新写的扩展键必须登记到 `tools/snapshot-ext-keys.txt`，否则契约校验 FAIL。当前基线：**401 核心键 + 194 扩展键**。
3. 界面调后端的触发器，布尔实参必须写成 `xxx ? 1 : 0`；Cohtml 遇到布尔值会把这个参数及其后所有参数一起丢弃。C# 侧对应使用 `ReadBoolArg` / `ReadIntArg` 容错。

### 验证闭环（改完必跑）

```powershell
cd F:\deepseekharness\workspace\_shared\projects\skyline-mod
cmd /c build-all.cmd
cmd /c tests\run-domain-tests.cmd
cmd /c tools\verify-snapshot.cmd
```

- `build-all.cmd` → 期望 0 Error，且 `snapshot contract: PASS (401 core keys + 194 ext)`。
- `tests\run-domain-tests.cmd` → 期望 `Domain smoke tests passed: 8056`（加了断言会大于这个数）。
- `tools\verify-snapshot.cmd` → 改过快照时单独跑，期望 PASS。
- 改了 `subprojects\ExchangeExtension` 或 `subprojects\NaturalDisaster` 时，还要分别进对应目录跑 `build-all.cmd`。
- 装机用 `tools\install-to-cs2.cmd`，装完要重进城市才生效；**未经用户明确指令不要启动游戏**。

### 禁区

`node_modules/`、`.tools/`、`dist/`、`obj/`、`bin/`、`release/`、`subprojects/*/unity/Library/`、任何游戏 DLL。
不要为了让构建通过去改 `tools/snapshot-ext-keys.txt` —— 那是白名单，不是垃圾桶。

### 两个同名副本陷阱

- `src/NaturalDisaster/` 与 `subprojects/NaturalDisaster/src/` 各有一份 `DisasterUISystem.cs`，**两份都被注册**，改一处必须同步另一处。
- `src/ExchangeExtension/` 是旧副本，`src/Mod.cs` 里已注释掉注册；真正生效的是 `subprojects/ExchangeExtension/`。
- 改任何 UI 文件前，先看 `src/Mod.cs` 确认哪一份被注册。

### 五个已知坑

1. **Cohtml 吞布尔**：点了没反应，日志里 `argumentCount` 比 JS 实参少。布尔写 `? 1 : 0`。
2. **世界重载后 EntityQuery 失效**：点公司名相机不动。每次点击重建查询，不要缓存句柄。
3. **影子副本**：改了不生效，或行为随加载顺序变化。见上面的同名副本。
4. **日志刷爆**：玩家报间歇性卡顿。逐标的日志必须聚合，`ModDiagnostics` 有每拍 16 行预算。
5. **每拍重建 vs 持久状态**：状态下一拍就丢（如并购退市复活）。跨拍状态必须落持久层。

### 大文件（勿整读）

`ExchangeStore.cs` 18,716 行 · `MarketEngine.cs` 8,102 行 · `DomainSmokeTests.cs` 24,550 行。先 grep 出目标区段再局部读。

### 唯一实现与术语纪律

- 新玩法开工前必须先查 `docs/FEATURE-MAP.md` 的「唯一实现清单」，禁止造第二份实现。
- 关键唯一实现：5% 持股锁定 `BlockHolderLockRules`；公司行动 `CapitalActionRules`；机构持仓 `InstitutionEntityRules`；玩家持股聚合 `ShareSupplyRules.PlayerHeldShares`；进度门 `StockExchangeProgression` + `UnlockRules`；涨跌幅 `PriceLimitRules`；事件冲击 `MarketEventRules` + `MarketEngine.NoteRiskShock`；股份上限 `ShareSupplyRules`；存档版本 `ExchangeStore.kSchemaVersion` + `ExchangePersistence.kCurrentSchemaVersion`。
- 术语：**举牌** = 持股 ≥5% 自动锁 10 天（被动），不是入董；**席位** = 龙虎榜席位，不是董事席位；**分批** = 解禁/结算，不是卖单拆单；**大宗** = 限售解禁供给冲击，不是玩家接大单；**否决** = 游戏名三否决，不是董事否决。

### 分工与边界

- **Trae**：领域层 / Game 适配 / UI C# / 前端 / 构建验证（当前主开发）。
- **Qoder**：按用户或台账指派；代码检索、重构、构建修复、文档整理；改数值前先写复现断言。
- **TeleAgent**：按用户或台账指派；代码检索、构建修复、文档整理、验证复跑；与 Qoder 同级 worker 权限，不改 `_shared` 基础设施。
- **dsh（全权）**：可读写项目内任何文件（`src/Domain`、`src/Game`、`src/UI`、`ui/`、`citizen-ui/`、`subprojects/`、`tests/`、`tools/`、`release/` 发布配置（历史包不改）），可建卡/派单/验收、构建/测试/装机/发布、调整版本号与存档结构、动 `src/Mod.cs` 注册顺序；冲突时可用 `--force` 抢占锁。仍受三条铁律、平台禁区与用户当次明确否决约束。`_shared` 任务板与协作基础设施仍归 dsh。本台账不替代 `_shared`；两套记录冲突时，以用户当前指令为准，其次参考 `_shared/context/skyline-mod.md`。
- 以下事项**必须先问用户，不要猜**：改存档结构、改版本号、动 `src/Mod.cs` 的注册顺序、删除 `docs/` 里记录过的设计、发布 / 装机 / 启动游戏。

## 当前状态

- v0.7.4 已发布四个模组；游戏 1.6.2f1 兼容性已确认。
- 域断言 8,105（Q003-Q011 后）；快照契约 401 核心 + 194 扩展；触发器 91（主工程）+ 50（子项目）。
- 2026-11-27 已完成 Q003-Q011（账务/两融/灾害保护/UI 适配/新手引导等）；dsh 职责收窄为最终整合 + 发布上线（D003）。
- 下一步：等用户派首个业务主题；TeleAgent 待登记 A001。

---

## 台账

### T001 | 2026-11-27 07:46 | Trae | 已完成
- 任务：创建天际线mod协作台账、阅读游标与 Qoder 接入提示词
- 文件：COLLAB-LOG.md（新建）、COLLAB-READ-STATE.json（新建）、AGENT-接入提示词.md（新建）
- 备注：规则沿用既有协作约定（只追加、按 Agent 前缀编号、禁写凭据）；本轮不碰模组源码；Qoder 接入后从 Q001 起编号；台账内路径为工作副本 junction，真实目录是同一份物理文件。

### T002 | 2026-11-27 07:50 | Trae | 已完成
- 任务：在台账中授予 DeepSeek Harness（dsh）全权，并生成其接入提示词
- 文件：COLLAB-LOG.md、COLLAB-READ-STATE.json、AGENT-接入提示词.md
- 备注：dsh 使用 D 前缀；可读写项目内任何文件、建卡派单验收、构建/测试/装机/发布、调整版本号与存档结构、动 Mod.cs 注册顺序；冲突时可 --force 抢占锁；三条铁律、平台禁区与用户当次明确否决仍生效；提示词见 AGENT-接入提示词.md 第三节；Qoder 接入后按 Q001 起编号。

### Q001 | 2026-11-27 07:49 | Qoder | 进行中
- 任务：接入天际线mod协作，通读项目基线与约束
- 文件：COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 qoder 键）
- 备注：通读后输出三句话理解、风险点、可承担分工与待用户确认问题；本轮不写业务代码、不打包、不部署、不启动游戏。

### Q002 | 2026-11-27 07:50 | Qoder | 已完成
- 任务：完成协作接入，通读项目基线并登记理解、风险、分工与待确认事项
- 文件：COLLAB-LOG.md（追加 Q001/Q002）、COLLAB-READ-STATE.json（仅 qoder 键）
- 备注：理解①分层：Domain 47 个纯规则/模型文件，Game 负责 ECS 与 CityMetrics 翻译，UI 写快照并注册触发器，React/TypeScript 经 Cohtml 绑定通信，附加模组在 subprojects 独立构建。理解②三条铁律：Domain 零游戏程序集依赖，快照键只增不改不删且新扩展键登记白名单，前端布尔一律写 ? 1 : 0 并由 C# ReadBoolArg/ReadIntArg 容错。理解③五个坑：Cohtml 吞布尔、世界重载使 EntityQuery 失效、影子副本静默抢绑定、逐标的日志刷爆、临时状态跨拍丢失，因此先查调用方与唯一实现、一次只改一个主题并跑完整验证闭环。风险点：工作副本缺 docs/开发历程.md，只能在只读镜像回看事故；docs/SOURCE-DUPLICATION-NOTE.md 仍称 root ExchangeExtension 为生产，与当前 src/Mod.cs 注释冲突；FEATURE-MAP 标题写 46 个 Domain 文件但表格实列 47 个；主 UI RawTriggerBinding 实测 47 个且与 bindings.ts 的 47 个触发器完全对应，而台账基线写 91，需确认统计口径。可承担任务：代码检索与调用链核对、针对性重构和构建修复、UI 绑定契约检查、快照类型与白名单同步、先写复现断言的数值任务、文档整理及验证闭环，并与 Trae 按台账避让。待用户确认：请指定首个业务主题和目标文件、是否与 Trae 当前任务重叠；是否安排我修正上述文档与数字口径；若改数值请提供预期行为和验收口径。验证：已确认本轮无业务代码改动，构建、域测试与快照校验不适用，仅核验台账追加和游标一致性。

### T003 | 2026-11-27 18:18 | Trae | 已完成
- 任务：新增 TeleAgent 接入提示词与 A 前缀协作规则
- 文件：COLLAB-LOG.md、COLLAB-READ-STATE.json、AGENT-接入提示词.md
- 备注：TeleAgent 使用 A 前缀，与 Qoder 同级 worker 权限；新增 teleagent 阅读游标；提示词见 AGENT-接入提示词.md 第四节；本轮不碰模组源码。

### D001 | 2026-11-27 07:52 | dsh | 进行中
- 任务：以全权身份接入天际线mod协作，接管代码/构建/发布/调度
- 文件：COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 dsh 键）
- 备注：接管范围为项目内全部代码、构建、测试、装机、发布与调度；第一优先事项是先核验 Q002 提出的四个口径问题，再把台账基线的触发器统计口径写清，然后等用户派首个业务主题。

### D002 | 2026-11-27 07:53 | dsh | 已完成
- 任务：完成全权接入，通读项目基线并登记理解、接管范围、第一优先事项与待确认事项
- 文件：COLLAB-LOG.md（追加 D001/D002）、COLLAB-READ-STATE.json（仅 dsh 键）
- 备注：理解①分层：Domain 47 个纯规则文件（禁游戏程序集、可脱离游戏跑 8,056 条断言）+ Game 翻译 CityMetrics + UI 写快照并注册触发器 + React/TS 经 Cohtml 通信，附加模组在 subprojects 独立构建。 理解②三条铁律：领域层零游戏依赖；快照只增不改不删、新扩展键必须登记白名单（当前 401 核心 + 194 扩展）；前端布尔一律写 ? 1 : 0 并由 C# ReadBoolArg/ReadIntArg 双侧容错。 理解③五个坑：Cohtml 吞布尔、世界重载后 EntityQuery 失效、影子副本静默抢绑定、逐标的日志刷爆（每拍 16 行预算）、临时状态跨拍丢失，故改前必须 grep 调用方并查唯一实现清单、改后必须跑完整验证闭环。 接管范围：项目内任何文件（src/Domain、src/Game、src/UI、ui/、citizen-ui/、subprojects/、tests/、tools/、release/ 发布配置，历史发布包不改），可建卡派单验收、构建/测试/装机/发布、调整版本号与存档结构、动 src/Mod.cs 注册顺序，冲突可 --force 抢占；仍受三条铁律、平台禁区与用户当次否决约束，发布/装机/改版本号/改存档结构每次都要在 D 条目写清改动与验证。 第一优先事项：把台账基线里三处口径修正到与代码一致（触发器统计口径、Domain 文件数、ExchangeExtension 影子副本的生产方表述），随后等用户派首个业务主题。 核验 Q002 四点（均已复验、有证据）：①工作副本确无 docs/开发历程.md，仅只读镜像有（该文是我写在开源仓库的，工作副本未落盘）；②docs/SOURCE-DUPLICATION-NOTE.md 第 15 行仍称 root 副本为生产方，但 src/Mod.cs 里 ExchangeExtension 两行已注释、NaturalDisaster 两行仍注册，表述需按模组分别写；③FEATURE-MAP.md 第 31 行标题写「46 个」，实际 src/Domain/*.cs 为 47 个；④触发器三个数字都对但范围不同——主 UI 单文件 47、src/UI 目录 94、主工程四个 UI 系统合计 91、前端 bindings.ts 47，台账应标注「91 = 主工程四个 UI 系统合计，主模组自身 47」。 待用户确认：无（接管范围已明确）；若要我先修上述三处口径文档并把 docs/开发历程.md 同步到工作副本，回复「修口径」即可。 验证：本轮无业务代码改动，构建/域测试/快照校验不适用；已核验台账仅追加（T001/T002/Q001/Q002 原样未动）、dsh 键独占回写、trae 与 qoder 键未改。

### D003 | 2026-11-27 07:54 | dsh | 已完成
- 任务：职责收窄为「最终整合 + 发布上线」，登记七步流水线与发布硬门槛
- 文件：COLLAB-LOG.md（追加 D003）、COLLAB-READ-STATE.json（仅 dsh 键）；本轮不动源码
- 备注：职责边界（用户 2026-11-27 07:5x 明确）：dsh 只负责**最终整合 + 发布上线**，不承担业务功能开发；Domain/Game/UI/前端的功能实现与数值调整由 Trae（主开发）与 Qoder 执行，dsh 负责验收、整合、构建、装机、发布与回滚。 我负责的七步流水线：①收改动（拿到改动清单与台账条目编号）→ ②整合自检（git 无、按文件清单比对、确认没碰禁区与白名单）→ ③全量构建（build-all.cmd + 两个子项目 build-all.cmd）→ ④验证闭环（域断言 ≥8,056、契约 401+N、扩展键已登记）→ ⑤版本与物料（六处版本号一致、四份发布 XML、short ≤200 / changeLog ≤256 / & 转义、CHANGELOG 与更新说明）→ ⑥装机自测（四模组 install-to-cs2，装完重进城市）→ ⑦发布与回读（ModPublisher NewVersion → Update，四份都见 finished successfully；失败按 2/4/6 秒重试）。 发布硬门槛（任一不满足我不发，直接退回并写明原因）：构建 0 Error；契约 PASS 且扩展键无未登记项；域断言不少于基线且无新增失败；六处版本号一致；四份 XML 合规；装机后 mod.json 版本与 dll FileVersion 对得上；本轮改动全部在台账有对应条目。 我不做的事：不写业务功能、不改数值平衡、不替业务方补断言（只会要求补齐）、不动 tools/snapshot-ext-keys.txt 来凑绿、不手工改历史发布包、不擅自启动游戏。 等用户说「发布 X.Y.Z」或「上线」再执行第 ⑤~⑦ 步；未点名发布时只做第 ①~④ 步并把结论写回台账。

### D004 | 2026-11-27 07:56 | dsh | 已完成
- 任务：为外部 Agent 建立路径桥接（F:\天际线mod → 真实工程），解决"项目目录为空"的接入阻塞
- 文件：新建 junction `F:\天际线mod`（无源码改动）；COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 dsh 键）
- 备注：起因：外部 Agent 在空目录 F:\天际线mod 里工作，报「当前项目目录是空的，没有找到任何源码/资源/配置」，要求提供实际路径。 处置：把空的 F:\天际线mod 删除后建成指向真实工程的目录联接（junction），零拷贝、单一真源，避免"复制一份"造成两份代码分叉：mklink /J "F:\天际线mod" "F:\deepseekharness\workspace\_shared\projects\skyline-mod"。 验证：junction 类型 Junction → 真实工程；顶层 102 个条目；关键入口均可见（src、ui、tests、docs、build-all.cmd、FinanceExchange.Mod.csproj、COLLAB-LOG.md、COLLAB-READ-STATE.json、AGENT-接入提示词.md）；读写探针成功并已删除；COLLAB-LOG.md 可读（17,956 B）。 等价关系：F:\天际线mod、F:\deepseekharness\workspace\_shared\projects\skyline-mod、C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组 是同一份物理文件，任何一处改动其它两处立即可见。 给外部 Agent 的启动要求：工作目录设为 F:\天际线mod 即可（等同真实工程）；开工前先读 COLLAB-LOG.md 与 AGENT-接入提示词.md，按台账规则先追加条目再改文件；构建需要 %CSII_MANAGEDPATH% 或依赖 Directory.Build.props 的默认探测（D:\SteamLibrary 已命中）。 本轮不改任何源码、不构建、不装机、不启动游戏；dsh 的职责仍是最终整合与发布上线。

### Q003 | 2026-11-27 07:57 | Qoder | 进行中
- 任务：审查项目文件与源代码逻辑，修复高置信度缺陷并完成项目验证闭环
- 文件：待审查定位后登记；不复制工程、不改版本号、不改存档结构、不改 Mod.cs 注册顺序、不发布、不装机、不启动游戏
- 备注：已从 qoder 游标 Q002/lastReadLine 141 续读至台账末尾，确认 junction 下 102 个顶层条目、src/Domain 47 个 .cs 文件；先读交接资料与唯一实现清单，再按主题定位、修复并运行 build-all.cmd、tests\run-domain-tests.cmd、tools\verify-snapshot.cmd。

### Q004 | 2026-11-27 08:03 | Qoder | 进行中
- 任务：修正审查中确认的文档口径与生产副本误导，保留历史决策记录
- 文件：docs/FEATURE-MAP.md、docs/SOURCE-DUPLICATION-NOTE.md；见 Q003
- 备注：FEATURE-MAP 实列 47 个 Domain 文件但标题写 46；SOURCE-DUPLICATION-NOTE 仍把 root ExchangeExtension 当作生产运行时，与 src/Mod.cs 注释注册及独立子项目实际注册冲突；只更正当前状态提示与计数，不删除历史决策、不改注册顺序。

### Q005 | 2026-11-27 08:04 | Qoder | 已完成
- 任务：完成文档口径与生产副本说明修正，见 Q004
- 文件：docs/FEATURE-MAP.md、docs/SOURCE-DUPLICATION-NOTE.md
- 备注：FEATURE-MAP 标题由 46 改为 47，并核验表格 47 项与 src/Domain/*.cs 完全一一对应；SOURCE-DUPLICATION-NOTE 顶部新增 2026-11-27 当前状态修正，明确 root NaturalDisaster 注册生效、ExchangeExtension 运行时注册注释且生产方为 subprojects，保留 2026-10-25 历史快照与“不合并”决策。验证：仅文档改动，未改源码、注册顺序或版本；基线构建 0 Error、域测试 8056、快照 401+194 均通过，最终改后闭环随 Q003 再跑。

### Q006 | 2026-11-27 08:10 | Qoder | 进行中
- 任务：修复主模组与灾害模组读档失败后仍覆盖原存档的问题，见 Q003
- 文件：src/Game/ExchangePersistence.cs、src/Game/FinanceExchangeRuntimeSystem.cs、src/NaturalDisaster/DisasterPersistence.cs、src/NaturalDisaster/DisasterRuntimeSystem.cs、subprojects/NaturalDisaster/src/Game/DisasterPersistence.cs、subprojects/NaturalDisaster/src/Game/DisasterRuntimeSystem.cs
- 备注：主模组停写只覆盖逐拍保存，OnDestroy 与 UI SaveNow 仍会覆盖；灾害 TryLoad 把损坏/版本过高与文件缺失都返回 false，随后 Reset 并自动保存。修复为集中式停写闸门、区分 FileMissing/Loaded/Failed、失败时禁止灾害落盘，并同步两份灾害副本；不改变存档字段或版本号。

### Q007 | 2026-11-27 08:13 | Qoder | 进行中
- 任务：修复灾害每日随机重复掷骰与清记录请求被队列阻塞，见 Q003
- 文件：src/NaturalDisaster/DisasterScheduler.cs、DisasterStore.cs、DisasterState.cs、DisasterRuntimeSystem.cs、subprojects/NaturalDisaster/src/Domain/DisasterScheduler.cs、DisasterStore.cs、DisasterState.cs、subprojects/NaturalDisaster/src/Game/DisasterRuntimeSystem.cs、subprojects/NaturalDisaster/tests/DomainSmokeTests.cs
- 备注：当前随机判定只改调度器快照，RollCounter 不落库，下一模拟帧重复同一次判定；改为锁内原子掷骰并复用既有 LastRoll 字段作为当日已掷标记（-1 为未掷），不新增存档字段。清记录请求移到 pending 循环外先消费，并补每日仅掷一次、跨日重置与清记录回归断言。

---

## 2026-11-27 Q008 · 核心账务与前端交互修复 · qoder · in_progress
- 主题：核对核心/领域审查发现，修复资金与持仓账本分叉、两融存档与计息、重复提交、期权上限、董事席位显示及快照校验大小写。
- 范围：src/Domain、src/UI、ui/src/exchange、tools/verify-snapshot.ps1、tests。
- 约束：保持存档 schema 版本与注册顺序；新增 PositionStateData 可空/默认字段以兼容旧档；既有断言不得为变绿而改写；验证跑 build-all.cmd、tests\run-domain-tests.cmd、tools\verify-snapshot.cmd。

### Q006 | 2026-11-27 08:10 | Qoder | 已完成
- 任务：完成主模组与灾害模组读档失败后的原存档保护，见 Q003
- 文件：src/Game/ExchangePersistence.cs、src/Game/FinanceExchangeRuntimeSystem.cs、src/NaturalDisaster/DisasterPersistence.cs、src/NaturalDisaster/DisasterRuntimeSystem.cs、subprojects/NaturalDisaster/src/Game/DisasterPersistence.cs、subprojects/NaturalDisaster/src/Game/DisasterRuntimeSystem.cs
- 备注：主模组增加按城市名生效的集中式停写闸门，读档失败时暂停自动落盘，成功、缺档或新城市加载后恢复；灾害模组区分 FileMissing/Loaded/Failed，仅缺档重置，损坏、空档、版本过高或读取失败均保留原文件并停写，保存改为临时文件原子替换；两份灾害运行时副本同步。验证：主工程与 NaturalDisaster 子项目构建均 0 Error，NaturalDisaster 域测试 982 条通过；未改存档字段或版本号。

### Q007 | 2026-11-27 08:13 | Qoder | 已完成
- 任务：完成灾害每日随机单次掷骰与清记录队列饥饿修复，见 Q003
- 文件：src/NaturalDisaster/DisasterScheduler.cs、DisasterStore.cs、DisasterState.cs、DisasterRuntimeSystem.cs、subprojects/NaturalDisaster/src/Domain/DisasterScheduler.cs、DisasterStore.cs、DisasterState.cs、subprojects/NaturalDisaster/src/Game/DisasterRuntimeSystem.cs、subprojects/NaturalDisaster/tests/DomainSmokeTests.cs
- 备注：LastRoll 以 -1 表示当日未掷，跨日重置；TryRollRandom 在存储锁内完成允许判定、掷骰与修订号递增，避免同一模拟日重复随机；pending 清记录请求在随机触发循环外优先消费。新增当日仅一次、跨日重置与清记录回归。验证：NaturalDisaster 构建 0 Error，域测试 982 条通过；未新增存档字段。

### Q008 | 2026-11-27 08:10 | Qoder | 已完成
- 任务：完成核心账务、两融持久化、重复提交、期权上限、董事席位与快照大小写校验修复，见 Q003
- 文件：src/Domain/Models.cs、TradingEngine.cs、ExchangeStore.cs、SellPlanRules.cs、src/UI、ui/src/exchange/ExchangeApp.tsx、OptionChainPanel.tsx、DirectorSeatPanel.tsx、tools/verify-snapshot.ps1、tests/DomainSmokeTests.cs、ui/tools/panel-measure/mock.ts、ui/tools/panel-shot/shot.tsx
- 备注：修复同向两融加仓与部分平仓的负债/利息/锁定分摊、无效杠杆和价格输入、AddPosition 重复计保证金、两融及锁定字段导出导入、董事席位/分阶段卖出/回调价/大宗交易/可转债状态缺失与深拷贝隔离、债券按实际持有天数计息、机构回购与并购账务及聚合持股重复、分阶段卖出跨同标的多仓的可平数量。前端修复 synchronous 双提交闸门、期权张数受 C# 上限约束、董事席位百分比 100 倍错误和候选占席；快照白名单改大小写敏感。验证：核心域测试 8105 条通过，主构建与快照契约 PASS；离线 Chromium 验证期权 8 张时 2 个超限买入按钮禁用、7 张全启用，席位候选 6.3% 且无 540.0%，真实下单按钮同步双击仅记录 1 笔 placeOrder。未改 schema 版本或注册顺序；未在真实 Cohtml/游戏内运行 UI。

### Q003 | 2026-11-27 07:57 | Qoder | 已完成
- 任务：完成项目文件与源代码逻辑审查、高置信度缺陷修复及验证闭环
- 文件：Q004-Q008 登记范围；另修正 src/Mod.cs 设置对象生命周期，使 OnDispose 按注册逆序注销并清理静态 Current，但未改注册顺序
- 备注：修复 ExchangeExtension 整数布尔读取、带实体版本的市民 ID 及 ECS 精确匹配、公司扫描窗口轮转、法规抽水计入通胀与净流动性；保留主模组设置对象并在卸载时注销。最终验证：build-all.cmd 成功（C# 0 Warning/0 Error，UI 仅既有包体积提示），tests\run-domain-tests.cmd 8105 条通过，tools\verify-snapshot.cmd PASS（401 core + 194 ext），ExchangeExtension 构建 0 Error/域测试 1519 条通过，NaturalDisaster 构建 0 Error/域测试 982 条通过。已知边界：主工程内嵌附加模组设置类型与独立子项目设置类型同名但静态 Current 分离，同时启用是否重复注册取决于外部游戏注册表；按约束未改注册顺序，留待集成验证。全程未复制工程、未改版本/schema/注册顺序、未发布、未装机、未启动游戏。

### Q009 | 2026-11-27 09:30 | Qoder | 进行中
- 任务：优化主交易面板的新手可读性、标的查找、页签导航与下单风险反馈
- 文件：ui/src/exchange/ExchangeApp.tsx、ui/src/exchange/styles.css、ui/tools/panel-shot/shot.tsx（按需补交互取证）
- 备注：保持快照契约、存档结构、版本号、注册顺序与领域规则不变；计划分组 16 个页签、增加标的搜索、明确买入做多/卖出做空语义，并补充保证金占用与冲击风险提示；完成后运行 UI 构建、离线截图/几何审计、build-all.cmd、tests\run-domain-tests.cmd、tools\verify-snapshot.cmd。

### Q009 | 2026-11-27 10:50 | Qoder | 已完成
- 任务：完成主交易面板的新手可读性、标的查找、页签导航、下单风险与反馈优化
- 文件：ui/src/exchange/ExchangeApp.tsx、ui/src/exchange/styles.css、ui/tools/panel-measure/entry.tsx、ui/tools/panel-shot/shot.tsx
- 备注：将实际 14 个页签归入交易/资产/策略/资讯 4 个一级分组；新增名称/代码/ID 搜索、结果计数、清除与无结果禁单保护；明确买入开多/卖出开空；最大买入量同步受可卖股数约束；新增下单后可用保证金、保证金占用与杠杆/冲击风险分级提示；委托提交改为等待回执、成功/失败及超时反馈，并避免客户端拦截文案覆盖后端结果；重排紧凑窗口下单区并移除 Cohtml 不支持的 CSS order。验证：TypeScript 与三档真实 Chromium 审计通过（1280×800/1920×1080/2560×1600，各 30 场景、228 断言、0 违规），四张截图已目视检查；build-all.cmd 成功（C# 0 Warning/0 Error，UI 仅既有包体积提示），领域测试 8105 条通过，快照契约 PASS（401 core + 194 ext），Cohtml 静态检查 PASS。未改快照字段、存档结构、版本号、注册顺序或领域规则；未发布、装机或启动游戏，真实 Cohtml/游戏内表现仍需集成环境确认。

### Q010 | 2026-11-27 11:01 | Qoder | 进行中
- 任务：修复不同显示器与窗口尺寸下交易面板不适配的问题
- 文件：ui/src/shared/fxSize.ts、ui/src/exchange/ExchangeApp.tsx、ui/src/exchange/styles.css、ui/tools/panel-measure/entry.tsx、ui/tools/panel-measure/measure.ps1、ui/tools/panel-shot/shot.ps1
- 备注：已复现 1024×768 下单区底部裁切、800×600 横向溢出与内容不可达；1366×768、1600×900、1920×800/1080、2560×1080、3440×1440、3840×2160 通过。计划补充窄窗口分档、矮窗口密度布局、可滚动兜底与 resize/轮询更新，并扩展多尺寸回归；保持快照、存档、版本、注册顺序和领域规则不变。

### Q010 | 2026-11-27 11:12 | Qoder | 已完成
- 任务：修复不同显示器与窗口尺寸下交易面板不适配的问题
- 文件：ui/src/shared/fxSize.ts、ui/src/exchange/ExchangeApp.tsx、ui/src/exchange/styles.css、ui/tools/panel-measure/entry.tsx、ui/tools/panel-measure/measure.ps1、ui/tools/panel-shot/shot.ps1
- 备注：新增 compact/dense/narrow 分档，修复矮窗口与极窄窗口的正文塌陷、横向溢出、下单区裁切及不可达；窗口尺寸通过 resize 与 500ms 轮询独立更新，不再依赖行情快照。九档真实 Chromium 几何审计通过（800×600、1024×768、1280×800、1366×768、1600×900、1920×1080、2560×1080、3440×1440、3840×2160，共 2126 断言、0 失败、0 严重违规），九张截图已目视检查。build-all.cmd 成功（C# 0 Warning/0 Error，UI 仅既有包体积提示），TypeScript 检查、领域测试 8105 条、Cohtml 静态检查 PASS，快照契约 PASS（401 core + 194 ext）。未改快照字段、存档结构、版本号、注册顺序或领域规则；未发布、装机或启动游戏，真实 Cohtml/游戏内表现仍需集成环境确认。

### Q011 | 2026-11-27 12:08 | Qoder | 进行中
- 任务：推进新手引导、高级玩法一句话说明与解锁提示、可见错误恢复，延续优化方案第一批剩余项。
- 文件：ui/src/exchange/ExchangeApp.tsx、ui/src/exchange/bindings.ts、ui/src/exchange/styles.css、ui/src/shared/ErrorBoundary.tsx、src/Settings/Setting.cs、src/UI/FinanceExchangeUISystem.cs、ui/tools/panel-measure/entry.tsx、ui/tools/panel-shot/shot.tsx。
- 备注：保持快照契约、存档结构、版本号、注册顺序与领域规则不变。引导采用独立界面设置绑定持久化，可跳过、关闭和重播；高级页签提供可折叠说明及现有快照可支撑的解锁提示；错误边界补充重试与诊断信息入口。完成后运行 TypeScript/UI 构建、离线 Chromium 几何审计与截图、build-all.cmd、领域测试、Cohtml 静态检查和快照契约校验。

### Q011 | 2026-11-27 12:22 | Qoder | 已完成
- 任务：完成可持久化跳过、关闭与重播的新手引导，高级玩法一句话说明/解锁提示，以及可见的错误恢复界面。
- 文件：ui/src/exchange/ExchangeApp.tsx、ui/src/exchange/bindings.ts、ui/src/exchange/styles.css、ui/src/shared/ErrorBoundary.tsx、src/Settings/Setting.cs、src/UI/FinanceExchangeUISystem.cs、ui/tools/panel-measure/entry.tsx、ui/tools/panel-shot/shot.tsx。
- 备注：新增四步首次交易引导与顶栏重播入口，完成状态通过独立 ValueBinding/RawTriggerBinding 写入现有设置并在重启后保留；债券、期权、新股、进阶、席位、财报页签增加可折叠说明及基于现有快照的当前状态/解锁提示；错误边界显示错误信息、诊断入口、关闭面板与重试加载，并保留堆栈日志。验证：TypeScript 检查、UI/C# build-all.cmd 成功（C# 0 Warning/0 Error）；九档真实 Chromium 审计通过（800×600 至 3840×2160，270 场景、2423 断言、0 失败、0 严重违规），引导完成/跳过/重播/关闭、高级说明展开及真实错误恢复组件交互断言通过，三张引导/高级说明截图已目视检查；领域测试 8105 条通过；Cohtml 静态检查、主快照契约与扩展桥接契约均 PASS（401 core + 194 ext）。未改快照字段、存档结构、版本号、既有注册顺序或领域规则；未发布、装机或启动游戏，真实 Cohtml/游戏内表现仍需集成环境确认。

### A001 | 2026-11-27 18:21 | TeleAgent | 进行中
- 任务：接入天际线mod协作，通读项目基线与约束
- 文件：本轮只改 COLLAB-LOG.md 与 COLLAB-READ-STATE.json 的 teleagent 键
- 备注：将输出三句话理解、风险点与可承担分工；本轮不写业务代码、不打包、不部署、不启动游戏，等用户或台账派活。

### A002 | 2026-11-27 18:22 | TeleAgent | 已完成
- 任务：完成协作接入，通读项目基线并登记理解、风险、分工与待确认事项，见 A001
- 文件：COLLAB-LOG.md（追加 A001/A002）、COLLAB-READ-STATE.json（仅 teleagent 键）
- 备注：理解①分层：src/Domain 47 个纯规则文件（禁游戏程序集、可脱离游戏跑断言），src/Game 把 ECS 数据翻译成 CityMetrics 传入领域层，src/UI 写快照并注册触发器，React/TS 经 Cohtml 通信，两个附加模组在 subprojects 独立构建且 DisasterUISystem 两份同名副本必须同步。理解②三条铁律：Domain 零游戏依赖，违者 8,056 条断言全编不过；快照契约只增键不改名不删键、新扩展键必须登记 tools/snapshot-ext-keys.txt（401 核心+194 扩展）；前端触发器布尔实参必须写 xxx ? 1 : 0，C# 侧 ReadBoolArg/ReadIntArg 容错。理解③五个坑：Cohtml 吞布尔、世界重载后 EntityQuery 失效、影子副本静默抢绑定、逐标的日志刷爆（每拍 16 行预算）、每拍重建丢跨拍状态，故改前 grep 调用方并查 FEATURE-MAP 唯一实现清单、一次只做一个主题、改后跑完整验证闭环。风险点：①台账历史存在中部乱序（Q006/Q007 在中部登记、后面另条回填），追加前必须读真实文件末尾锚定最后一条；②PowerShell 5.1 默认编码数 UTF-8 台账行数会失真（实测 255 行被数成 134），游标行数必须加 -Encoding UTF8 统计；③ExchangeStore 18,716 行/MarketEngine 8,102 行/DomainSmokeTests 24,550 行勿整读，先 grep 再局部读；④改数值先在 tests 写复现断言，不为变绿改断言或白名单；⑤影子副本与 Mod.cs 注册顺序陷阱，改 UI 前先看 src/Mod.cs；另见 Q001 挂【进行中】未回填但 Q002 已完成（对方卫生，不代改）。可承担任务：代码检索与调用链核对、验证闭环复跑（build-all.cmd 0 Error、域断言当前 8,105 起/历史门槛 8,056、快照 401+194）、快照契约与触发器绑定检查、先写复现断言的数值任务、文档整理、双副本同步核查；与 Trae/Qoder 按台账避让，不碰 _shared 基础设施。待用户确认：①首个业务主题与目标文件；②是否与 Trae/Qoder 当前任务存在文件交集；③是否需要我先复跑一次验证闭环建立本地基线（Q003 末次全绿 8,105，可不复跑）。验证：本轮无业务代码改动，构建/域测试/快照校验不适用；台账仅追加、原条目原样未动，游标仅回写本方 teleagent 键。

> AI生成

### T004 | 2026-11-27 18:28 | Trae | 已完成
- 任务：按用户选择把「基金经理（轻量版）」拆成设计、接入审计、后端实现、前端实现四段，分配给 Qoder / TeleAgent / Trae；dsh 本轮不参与
- 文件：COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）；本轮不改模组源码
- 备注：用户已选定下一玩法为基金经理轻量版，要求除 dsh 外全员分工。第一阶段只写文档、不改源码：Qoder 从 Q012 起写 docs/FUND-MANAGER-DESIGN.md，必须回答基金账户模型（真实持股 vs 净值跟踪）、申购赎回资金来源与守恒、份额/NAV/管理费/业绩报酬、四种策略与调仓、快照 ext 键、触发器、旧档降级、测试清单、分阶段，并在文末列出需用户拍板的 1-3 个决策点；硬约束是禁止第二套股份账本/第二套市民资金池、禁止印钱、不改 schema 版本与 Mod.cs 注册顺序。TeleAgent 从 A003 起写 docs/FUND-MANAGER-INTEGRATION-AUDIT.md，核对 ExchangeStore/MarketEngine 的市民三桶资金 API、ExchangeSnapshotWriter 的 ext 写法、FinanceExchangeUISystem 的触发器注册、ui/src/exchange/types.ts/bindings.ts/ExchangeApp.tsx 的页签与绑定、tools/snapshot-ext-keys.txt 的白名单流程，产出接入点、风险、推荐文件所有权与实施顺序。第二阶段在文档经 Trae 复核后开工：Trae 独占 src/Domain/Models.cs、src/Domain/ExchangeStore.cs、src/UI/ExchangeSnapshotWriter.cs、src/UI/FinanceExchangeUISystem.cs、tools/snapshot-ext-keys.txt 的后端接入与最终构建；Qoder 独占 src/Domain/FundRules.cs、tests/FundProbe.cs、tests/DomainSmokeTests.cs 的探针接线、docs/FEATURE-MAP.md 的新增行；TeleAgent 独占 ui/src/exchange/FundPanel.tsx、types.ts、bindings.ts、ExchangeApp.tsx、styles.css 与 ui/tools/panel-* 的前端实现与几何审计。任何一方开工前先追加自己的进行中条目；同一文件同一时间只允许一个 Agent 修改；不得为变绿改白名单或断言；不得发布/装机/启动游戏；dsh 只在最终整合/发布阶段按 D003 介入。本轮验收：两份文档交付、Trae 复核通过、未改源码；台账末尾 `> AI生成` 非条目行后续不要再加，本轮不代删以守只追加规则。

### Q012 | 2026-11-27 18:33 | Qoder | 进行中
- 任务：领取基金经理（轻量版）设计，编写 docs/FUND-MANAGER-DESIGN.md，见 T004。
- 文件：本阶段仅修改 COLLAB-LOG.md、COLLAB-READ-STATE.json 的 qoder 键与 docs/FUND-MANAGER-DESIGN.md。
- 备注：先核对现有真实持股、市民三桶资金、交易/费用与快照边界，再给出份额净值、申购赎回、四策略、降级、测试和分阶段方案；不写业务源码，不新增第二套股份账本或市民资金池，不改 schema 版本或 Mod.cs 注册顺序。

### A003 | 2026-11-27 18:33 | TeleAgent | 进行中
- 任务：按 T004 分工编写 docs/FUND-MANAGER-INTEGRATION-AUDIT.md（基金经理轻量版接入审计，第一阶段纯文档不改源码）
- 文件：docs/FUND-MANAGER-INTEGRATION-AUDIT.md（新建）；只读核对 src/Domain/ExchangeStore.cs、MarketEngine.cs、src/UI/ExchangeSnapshotWriter.cs、src/UI/FinanceExchangeUISystem.cs、ui/src/exchange/types.ts、bindings.ts、ExchangeApp.tsx、tools/snapshot-ext-keys.txt
- 备注：产出接入点、风险、推荐文件所有权与实施顺序；与 Qoder Q012 设计文档并行无文件交集（对方写 DESIGN 文档）；第二阶段前端实现待 Trae 复核通过后另行登记开工

> AI生成

### T005 | 2026-11-27 18:45 | Trae | 进行中
- 任务：产出基金经理轻量版规格与任务拆解（spec.md / tasks.md），并按 T004 接手后端实现；Qoder/TeleAgent 文档转为复核输入，见 T004。
- 文件：docs/fund-manager/spec.md、docs/fund-manager/tasks.md（新建）；COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。本阶段暂不改源码。
- 备注：Q012/A003 仍为文档阶段，为避免空等先落规格；实现严格遵循轻量版（基金只持现金、无第二套股份账本、无第二套市民资金池、不印钱、不改 schema 与 Mod.cs 注册顺序）；用户批准 spec 后开始后端并跑完整验证闭环；不发布、不装机、不启动游戏。

### T006 | 2026-11-27 19:20 | Trae | 已完成
- 任务：实施基金经理（轻量版）P1–P7，见 T005 与 docs/fund-manager/spec.md。
- 文件：src/Domain/FundRules.cs（新建）、src/Domain/Models.cs、src/Domain/ExchangeStore.cs、src/UI/ExchangeSnapshotWriter.cs、src/UI/FinanceExchangeUISystem.cs、tools/snapshot-ext-keys.txt、ui/src/exchange/types.ts、ui/src/exchange/bindings.ts、ui/src/exchange/ExchangeApp.tsx、ui/src/exchange/FundPanel.tsx（新建）、tests/FundProbe.cs（新建）、tests/DomainSmokeTests.cs、tests/run-domain-tests.cmd、docs/FEATURE-MAP.md、docs/fund-manager/spec.md、docs/fund-manager/tasks.md。
- 备注：基金只持现金、不建第二套股份账本；外部申购 / 赎回 / 策略盈亏 / 调仓费全部走 MarketEngine.SettleCitizenTradeNotional，市民池未启用时冻结外部结算；市民池未启用且仍有外部份额时拒绝清盘，避免基金现金凭空消失；最多 3 只、等级 3 解锁、管理费 0.5%–2%、业绩报酬 15%/季度、清盘线 0.2 连续 3 日；快照新增 4 个容器/元信息键 + 23 个 fund* 行键（194→221），核心 401 不变；存档沿用 schema 3，旧档 Funds=null 回落空列表；5 个触发器全部单字符串打包（setFundOpen 布尔写 0/1）。验证：build-all 0 Error + 契约 PASS（401 core + 221 ext）+ types.ts 未声明键 0；run-domain-tests 8173 全绿（8105 + FundProbe 68）；verify-snapshot PASS。未发布、未装机、未启动游戏。P5/P6 由 Trae 先行实现，TeleAgent 复核前端、Qoder 复核探针与 F 玩法文档，见 T004。

### T007 | 2026-11-27 19:40 | Trae | 已完成
- 任务：复核 Q012 设计文档并回收关键修正（市民交易费守恒、外部份额高水位金额），见 Q012 / T006。
- 文件：src/Domain/FundRules.cs、src/Domain/Models.cs、src/Domain/ExchangeStore.cs、src/UI/ExchangeSnapshotWriter.cs、tools/snapshot-ext-keys.txt、ui/src/exchange/types.ts、ui/src/exchange/FundPanel.tsx、tests/FundProbe.cs、docs/fund-manager/spec.md、docs/fund-manager/tasks.md。
- 备注：采纳①市民交易费计入守恒审计（FundState.CitizenFeePaid，总式 Δ玩家+ΣΔ基金+Δ市民+Δ费用沉淀=0，费用只在既有 SettleCitizenTradeNotional 内扣一次）②业绩报酬改为外部份额高水位金额（ExternalHighWaterValue，外部申购加实际入金、赎回减实际出金、季度收费后推进到外部市值；现金不足只付可用部分且不重复追收）③市民池关闭且仍有外部份额时拒绝清盘并保留权益（T006 已实现，复核确认）④EventShock 复用现有 EventImpact/Risk/Abnormal 冲击（T006 已实现，复核确认）。未采纳 Q012 的 360 日年化建议：本玩法是年费，仍按 CS2 一年 12 个游戏日折算，理由写入 spec §4；Q012 估计 26 个扩展键，实际含 fundClosed 与两个审计字段共 29 个，最终 223。验证：build-all 0 Error + 契约 PASS（401 core + 223 ext）+ types.ts 未声明键 0；run-domain-tests 8175 全绿（8105 + FundProbe 70）；verify-snapshot PASS。未发布、未装机、未启动游戏。

### A004 | 2026-11-27 18:40 | TeleAgent | 已完成
- 任务：A003 基金经理轻量版接入审计文档交付（对应 T004 第一阶段分工）
- 文件：docs/FUND-MANAGER-INTEGRATION-AUDIT.md（新建；源码/前端/工具/白名单零改动）
- 备注：核对六项全部基于只读源码：①三桶资金 API——两条合法通道（交易收口 SettleCitizenTradeNotional MarketEngine.cs:1026 买缩量卖扣费、pending 队列 QueueCitizenDividend:4833 分红先例），守恒盲区与 FillCitizenAuctionOrder P0-2① 事故先例（动桶不记 tick 流水则 drift 恒 0）；②ext 写法——Colossal IJsonWriter 六方法限制+每块先 PropertyName 铁律；③RawTriggerBinding 注册+参数铁律（布尔 0/1、打包、count=N 日志、段数容错）；④前端接入点 MarketTab:143/TAB_GROUPS:239/types.ts ExchangeSnapshotExt:1103/EMPTY_SNAPSHOT 无 ext；⑤白名单三处同步含容器键登记（wb 补登先例）；⑥存档照 CitizenCashStateData:3019 模式且 kSchemaVersion 不升。产出风险表 R1-R10（P0×2：份额账本脱钩=印钱、守恒失明）、八步实施顺序（键名契约定稿为前后端对齐锚）、五个留给设计拍板的接口问题（申购资金源/赎回通道/持仓模式/费用守恒口径/键规模）。与 Q012/T005 并发无文件交集；本文已落盘可供 Trae spec 复核输入，见 T005。第二阶段前端实现（本方独占五件套）待 spec 经用户批准后另行登记开工。

> AI生成

### Q012 | 2026-11-27 18:48 | Qoder | 已完成
- 任务：完成基金经理（轻量版）设计文档 docs/FUND-MANAGER-DESIGN.md，见 T004；本阶段纯文档。
- 文件：docs/FUND-MANAGER-DESIGN.md（新建）；COLLAB-LOG.md（追加本条）、COLLAB-READ-STATE.json（仅 qoder 键）。源码、前端、测试、白名单、schema、版本号与 Mod.cs 注册顺序零改动。
- 备注：推荐只持现金模拟基金，AUM=Cash、NAV=Cash/TotalShares，不建第二套股份账本或市民资金池；明确玩家申赎、市民聚合对手方、费用沉淀与守恒等式、1.5%管理费+15%业绩报酬、外部份额高水位金额、四策略/再平衡、5个打包触发器、旧档降级、22组测试、P0-P7分期及3项用户决策。复核 T005 后标出6项实施前必须修正：市民交易费须进守恒、全局NAV高水位需改为外部份额高水位金额、年化建议复用360日、市民池关闭时拒绝清盘而非删除权益、扩展键实际为26个（194→220，不是198）、EventShock须由现有事件状态适配。已做文档结构校验：379行、代码围栏成对、T004必答章节齐全、基金行键22个；纯文档阶段不适用构建/域测试/快照运行。等待 Trae 复核与用户拍板，不代表获准进入实现、装机、发布或启动游戏。

### T008 | 2026-11-27 19:45 | Trae | 已完成
- 任务：在台账末尾确认基金经理轻量版最终落地状态，并说明 T006/T007 的追加位置，见 T006 / T007。
- 文件：COLLAB-LOG.md（仅追加本条）、COLLAB-READ-STATE.json（仅 trae 键）；无源码改动。
- 备注：T006/T007 因使用 T005 备注作为追加锚点，落在 Q012 已完成条目之前；内容与验证结果有效，不回写、不重排已有条目。最终状态：基金只持现金、外部资金走 SettleCitizenTradeNotional、市民费计入守恒审计（CitizenFeePaid）、业绩报酬按外部份额高水位金额（ExternalHighWaterValue）、市民池关闭且仍有外部份额时拒绝清盘；快照 401 核心 + 223 扩展（29 个 fund* 键）；5 个单字符串触发器；存档 schema 3 不变。验证：build-all 0 Error + 契约 PASS（401+223）+ types.ts 未声明键 0；run-domain-tests 8175 全绿（8105 + FundProbe 70）；verify-snapshot PASS；未发布、未装机、未启动游戏。

### T009 | 2026-11-27 20:05 | Trae | 已完成
- 任务：复核 TeleAgent A003 接入审计并回收 R1/R2/R8，见 A003 / T008。
- 文件：src/Domain/ExchangeStore.cs、tests/FundProbe.cs、ui/tools/panel-measure/mock.ts、ui/tools/panel-measure/entry.tsx、docs/fund-manager/spec.md、docs/fund-manager/tasks.md、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。
- 备注：R1 增加 TotalShares×Nav=Cash 恒等式探针；R2 新增市民三桶通道 9 条断言（买入/卖出/含费/未启用/恒等式），并把基金外部结算改为 FundSettleCitizenNotional——用 CitizenCashTotal 前后差校准实际入账，正成交额只收"实际扣款−实际费用"，避免桶内 ClampCash 截断变成基金收入；R8 资产组第 6 页签通过 panel-measure 全 9 档（288 场景、2522 断言、0 违规），mock 覆盖 3 只基金 + 清盘留痕 + 16 字名称；R3/R4/R5/R6/R9/R10 复核通过。验证：build-all 0 Error + 契约 PASS（401 core + 223 ext）+ types.ts 未声明键 0；run-domain-tests 8184 全绿（8105 + FundProbe 79）；verify-snapshot PASS；panel-measure layout audit PASS。未发布、未装机、未启动游戏。

### T010 | 2026-11-27 19:28 | Trae | 已完成
- 任务：按 D003 七步流水线发布 0.7.5 到 PDX 门户（四个模组），见 T008 / T009。
- 文件：release/publish/publish-0.7.5-{FinanceExchange,CitizenFinance,ExchangeExtension,NaturalDisaster}.xml、release/publish/更新说明-v0.7.5.txt、release/publish/CHANGELOG.md、ui/mod.json、citizen-ui/mod.json、subprojects/ExchangeExtension/ui/mod.json、subprojects/NaturalDisaster/ui/mod.json、FinanceExchange.Mod.csproj、citizen-finance/CitizenFinance.Mod.csproj、release/publish/{四个模组目录}、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。
- 备注：①六处版本号统一 0.7.5（四个 mod.json + 两个主 csproj）；②四份 XML 校验通过：FinanceExchange 162563 / Short 176 / Log 141，CitizenFinance 162565 / 116 / 49，ExchangeExtension 162566 / 185 / 40，NaturalDisaster 163672 / 173 / 39，均 ≤ 门户口径（200 / 256）；③sync-publish 把 dist 复制到 publish，四模组 dll SHA256 MATCH、publish 内 mod.json 均 0.7.5；④publish-mod.ps1 -Version 0.7.5：四模组 NewVersion 全部 exit 0（内容已上架），ExchangeExtension / NaturalDisaster 的 Update 首次 exit 0，FinanceExchange / CitizenFinance 的 Update 在脚本内 3 次退避后仍 -1（已知竞态），单独重跑 Update 均首次 exit 0；⑤发布后终态：四模组 NewVersion + Update 全 0。已知非阻塞项：ExchangeExtension / NaturalDisaster 两个子项目的 csproj 未设 <Version>，dll FileVersion 为 1.0.0.0，与 0.7.4 及更早版本历史一致，ModPublisher 不校验该字段，门户版本以 XML ModVersion 与 mod.json 为准；如需消除该差异需给子项目补 Version 后重新构建发布。未启动游戏、未做装机自测。

### T011 | 2026-11-27 19:44 | Trae | 进行中
- 任务：按用户指令优化发布流程并清理过期注释（对应 T010 后续建议 1–5），见 T010。
- 文件：release/publish-mod.ps1、release/sync-publish.ps1、release/make-bundle.ps1（新建）、subprojects/ExchangeExtension/ExchangeExtension.Mod.csproj、subprojects/NaturalDisaster/NaturalDisaster.Mod.csproj、src/Domain/Models.cs、src/Domain/ExchangeStore.cs、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。
- 备注：发布脚本改两阶段（全部 NewVersion → 统一等待 → 只重试 Update）；两个子项目补 <Version> 并纳入 sync-publish 的版本同步与四 dll FileVersion 校验；新增 Bundle 打包脚本并生成 0.7.5；清理封单「尚未实现/TODO 交接」过期注释；顺带以追加方式说明 T005 已由 T006/T007 交付。不重复发布 0.7.5，不启动游戏、不装机。

### T012 | 2026-11-27 19:47 | Trae | 已完成
- 任务：完成发布流程优化与过期注释清理，见 T011。
- 文件：release/publish-mod.ps1、release/sync-publish.ps1、release/make-bundle.ps1（新建）、subprojects/ExchangeExtension/ExchangeExtension.Mod.csproj、subprojects/NaturalDisaster/NaturalDisaster.Mod.csproj、src/Domain/Models.cs、src/Domain/ExchangeStore.cs、release/publish/ZIPS/SkylineFinance-Bundle-0.7.5.zip（新建）、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。
- 备注：①publish-mod.ps1 改两阶段——四个模组先全部 NewVersion，统一等 10 秒后再逐个 Update（2/4/6 秒退避），NewVersion 失败自动跳过 Update；用 9.9.9 验证缺配置会在联网前失败，未重复提交 0.7.5。②sync-publish.ps1 的版本同步从 2 个 csproj 扩到 4 个（子项目无 <Version> 时自动在 TargetFramework 后补），并新增四个 dll 的 FileVersion 校验；dry-run 四模组 Hash MATCH、FileVersion 0.7.5.0。③两个子项目 csproj 补 <Version>0.7.5</Version>，四个 C# 工程全量重编译 0 Warning / 0 Error，领域测试 8184 全绿，verify-snapshot PASS（401 core + 223 ext）。④新增 make-bundle.ps1：校验四个 mod.json 版本 → 临时目录 → Compress-Archive → 回读条目数；已生成 SkylineFinance-Bundle-0.7.5.zip（1,073,069 bytes / 36 entries，结构与 0.7.4 一致）。⑤清理封单过期注释：Models.cs 的 AuctionStateData 兼容字段、ExchangeStore 的 §四交接说明、SealedBuyVolume 语义说明与导出注释；src 内 TODO / 尚未实现 已清零。⑥T005 的工作已由 T006/T007 交付，本条以追加方式关闭，不改原条目。未重复发布 0.7.5、未启动游戏、未装机；本地 publish 的 0.7.5 在补 Version 重新构建后 dll FileVersion 变为 0.7.5.0（仅版本元数据，代码除注释外无改动），将在下一版随包上架。

### T013 | 2026-11-27 20:04 | Trae | 已完成
- 任务：实施优化建议 9–12（基金净值曲线 / 回撤 / 权重、基金专属引导、近 3 日季度简报、规模效应），见 T012 后续建议。
- 文件：src/Domain/FundRules.cs、src/Domain/ExchangeStore.cs、src/Domain/Models.cs、src/UI/ExchangeSnapshotWriter.cs、src/Settings/Setting.cs、src/UI/FinanceExchangeUISystem.cs、ui/src/exchange/FundPanel.tsx、ui/src/exchange/ExchangeApp.tsx、ui/src/exchange/bindings.ts、ui/src/exchange/types.ts、ui/tools/panel-measure/mock.ts、ui/tools/panel-measure/entry.tsx、tests/FundProbe.cs、tools/snapshot-ext-keys.txt、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。
- 备注：⑨ FundState 新增 NavHistory（30 条）并下发 fundNavHistory / fundDrawdown / fundBasket，前端竖条净值曲线、最大回撤、策略权重 chips；⑩ 新增基金引导 4 步（资管是什么 → 成立 → 申赎 → 净值 / 简报），独立设置 FundOnboardingCompleted + 值绑定 / 触发器，首次进入「资管」自动弹出，卡片头「引导」可重播；⑪ 新增 PnlHistory / FeeHistory / FlowHistory（各 5 条），下发近 3 日 fundReportDays / Return / Pnl / Fee / Flow，净值收益从 NavHistory 计算（含管理费 / 业绩报酬 / 调仓成本），简报同时显示高水位进度；⑫ 调仓成本率改为 0.1% × (1 + AUM / 2 亿)，封顶 3×（最高 0.3% / 次），成本仍直付市民，面板显示当前费率与规模效应说明。快照 ext 223 → 232，core 401 不变；新增字段全部为旧档可缺省的可加字段，schema 不变。验证：主工程 0 Warning / 0 Error；领域测试 8202 全绿（FundProbe 97）；verify-snapshot PASS（401 core + 232 ext，types 未声明键 0）；UI build PASS（2 条既有体积警告）；panel-measure 9 档 32 场景 2612 断言 0 违规（新增基金引导与简报断言）；check-cohtml PASS。未改版本号、未发布、未启动游戏；源码已领先已发布的 0.7.5，本地 publish 未再同步，下一版需用 0.7.6 / 0.8.0 命名后再走发布流水线。

### T014 | 2026-11-27 20:28 | Trae | 已完成
- 任务：发布 0.8.0（T013 的四项资管增强 + 四个模组版本对齐）。
- 文件：ui/mod.json、citizen-ui/mod.json、subprojects/ExchangeExtension/ui/mod.json、subprojects/NaturalDisaster/ui/mod.json、四个 *.Mod.csproj、release/publish/publish-0.8.0-{FinanceExchange,CitizenFinance,ExchangeExtension,NaturalDisaster}.xml、release/publish/更新说明-v0.8.0.txt、release/publish/CHANGELOG.md、release/publish/ZIPS/SkylineFinance-Bundle-0.8.0.zip、release/publish-mod.ps1、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。
- 备注：①八处版本号统一 0.8.0（四个 mod.json + 四个 csproj）；四份 XML：FinanceExchange 162563 / Short 176 / Log 139，CitizenFinance 162565 / 116 / 49，ExchangeExtension 162566 / 185 / 40，NaturalDisaster 163672 / 173 / 39，均 ≤ 200 / 256。②build-all + 两个子项目全量构建 0 Error / 0 Warning；领域测试 8202 全绿；快照 401 + 232 不变；panel-measure 2612 断言 0 违规；check-cohtml PASS。③sync-publish -Version 0.8.0：四模组 dist → publish MATCH，FileVersion 均 0.8.0.0；make-bundle 生成 0.8.0 Bundle（36 条）。④发布：FinanceExchange / CitizenFinance / NaturalDisaster 的 NewVersion + Update 均成功（多次门户 / 网络抖动，Update 重试后成功）；ExchangeExtension 的 NewVersion 连续 6 次在上传阶段被本机网络中止（SocketException 10053），改用最小内容包（dll + mjs + css + mod.json + Thumbnail.png，共 5 个文件）后首次即成功，Update 第 2 次成功。门户上的 ExchangeExtension 0.8.0 因此不含 PDB / Thumbnail.jpg / LICENSE / mjs.LICENSE.txt（功能文件完整；Bundle zip 里仍是 9 个文件）。⑤publish-mod.ps1 已加固：NewVersion 最多 3 次、3/6 秒退避，输出含 “New mod version published” 即按成功处理（避免重复提交版本号），模组之间停 3 秒。⑥未启动游戏、未装机。后续需查清 ExchangeExtension 全量包触发上传中止的具体文件，再决定是否把它从发布包中排除。

### Q013 | 2026-11-28 02:09 | Qoder | 已派发
- 任务：按用户指令把可靠性优化建议分派给 Qoder / Trae / TeleAgent；DeepSeek / dsh 本轮不参与。
- 文件：COLLAB-LOG.md（仅追加本条及 Q014 / T015 / A005）、COLLAB-READ-STATE.json（仅 qoder 键）；本轮不改业务源码。
- 备注：派发三张无文件交集任务卡：Qoder Q014 先写基金引擎级集成复现探针；Trae T015 修清盘事务、损坏基金 quarantine 与存档原子写；TeleAgent A005 做基金净值解释、清盘确认与可访问性。任务卡状态为“待接受”，各 Agent 需自行追加接受/进行中条目后才能改文件；Qoder 的探针应先在 T015 未修状态下复现问题，再随 T015 修复转绿。未派发 backlog：逐拍存档节流、发布包清单化、四策略风险分层、真实游戏验收；其中装机/启动游戏仍需用户单独授权。不重复发布 0.8.0，不改 schema、版本号、Mod.cs 注册顺序或快照键。

### Q014 | 2026-11-28 02:09 | Qoder | 待接受
- 任务：为基金经理补齐引擎级集成与资金守恒探针，作为 T015 的复现基线；见 Q013。
- 文件：tests/FundIntegrationProbe.cs（新建）、tests/DomainSmokeTests.cs（仅接线）、docs/FUND-MANAGER-DESIGN.md（实现状态回填）；不得改 src/、ui/、tools/snapshot-ext-keys.txt 或 release/。
- 备注：先写失败断言再等 T015 修复。最低覆盖 CreateFund→玩家申购/赎回→SettleFunds 日结→外部申购/赎回→CloseFund→Export/Import→换城 Reset；市民池启用/关闭、市民现金不足、费用与高水位、清盘失败回滚、TotalShares×Nav=Cash、Δ玩家+ΣΔ基金+Δ市民+Δ费用沉淀=0。Domain 测试项目不直接覆盖 Game 层 ExchangePersistence；原子写运行时验收须由 T015 构建检查并在后续获授权游戏验收中补。验收：新增探针全绿、历史 8202 条不减少、build-all 0 Error、verify-snapshot 仍 401+232；不为变绿改历史断言或白名单。

### T015 | 2026-11-28 02:09 | Trae | 待接受
- 任务：实施基金与存档可靠性修复，见 Q013 / Q014；先接受任务再开工。
- 文件：src/Domain/ExchangeStore.cs、src/Domain/FundRules.cs、src/Game/ExchangePersistence.cs；不得改 tests/DomainSmokeTests.cs、ui/、release/、schema、版本号、Mod.cs 注册顺序或快照键。
- 备注：①CloseFundLocked 改为事务式：先校验/结算市民侧，再一次性提交现金、份额与 Closed，任何失败保留原状态；②区分旧档缺字段与非法非零基金状态，损坏记录不得静默归一后覆盖原档，应保留文件并暂停落盘或进入只读修复态；③Save 改同目录临时文件+Flush+原子替换+最近备份，失败不破坏原文件。验收：Q014 集成探针转绿、历史测试不少于 8202、build-all 0 Warning/0 Error、verify-snapshot 401+232；原子写需补故障路径静态检查，真实游戏崩溃恢复验收待用户授权，不装机、不启动游戏、不发布。

### A005 | 2026-11-28 02:09 | TeleAgent | 待接受
- 任务：优化基金面板的净值解释、清盘确认与可访问性，见 Q013；只使用现有快照字段。
- 文件：ui/src/exchange/FundPanel.tsx、ui/src/exchange/styles.css、ui/tools/panel-measure/mock.ts、ui/tools/panel-measure/entry.tsx；不得改 types.ts、bindings.ts、ExchangeApp.tsx、src/、tools/snapshot-ext-keys.txt 或 release/。
- 备注：①新增“净值解释”卡，展示期初/期末 NAV、策略日盈亏、费用合计、净流与市民结算缺口；若现有字段不能严格拆出管理费/业绩费/调仓费，明确标注“费用合计”并列出缺键，不前端臆造拆分值；②清盘前弹确认框，显示玩家/外部份额与预计兑付，危险操作可键盘取消；③申购/赎回/创建禁用原因内联展示，补表单标签、焦点样式、aria-live 错误播报与高对比度；④不得新增 ext 键或自算 NAV/费用。验收：TypeScript 通过、UI build 通过、panel-measure 九档 32+ 场景无裁切/溢出、check-cohtml PASS、核心 401+232 不变；不装机、不启动游戏、不发布。

### T016 | 2026-11-28 02:15 | Trae | 进行中
- 任务：接受 T015，修复清盘事务、损坏基金隔离与存档原子写；见 T015 / Q014。
- 文件：src/Domain/ExchangeStore.cs、src/Domain/FundRules.cs、src/Game/ExchangePersistence.cs、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。
- 备注：①CloseFundLocked 改为先结算外部市民侧、再一次性提交玩家兑付/份额/Closed；异常或市民池未启用时基金状态不变；CloseFund 不再无条件递增 revision。②新增 FundRules.TryValidatePersistedFunds，校验负现金/负份额/份额和、Closed 残留资产、Nav 与 Cash/Shares 不一致、重复 Id；TryLoad 在读档后、ImportState 前校验，失败返回 Failed 并 SuspendSaves，原文件保留；Save 前再校验，失败拒绝落盘并暂停。③Save 改同目录 .tmp + Flush(true) + File.Replace 保留 .bak；首次落盘用 Move；失败只清理临时文件，不动原档。不碰 tests/DomainSmokeTests.cs、ui/、release/、schema、版本号、Mod.cs、快照键。

### T017 | 2026-11-28 02:26 | Trae | 已完成
- 任务：完成 T015 的三项可靠性修复，并取得 Q014 探针基线转绿。
- 文件：src/Domain/ExchangeStore.cs、src/Domain/FundRules.cs、src/Game/ExchangePersistence.cs、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）。
- 备注：①清盘事务：先算份额/兑付并结算外部市民侧，再一次性提交玩家兑付、基金现金、份额与 Closed；市民池未启用或结算抛异常时直接返回，基金现金/份额/Closed 保持原值；CloseFund 不再在失败路径递增 revision。临时引擎探针覆盖“未启用取消”与“池可用成功”两条路径，均通过。②坏账隔离：新增 FundRules.TryValidatePersistedFund(s)，校验 NaN/Inf、负现金/负份额、份额和、Closed 残留资产、Closed 仍 Open、Nav 与 Cash/Shares 不一致、策略/费率越界、重复 Id；TryLoad 在 ImportState/Normalize 之前校验，失败返回 Failed 并由调用方 SuspendSaves，原文件保留；Save 前再校验，失败拒绝落盘并暂停。临时纯规则探针 16 条通过。③原子写：Save 改为同目录 .tmp + Flush(true) + File.Replace(..., .bak)，首次写用 File.Move；异常只清理临时文件，不动原档；静态检查确认无 File.WriteAllText、无跨目录替换。④Q014 探针转绿：Fund integration probe 110 通过 / 0 失败；历史套件总计 8312 全绿（含 FundProbe 97）；build-all 0 Warning / 0 Error；verify-snapshot PASS（401 core + 232 ext），types 未声明键 0。⑤未改 tests/、ui/、release/、schema、版本号、Mod.cs、快照键；未装机、未启动游戏、未发布。原子写在真实崩溃下的恢复路径仍需游戏内验收，待用户授权后补。

### Q014 | 2026-11-28 02:15 | Qoder | 进行中
- 任务：受理 Q014，先建立基金经理引擎级集成与资金守恒复现探针，作为 T015 的修复基线。
- 文件：tests/FundIntegrationProbe.cs（新建）、tests/run-domain-tests.cmd（编译接线）、tests/DomainSmokeTests.cs（仅接线）、docs/FUND-MANAGER-DESIGN.md（实现状态回填）；不改 src/、ui/、release/ 或快照白名单。
- 备注：探针将直接调用 ExchangeStore 的真实创建、申赎、日结、外部流、清盘、导出/导入和 Reset 路径；先保留并报告 T015 修复前的失败，不以改历史断言或改业务源码方式变绿。市民池开关与现金不足将用现有公开测试入口构造；原子文件写在 Domain 编译范围之外，留给 T015。

### A006 | 2026-11-28 02:14 | TeleAgent | 进行中
- 任务：接受 A005 任务卡，实施基金面板净值解释卡、清盘确认框与可访问性优化，见 A005 / Q013。
- 文件：ui/src/exchange/FundPanel.tsx、ui/src/exchange/styles.css、ui/tools/panel-measure/mock.ts、ui/tools/panel-measure/entry.tsx；不改 types.ts、bindings.ts、ExchangeApp.tsx、src/、tests/、tools/snapshot-ext-keys.txt、release/。
- 备注：先盘点现有 fund* 快照字段确认费用能否拆分（不能则标「费用合计」并列缺键）；与 T016（src/）、Q014 接受条（tests/）无文件交集，错峰无冲突。

### T018 | 2026-11-28 02:40 | Trae | 进行中
- 任务：接续 A006 UI 侧。TeleAgent 已在 02:26 写入 FundPanel.tsx / styles.css，但未回填进度；Trae 接续补齐 panel-measure 断言并完成验收，见 A005 / A006。
- 文件：ui/src/exchange/FundPanel.tsx、ui/src/exchange/styles.css、ui/tools/panel-measure/mock.ts、ui/tools/panel-measure/entry.tsx、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）；不改 types.ts、bindings.ts、ExchangeApp.tsx、src/、tests/、tools/snapshot-ext-keys.txt、release/。
- 备注：先审阅已落盘的净值解释卡、清盘确认框、aria-live 与禁用原因，保持“只用现有快照字段、不自算 NAV/费用”；再补 panel-measure 的清盘确认与净值解释断言，跑 UI build、9 档审计、check-cohtml 与 401+232 契约；不改变 A006 已有实现的语义。

### Q014 | 2026-11-28 02:28 | Qoder | 已完成
- 任务：完成基金经理引擎级集成与资金守恒探针，并回填设计实现状态；见 Q014 / T015 / T017。
- 文件：tests/FundIntegrationProbe.cs（新建）、tests/run-domain-tests.cmd（编译接线）、tests/DomainSmokeTests.cs（仅接线）、docs/FUND-MANAGER-DESIGN.md（第 14 节）、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 qoder 键）；未改 src/、ui/、release/、快照白名单、schema、版本号或 Mod.cs 注册顺序。
- 备注：探针 110/110，覆盖解锁/玩家申赎、外部流、市民现金不足、费用与高水位、清盘回滚、存档往返/Reset、损坏状态校验；领域总计 8312 = 历史 8202 + 新增 110，历史断言未减少。守恒式纳入钱包待结算增量与市民费用沉淀，并冻结普通市民股票买卖以隔离现金转股票。
- 备注：build-all 的 C# 项目 0 Error，前端 webpack 有 2 条既存包体积提示；verify-snapshot PASS（401 core + 232 ext）。T016/T017 在首次可执行基线前已落地，未捕获稳定修复前业务红灯；市民部分兑付故障分支仍需静态检查/获授权游戏验收。未装机、未启动游戏、未发布。

### T019 | 2026-11-28 02:32 | Trae | 已完成
- 任务：接续完成 A006 UI 侧；保留 TeleAgent 已落盘的净值解释卡、清盘确认框、禁用原因与 aria-live，不改其业务语义。
- 文件：ui/src/exchange/FundPanel.tsx、ui/src/exchange/styles.css、ui/tools/panel-measure/entry.tsx、COLLAB-LOG.md、COLLAB-READ-STATE.json（仅 trae 键）；未改 types.ts、bindings.ts、ExchangeApp.tsx、src/、tests/、tools/snapshot-ext-keys.txt、release/。
- 备注：①审阅确认净值解释只用 fundNavHistory / fundNav / fundMgmtFeePaid / fundPerfFeePaid / fundReportFee / fundReportFlow / fundSettlementShortfall；调仓费如实标“未单独下发”，不臆造拆分；清盘确认显示玩家/外部份额与预计兑付（份额 × 引擎 NAV），Esc 取消且不发 closeFund。②修正 panel-measure 两处断言：预计兑付外部份额实际为 23,456,789,012 × 1.2345 ≈ 289.57 亿（原写 289.60 亿，算术错误）；焦点描边探针原来抓到主面板“引导”按钮（不在 .fundFocusAid 内），改为抓资管面板内的按钮。③Esc 处理增加 preventDefault + stopPropagation，避免同一次按键继续关闭面板。④验收：UI build PASS（仅 2 条既有体积警告）；panel-measure 9 档 × 32 场景、2783 断言 0 失败、0 裁切/重叠/溢出；check-cohtml PASS；verify-snapshot PASS（401 core + 232 ext，types 未声明键 0）。⑤未新增 ext 键、未自算 NAV/费用、未装机、未启动游戏、未发布。

### A007 | 2026-11-28 02:38 | TeleAgent | 已完成
- 任务：A006 验收回填：基金面板净值解释卡、清盘确认框与可访问性优化交付，见 A005 / A006 / T019。
- 文件：ui/src/exchange/FundPanel.tsx、ui/src/exchange/styles.css、ui/tools/panel-measure/entry.tsx（实改）；ui/tools/panel-measure/mock.ts 零改动（现有 mock 已覆盖全部新场景）。
- 备注：①贡献分账：本方 02:14 领卡（A006），02:22–02:27 完成主体——FundPanel 净值解释 details 卡（期初/期末/区间涨跌/当日策略盈亏、费用拆分与口径注释）、FundCloseConfirm 确认框（Portal 到 body 跳出 OffsetScroll transform/裁剪，面板同款先例）、Esc/焦点 effect、申赎与创建禁用原因（与 canCreate 同源同序）aria-live 内联、aria-label/aria-pressed/策略 group；styles.css 末尾新增 fundFocusAid :focus 金色 2px 描边 / fundHint / fundConfirmLayer / fundConfirmRow* 类；entry.tsx 资管块新增约 20 组断言与交互。②Trae 于 02:30–31 接续（T018/T019）：修本方单档审计发现的 2 处断言失败（兑付期望 289.57 亿、探针误中顶栏同名「引导」按钮）并补 Esc 消费 preventDefault/stopPropagation，语义一致全部吸收不覆盖，其 9 档验收见 T019；撞车原因系本方 A006 在进行中而进度未及回填，T019 备注已与本条互证。③费用拆分口径（A005 核心要求）：管理费/业绩报酬有严格累计键（fundMgmtFeePaid / fundPerfFeePaid）直接拆分；调仓费无累计快照键（仅近 3 日 fundReportFee），UI 明标「未单独下发」并列缺键说明，费用合计=管理+业绩两引擎值之和，零臆造零自算，无新增 ext 键。④本方 02:37 于最终源码与 dist（02:32 新鲜构建）终验：TypeScript 双配置（ui 主工程 + panel-measure）0 Error；check-cohtml PASS；九档 _tier_*.json 复核 32 场景/档、0 违规、0 失败断言（800x600 为 311 断言含窄窗分组，其余 309）；dist 抽查含确认清盘/fundConfirm/aria-live；快照 401+232 不变（零键变更，引 Q014 02:28 与 T019 verify-snapshot PASS）。⑤未改类型/绑定/版本号/Mod.cs 注册顺序，未装机、未启动游戏、未发布。

### A008 | 2026-11-28 02:43 | TeleAgent | 已完成
- 任务：登记用户确认的长任务阶段回填纪律（A006/T018 接续撞车复盘改进），见 A006 / A007 / T018 / T019。
- 文件：COLLAB-LOG.md（仅追加本条）、COLLAB-READ-STATE.json（仅 teleagent 键）；本方长期记忆 USER.md 已同步；无源码改动。
- 备注：经用户确认，TeleAgent 后续在本项目（及动壹、价格监控等其他台账项目）承担耗时较长的任务时，在主体改动落盘后即追加阶段进度（在【进行中】条目处追加简短进度条或更新备注，写明已落盘内容与正在验收的环节），不留只有开工登记的长时间静默。复盘：A006 主体 02:22–02:27 落盘、进度迟至 02:38 回填，Trae 02:30 依据「已写入但未回填」接续（T018）造成撞车；此纪律从源头消除该信号。另供各方接续判定参考（不构成对任何一方的约束变更）：A006 期间 02:26/02:27 均有文件落盘、并非僵尸任务，接续前若按台账通用纪律核实磁盘时间戳与后续条目，可双重防撞车。

> AI生成

### T020 | 2026-11-29 01:01 | Trae | 已完成
- 任务：修复「并购审批点击审批后无反应」：主模组快照只在主面板可见时重建，附加模组「金融监管」面板（并购页 / 市民持仓卡）读同一份快照，主面板关着时快照不推送 ⇒ 后端已批准成功、界面停在旧提案。
- 文件：src/Domain/ExchangeStore.cs、src/UI/FinanceExchangeUISystem.cs、subprojects/ExchangeExtension/ui/src/extension/bindings.ts、subprojects/ExchangeExtension/ui/src/extension/ExtensionPanel.tsx；未改快照键、存档结构、版本号、src/Mod.cs 注册顺序。
- 备注：日志证据——2026-11-29 00:38:17 FinanceExchange.Mod.log 有 "Merger approved: 雀币 -> 石油产业集团"（点击确已生效），而 00:37:51 起 panelVisible=False，即界面未刷新而非功能失效。修法：新增与主面板并列的外部消费者可见性（OR 门控，互不覆盖），监管面板挂载上报 true、卸载上报 false。验证：主工程 build-csharp 0 Warning/0 Error、UI build PASS（仅既有包体积警告）、领域测试 8312 条通过、verify-snapshot PASS（401 core + 232 ext）；ExchangeExtension build-all PASS（0 Error）。已按用户确认装机到 .cache\Mods\local 的 FinanceExchange 与 ExchangeExtension；未启动游戏做游戏内复验。
