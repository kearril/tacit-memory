# TacitMemory 开发指南

本文档提供代码地图、测试接缝、常用验证命令、Web 界面工程约定与核心术语速查。系统行为见 [`design.md`](design.md)，架构取舍见 [`decisions.md`](decisions.md)。

## 1. 架构与模块边界

```mermaid
flowchart LR
    Agent[AI 客户端] -->|托管区块| Context[上下文文件]
    Agent -->|tacit CLI| Cli
    User[用户] -->|tacit CLI| Cli
    Browser[浏览器] -->|/ui 网页 · /api| Host
    Cli -->|HTTP /api| Host
    Cli -->|init / check / guide / probe| Core
    subgraph Host["TacitMemory.Host（ASP.NET Core）"]
        Api[TacitHost / TacitApi / WebInterface]
    end
    Api --> Service
    subgraph Core["TacitMemory.Core"]
        Service[TacitService]
        Writes[MemoryWrites / Gatekeeper]
        Search[MemorySearch / SearchIndex]
        Injection[ContextInjector / ManagedBlock]
        Capture[TranscriptCollector / SessionFormats]
        Sync[RepoSync / WriteJournal]
    end
    Service --> Writes & Search & Injection & Capture & Sync
    Writes --> Memory[(memory/<br>Markdown + Git)]
    Capture --> Raw[(raw/<br>JSONL + Git)]
    Sync --> Memory & Raw
    Injection --> Context
    Search --> Db[(cache/index.db<br>SQLite + FTS5)]
    Search & Writes --> Models[Embedding / Decision 模型]
```

### 程序集边界

| 程序集 | 职责 | 依赖 |
| :--- | :--- | :--- |
| `TacitMemory.Core` | 全部记忆、解析、写入、检索、采集、同步与配置规则；类型全部保持 `internal`，经 `InternalsVisibleTo` 只对 `Host`、`Cli`（`tacit`）、`Benchmarks` 与测试开放 | 无 |
| `TacitMemory.Host` | 薄 HTTP 入口（`TacitHost`、`TacitApi`、`ApiJson`、`WebInterface`），负责 Kestrel 监听、安全护栏、JSON 源生成契约、OpenAPI 文档与 `/ui` 网页托管，不含业务规则，同样只对 `Cli` 与测试开放 | `Core` |
| `TacitMemory.Cli` | 命令行入口、命令帮助、内置写入指南（`AgentGuide`）、服务日志配置与 HTTP 客户端封装。除离线命令 `init`、`check`、`guide`、`probe`、`help` 与启动服务的 `serve` 外，全部经 HTTP 调用 `/api/*` | `Core`、`Host` |

### Core 代码地图与不变量

- **配置与初始化（`Settings/`、`Configuration/`）**：`SettingsLoader` 严格校验 `config.yaml` 并拒绝未知键；`ConfigFile` 读写 `config.yaml` 的书面值并按固定顺序只渲染非默认项；`SettingsEditor` 为 `/api/settings` 组装各项的值、默认值与来源，保存时校验哈希、应用改动、经 `SettingsLoader` 校验后原子写盘（密钥只写不读）；`ClientPresets` 提供客户端预设；`TacitInit` 初始化双仓 `.gitattributes` 与空配置。
- **文档解析与校验（`Documents/`）**：`PersonaText`、`CandidateList`、`WorkstreamText`、`PageText`、`ApplyTags`（`{expr}` 表达式解析与求交）与离线检查器 `MemoryCheck`（`tacit check`）。所有仓库文件经 `Injection/TextFile` 以 UTF-8 无 BOM、LF 写盘。
- **写入与守门（`Writing/`、`Decisions/`）**：`MemoryWrites` 串联凭据硬检（`CredentialCheck`）、1 步查重（`Gatekeeper`，内置 `NoneThreshold = 0.50`）、定点写盘（`PageEdit`、`PersonaEdit`、`WorkstreamEdit`）与单次原子提交。
- **索引与检索（`Search/`、`Index/`）**：`SearchIndex` 维护 `cache/index.db`（显式 `Pooling=False`、`PRAGMA quick_check` 损坏自愈、`Rebuild()` 删库清向量重来），`Chunker` 保证 ≤ 2000 字短页不拆分并按对话轮次切分原始会话；`MemorySearch` 执行双层 RRF 召回、Pages `supersedes`/wikilink 图扩展、Top-8+Top-8 合并与单次 17 选 1 决策门控（默认 `DefaultAbstain = 0.85`）。
- **采集与注入（`Transcripts/`、`Injection/`）**：`SessionFormats` 经 `Formats/` 下的 `ITranscriptFormat` 注册表分发 `claude` / `omp` / `antigravity` 主会话解析（白名单提取 + 结构/零提取哨兵，提取原生标题、`cwd` 与工具意图摘要，并清洗 `user` 系统注入标签）；`Redaction` 脱敏后再截断工具摘要与 `meta`；`TranscriptCollector` 过滤无回复残局与极短单轮探活、维护静默窗口（可由 `--force` 单次跳过）与 `state/transcripts.json` 水位线；`TranscriptFiles` 提供 O(1) 头尾读取与单遍摘要读取。`ContextInjector` + `ManagedBlock` + `ContextFile` 按客户端独立渲染受管区块。
- **同步与编排（`Sync/`、`Service/`、`Models/`）**：`RepoSync` + `WriteJournal` 持有每仓串行锁，服务提交携带 `Tacit-Op` trailer 防止 rebase 后重复重放，落盘后的本地 git 操作不受请求取消中断；`TacitService` 先完成冷索引与托管区块刷新再绑定 HTTP 监听，并通过串行去重的 `Background` 队列协调监听、定时拉取、定时采集与后台向量补算。`ModelClient` 对 429/5xx/网络故障做短重试（无冷却状态机）。

### 新增客户端会话采集格式清单

为新客户端接入原始会话采集时，按以下 5 步改动即可：
1. 在 `src/TacitMemory.Core/Transcripts/Formats/` 下实现 `ITranscriptFormat`（发现主会话文件并跳过子代理目录、按行提取用户/助手/单行工具意图与可选 `meta`、清洗该客户端系统注入噪音）；
2. 在 `SessionFormats.cs` 的格式注册表中注册名称与别名（`SettingsLoader`、`ApplyTags` 与客户端过滤均自动同步）；
3. 若该客户端需要开箱预设，在 `Settings/ClientPresets.cs` 补充上下文文件与会话目录路径；
4. 遵守隐私与稳健性约束：敏感字段统一交由 `Redaction` 脱敏后再截断，损坏行按行跳过，不把 thinking / 工具输出 / 图片写入 `raw/`；
5. 在 `tests/TacitMemory.Core.Tests/TranscriptCaptureTests.cs` 补充脱敏样本与边界测试（含子代理跳过、噪音清洗与零提取哨兵）。

### 前端工程约定（`web/`）

- **契约**：`web/openapi.json` 为 `/api/openapi.json` 的快照，`bun run generate` 据此生成 `src/api/schema.ts`；所有请求经 `src/api/client.ts` 的 `api` 与 `call` 发出。
- **页面**：今天（`/ui/`，往日为 `/ui/day/YYYY-MM-DD`）、记忆、设置（配置、外观、运行日志、关于）三页，路由集中在 `src/app/router.tsx`，路径常量在 `src/lib/routes.ts`；未知路径显示「页面不存在」。开发模式下另有 `/ui/kit` 展示全部手绘组件，构建产物不含此页。
- **文案**：界面上的所有文字（含 `aria-label`、`placeholder`、`title`）只写在 `src/copy/` 中，组件不写中文字面量；带数字或日期的句子写成函数。新增语言时只需按 `zh.ts` 的结构新增一份文案，并在 `copy/index.ts` 中选用。记忆文件里的结构词按文件原文显示、不翻译：画像的 Must、Defaults、About me、Capabilities、Domain、Trigger，主线与细节页的小节名（Background、State、Log 等）。原因：这些是 agent 与文件本身使用的名字，界面译成中文会让人对不上文件；中文说明写在结构词旁边。
- **样式**：配色、字体、手绘圆角、线宽等设计令牌集中在 `src/styles/index.css` 的 `@theme` 中，组件只引用令牌类名，不写死色值。手绘元素（纸片卡片与回形针/图钉固定件、波浪下划线、标签、对勾与划线、手绘图标）统一由 `src/components/pen.tsx` 与 `doodles.tsx` 提供，保持同一种笔触；和纸胶带令牌仅用于今日页待确认便利贴。底层纸面由零依赖原生 WebGL2 画布（`src/components/PaperCanvas.tsx`）按需绘制，静置自动休眠至 0 FPS，在关闭档、无 WebGL2 或上下文丢失时无缝退回原生 CSS `bg-dotted`；外观偏好只存浏览器 `localStorage`（`src/lib/paper-prefs.ts`）。会自己动的效果放在 `prefers-reduced-motion: no-preference` 内。
- **字体**：正文用 `IBM Plex Sans` + 霞鹜文楷 GB 屏幕版（`LXGW WenKai Screen`），标题用 `Newsreader` + `Noto Serif SC`，手写用 `Long Cang`，等宽用 `IBM Plex Mono`，全部通过本地分片按需加载（构建时只保留 WOFF2），运行时不请求任何外部域名。
- **开发实例**：`bun run dev` 必须通过 `TACIT_SERVICE_PORT` 指向一个使用独立 `TACIT_HOME` 的开发实例，没有默认端口，以免开发页面误连存放真实记忆的服务。`just web-dev` 一步完成：构建 CLI，在 `.dev/home` 建一个不挂任何客户端、也不配模型的实例（模型在设置页上填）并起在 18990，再把 Vite 起在 5199 并对局域网开放，Ctrl-C 同时停止两者；`just dev-reset` 清空这份数据。局域网或 MagicDNS 主机名写进仓库根目录未追踪的 `.env`（`TACIT_DEV_HOSTS=name1,name2`），IP 访问无需配置。
- **测试**：`*.test.ts` 在 Node 中测纯逻辑；`*.test.tsx` 在 jsdom 中用 Testing Library 渲染组件、以 `user-event` 模拟操作，锁住交互行为。视觉与动效仍靠浏览器目视验收。
  - jsdom 没有 popover 与模态 dialog，`src/test-dom-setup.ts` 统一补齐：popover 由 `@oddbird/popover-polyfill` 提供，外加一段属性选择器样式（polyfill 自带的 `.\:popover-open` 选择器 jsdom 匹配不了，不补则所有弹层都算隐藏）；`<dialog>` 只有开关与 `close` 事件的简易替身，没有顶层、背景惰性与 Esc，测试里用 `dialog.close()` 模拟 Esc，真实行为在浏览器里确认。

## 2. 测试接缝与常用命令

所有自动化测试围绕模块边界编写，不访问公网或真实模型，使用进程内替身（`ReleaseDouble`、`ModelDouble`、本地 stub 回调、本地临时裸仓库）与 `FixedTime` 确定性推进时钟：

1. **`tests/TacitMemory.Core.Tests`**：独立临时 `TestHome` + 真实 `git`；异步后台任务通过 `TacitService.IdleAsync()` 与手动 `OnFileChanged` 确定性验证。
2. **`tests/TacitMemory.Host.Tests`**：进程内启动真实 `TacitHost`，通过 `PeerClients` 模拟本机与他机来源，验证私网来源过滤、DNS 重绑定、本机名与 `allowedHosts` 放行、设置接口、模型未配置时的拒绝与 OpenAPI 快照（`OpenApiTests`）。
3. **`tests/TacitMemory.Cli.Tests`**：进程内经 `CommandLine.RunAsync` 与 `CliConsole` 验证命令解析、TTY 快速失败与完整读写闭环。
4. **`benchmarks/TacitMemory.Benchmarks` & `tests/TacitMemory.Benchmarks.Tests`**：独立基准工具（不进发行包），详见 [`benchmarks.md`](benchmarks.md)。

> **macOS 运行 Host / CLI 测试**：macOS 默认仅有 `127.0.0.1` 回环地址，需先添加别名（重启后失效）：`sudo ifconfig lo0 alias 127.0.0.2 up`

日常测试、格式检查、OpenAPI 快照更新、前端 `bun run check` 与 `just web-dev` 命令清单见根目录 [`AGENTS.md`](../AGENTS.md) 第 2 节；全量测试运行 `dotnet test TacitMemory.slnx`，自动格式化运行 `dotnet format TacitMemory.slnx`，修改 `build/*.sh` 时需留意兼容 macOS 自带 bash 3.2。

## 3. 内置引导与决策措辞约定

- **全英文内置文本**：托管区块引导、CLI 帮助与 `tacit guide`（`AgentGuide.cs`）、检索与守门员发给决策模型的指令均固定为英文，精炼客观，不重复文档。
- **措辞与阈值绑定**：`MemorySearch.Instructions`（默认 `abstainThreshold = 0.85`）与 `Gatekeeper.Instructions`（内置 `NoneThreshold = 0.50`）均与决策模型标定结果（基准采用 TypeSafe `jev-latest`）绑定；修改指令措辞后须在本地重跑 `regress` 回归或 Gatekeeper 标定。

## 4. 易混术语速查

公开文档、代码命名与界面文案遵循以下用词，避免同义词漂移：

| 中文 | 英文 | 不用 |
| :--- | :--- | :--- |
| 原始对话 / 原始仓 | Transcripts / `raw/` | 聊天记录、日志库、trace |
| 画像 / 待审候选 / 领域规则 | Persona / Candidates / Domain rules | 人设、建议库、场景提示 |
| 主线 / 交接记录 | Workstream / Log | 项目、流水账、日报 |
| 细节页 / 页头 / 废弃 / 替代 | Page / Header / Deprecated / Supersedes | 笔记、卡片、front matter、删除 |
| 适用标签前缀 | Apply tags (`{expr}`) | 环境标签、作用域码 |
| 派生索引 / 切块 / 弃答阈值 | Derived index / Chunk / Abstain threshold | 数据库、分片、最低分 |
| 守门员 / 查重拦截 | Gatekeeper / Duplicate block | 路由器、自动合并、分类器 |
| 托管区块 / 上下文文件 | Managed block / Context file | 注入区、系统提示、配置文件 |
| 嵌入模型 / 决策模型 / 降级 | Embedding model / Decision model / Degraded | 小模型、reranker、分类器 |
| 常驻服务 / 管理 API / 主机白名单 | Service (`tacit serve`) / API / Allowed hosts | 守护进程、MCP 服务、CORS 白名单 |
