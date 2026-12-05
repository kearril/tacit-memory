# TacitMemory 开发指南

本文档提供代码地图、测试接缝、常用命令，以及提示词、Web 界面与核心术语的工程约定。系统行为见 [`design.md`](design.md)，架构取舍见 [`decisions.md`](decisions.md)。

## 1. 架构与模块边界

```mermaid
flowchart LR
    Client[客户端] -->|HTTP MCP /mcp| Mcp
    User[用户] -->|tacit 命令| Cli
    Browser[浏览器] -->|/ui 与 /api| Admin
    Cli -->|管理 API /api| Admin
    subgraph Host["tacit serve（ASP.NET Core）"]
        Mcp[MCP 工具与资源]
        Admin[管理 API 与 Web 界面]
    end
    Cli -->|init / connect / disconnect / show / probe| Facade
    Mcp -->|Tools| Service
    Admin -->|Browse / Reports / Settings / Maintenance / Access| Service
    subgraph Core["TacitMemory.Core"]
        Facade[门面 Tacit]
        Service[MemoryService]
        Writer[记忆写入]
        Index[派生索引与检索]
        Judge[判断]
        Upkeep[派生产物维护]
        Consolidation[整理报告]
        Backup[备份与恢复]
    end
    Facade --> Service
    Service --> Writer & Index & Consolidation & Backup
    Writer --> Judge & Upkeep
    Upkeep --> Index & Files[上下文文件与 skill]
    Writer --> Repo[(记忆仓库<br>Markdown + Git)]
    Index --> Db[(.cache/index.db<br>SQLite)]
    Index --> Aux[嵌入 / reranker]
    Judge --> Decision[决策模型]
```

### 程序集边界

| 程序集 | 职责 | 依赖 |
| :--- | :--- | :--- |
| `TacitMemory.Core` | 全部记忆与业务规则。仅公开门面 `Tacit`、`MemoryService` 及其子门面（`Tools`、`Browse`、`Reports`、`Settings`、`Maintenance`、`Access`）、契约类型与 `Localized`，其余均为 `internal` | 无 |
| `TacitMemory.Host` | HTTP 入口，分 `Mcp/`、`Api/`、`Web/` 三块，只做协议映射与安全防护，不含业务规则 | `Core` |
| `TacitMemory.Cli` | 命令行入口。`Program.cs` 唯一读取进程与环境，命令经 `CliConsole` 读写控制台；需服务的命令调管理 API，其余直调门面 | `Core`、`Host` |

### Core 关键数据流与不变量

- **`MemoryService`**：分进程级外壳（读写锁 `MaintenanceGate`、访问控制、客户端记录、`DerivedUpkeep`、重载生命周期）与配置级运行时（索引、辅助模型、工具、备份、同步、文件监听），启动与重载走同一构建路径。
- **配置与路径**：配置键在 `Configuration/ConfigKeys` 单一声明并派生加载、写出、设置页 schema 与密钥处理；仓库路径由 `MemoryLayout` 统一管理。SQLite 连接显式关闭连接池以便随时删库重建。
- **写入流**：工具经 `MemoryService.Tools` 取写锁 → 开启同步时先拉取 → 参数校验、凭据检测、短码核对与 `ChoiceJudge` 判断 → `MemoryWriter` 按行定点修改并单文件提交 → 同步索引 → 通知 `DerivedUpkeep` 刷新服务端说明、常驻区块及后台推送/自动备份。所有 `git` 调用须加 `-c core.quotepath=off` 并以 UTF-8 读取。
- **检索流**：`RecallPipeline` 按条件筛选 → FTS5 全文与零拷贝 SIMD 余弦向量召回 → RRF 融合 → 有界 1-hop 派生页图扩展 → Reranker 精排 → 白盒调分与两层通用门控。读取入口 `MemoryReader` 要求显式声明是否计入使用统计。
- **外部变化**：`FileSourceWatch` 监听记忆仓库与 `prompts/`，经 `DerivedUpkeep` 300 ms 去抖刷新；连续失败 5 次后标为索引可能过期，下次检索前全量兜底。

### 前端工程约定（`web/`）

- `web/openapi.json` 为管理 API 快照，经脚本生成 `src/api/schema.ts`；变更命令旁声明失效范围（`*_AFFECTS`）。
- 路由统一在 `src/lib/routes.ts` 构建与解析；外观状态与切换动效收口在 `src/lib/appearance.ts`。
- 页面目录位于 `src/pages/<页面>/`，页面间不互相导入；纯逻辑拆成同目录模块并附单元测试；中英双语字典以中文为类型基准。
- 本地运行 `bun run dev` 时，`/api` 默认代理到本机 `18888` 端口（可用 `TACIT_SERVICE_PORT` 覆盖）。

## 2. 测试接缝与常用命令

所有测试围绕公开契约编写，不访问公网或真实模型，使用进程内 HTTP 替身（`ModelDouble`、`WebDavDouble`、`ReleaseDouble`）与本地临时裸仓库模拟同步；`TestHome.ReleaseAddress` 默认指向无人监听的回环端口，更新检查不会访问 GitHub：

1. **`tests/TacitMemory.Core.Tests`**：通过 `Core` 公开门面测试，每用例使用独立临时 `TestHome` 与真实 `git`；异步刷新通过 internal 入口 `SettledAsync` 与 `TestHome.Clock` 确定性推进。
2. **`tests/TacitMemory.Host.Tests`**：进程内启动真实 HTTP `ServiceHost`，以 `127.0.0.2` 模拟其他设备连接。
3. **`tests/TacitMemory.Cli.Tests`**：进程内经 `CommandLine.RunAsync` 与 `CliConsole` 执行；因静态状态限制，测试类均须标注 `[Collection(CliCollection.Name)]`。
4. **`benchmarks/TacitMemory.Benchmarks` & `tests/TacitMemory.Benchmarks.Tests`**：独立基准工具（不进发行包），`recall` 经 `TraceRecallAsync` 评测召回率，`perf` 经 `InternalsVisibleTo` 测索引与端到端性能。

> **macOS 运行 Host / CLI 测试**：macOS 默认仅有 `127.0.0.1` 回环地址，需先添加别名（重启后失效）：`sudo ifconfig lo0 alias 127.0.0.2 up`

```bash
# .NET 定向 / 全量测试与格式
dotnet test tests/TacitMemory.Core.Tests
dotnet test tests/TacitMemory.Host.Tests
dotnet test tests/TacitMemory.Cli.Tests
dotnet test TacitMemory.slnx
dotnet format --verify-no-changes TacitMemory.slnx
dotnet format TacitMemory.slnx

# 修改管理 API 契约后更新并验证 OpenAPI 快照
TACIT_UPDATE_OPENAPI=1 dotnet test tests/TacitMemory.Host.Tests --filter "FullyQualifiedName~OpenApiTests"
dotnet test tests/TacitMemory.Host.Tests --filter "FullyQualifiedName~OpenApiTests"

# 前端检查与格式化（在 web/ 下，无需安装 .NET 或启动服务）
cd web && bun run check
cd web && bun run format

# 裁剪发行包冒烟（测试跑在未裁剪构建上，发版前必验）
build/smoke.sh <发布目录> [<期望版本>]
```

## 3. 提示词与判断修改约定

发给模型的文字按职责分流，改写前先核对归属，避免漂移与超限：

- **契约与策略分离**：调用格式、参数取值、短码来源与拒绝后「下一步」属于契约，只写在工具说明（`MemoryTools.cs`）与 `ToolText.Refuse` 中，记忆规则不复述。
- **时机与写法分离**：规定「何时检索、何时写、权限边界」的策略必须放在开局可见的环节（常驻区块或服务端说明）；「具体怎么写」放进按需读取的 `tacit-memory` skill（`MemorySkill.cs`）。同一时机不重复写同一条规则。
- **权限边界不可删**：红线仅由用户提出、改删画像条目须经用户同意——两处权限边界须在服务端说明与工具说明中保留。
- **容量与调试**：服务端说明固定部分上限 3000 字符、总长 4000 字符，新增固定文字前须用 `tacit show instructions` 核对余量。所有下发文本均可通过 `tacit show <instructions|rules|resident|skill|tools|remember|consolidate>`（前四项支持 `--default`）直接检视。
- **验证纪律**：给模型的文字固定英文；自动测试只守结构与长度上限，不锁死自然语言措辞，改动应源自真实使用摩擦并在客户端实测验证。四项决策判断的问题措辞与实测默认阈值（`decision.*`）绑定，修改判断问题措辞须重新测定对应阈值。

## 4. Web 界面设计约束

界面采用柔和 Bento 卡片风格，以清晰呈现状态与配置优先于装饰：

- **只引用令牌**：组件与页面样式统一使用 `web/src/styles/tokens.css` 暴露的令牌类名，不写死色值、字号、间距、圆角或动效数值。仅有两个例外：显式 `0`（如 `inset-0`）与 Radix 浮层只收数字的定位参数（`sideOffset`、`collisionPadding`，取值与相近间距令牌一致）。
- **调色盘与对比度**：新增调色盘只在 `tokens.css` 增加基础色块并在 `web/src/lib/appearance.ts` 登记名称，派生色由基础色自动算出。凡用作文字的颜色（次要文字、强调色、状态色、语法高亮）在表面色与自身浅底上均须达 4.5:1；整理日标记达 3:1 且不与警告色同色相。
- **状态与无障碍**：不单靠颜色区分状态，须同时配图标或文字；辅助模型「未配置」不是错误，不用错误色；所有面向人的文案走中英双语字典，不硬编码；系统开启减少动态效果时退化为即时切换或简单淡入淡出。
- **反馈控件语义统一**：

| 场景 | 控件 | 约束 |
| :--- | :--- | :--- |
| 表单输入非法 | 字段旁错误 | 文字取自服务返回说明 |
| 拒绝、失败或需采取行动 | 提示条（Alert） | 留在操作区旁不自动消失；**失败不只用 Toast** |
| 命令成功、无需后续操作 | 轻提示（Toast） | 仅承载成功，右下角自动消失 |
| 危险操作（恢复、解绑、重建索引等） | 确认对话框 | 确认按钮写明具体动作，不写「确定」 |
| 有独立步骤的任务 | 模态对话框 | 长时间操作禁用触发按钮并展示进行态 |

- **卡片层级与复用**：单视野最多两张浮起卡；染色卡每页最多一张、置顶且不放操作控件；其余按主次降级为平铺卡、描边卡（设置页）或页签卡（画像四节）。定稿部件抽至 `web/src/components/ui/` 或同页 `parts.tsx`，不合用时改部件本身，不在页面复制样式。
- **View Transition 动效坑**：换明暗或调色盘的圆形展开动画写在 CSS 中并引用时长/缓动令牌，JS 只传圆心与半径，**禁止在 JS 里读取并解析 CSS 时长令牌**——构建压缩 CSS 时会把 `360ms` 改写成 `.36s`，按数字解析会出错。

## 5. 易混术语速查

公开文档、界面 i18n、提示词与代码命名遵循以下用词，避免同义词漂移：

| 中文 | 英文 | 不用 |
| :--- | :--- | :--- |
| 画像 / 红线 / 协作规则 / 偏好 / 档案 | Persona / Red line / Working rule / Preference / Profile | 人设、禁令、底线、指令、喜好 |
| 主线 / 背景说明 / 近期摘要 | Workstream / Background / Recent | 项目、代码仓库名、近况清单、流水账 |
| 活动记录 / 活动 / 汇总（周汇总、月汇总） | Activity record / Activity / Summary | 日志、时间线、日报、周报、月报 |
| 细节页 / 小节 / 页头 / 专题 | Page / Section / Header / Topic | 笔记、卡片、chunk、front matter、话题 |
| 线索 / 别名 / 短码 | Cues / Alias / Short code | 标签、tags、关键词、条目 ID |
| 派生索引 / 检索追踪 / 主线简报 / 未决事项 | Derived index / Recall trace / Workstream brief / Open items | 数据库、检索调试、项目简报、TODO |
| 整理 / 完整整理 / 整理报告 | Consolidation / Complete consolidation / Consolidation report | 体检、checkup、全量整理、lint 结果 |
| 记忆规则 / 值得记标准 / 记忆指令 | Memory rules / Recording criteria / Memory command | 记忆提示词、写入条件、斜杠命令 |
| 常驻区块 / 服务端说明 / 常驻与按需 | Resident block / Server instructions / Resident & On-demand | 注入区、受管区块、系统提示、Push/Pull |
| 客户端 / 上下文文件 / 绑定 / 绑定预设 | Client / Context file / Binding / Binding preset | harness、宿主、IDE、安装、注册、适配 |
| 辅助模型 / 不可用 / 降级 / 决策模型 | Auxiliary models / Unavailable / Degraded mode / Decision model | 小模型、离线、未配置（混用）、分类器 |
| 常驻服务 / 管理 API / 重新加载 / 选边 | Memory service / Management API / Reload / Choose a side | 守护进程、admin、热更新、热重载、强推 |
| 访问密码 / 调色盘 / 机器名 | Access password / Palette / Machine name | 登录密码、token、主题、皮肤、设备 ID |
