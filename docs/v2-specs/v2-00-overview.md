# TacitMemory v2 — 总纲、拓扑、配置与依赖契约

> 本系列 spec 覆盖 TacitMemory v2 **后端核心（Core + Host API + CLI）、基准适配与 v1 数据迁移**。Web 前端不在本轮范围内，待后端定型后另立 spec。

## 目录索引

- `v2-00-overview.md`（本文）：目标、非目标、四层术语、目录布局、配置契约、依赖增删、v1 删除清单。
- `v2-01-data-and-transcripts.md`：Persona / Workstreams / Pages 文件格式、Transcripts 采集与脱敏、双私有 Git 仓同步。
- `v2-02-write-and-gatekeeper.md`：写入把关规则、凭据硬检测、`jev` 1 步查重守门员与 Candidates 审阅流。
- `v2-03-retrieval-and-injection.md`：索引切块、Top-8+Top-8 分层配额 + `wikilink`/`supersedes` 扩展、`jev` 17 选 1 精排门控、阶段 4 双回归复核、托管区块注入。
- `v2-04-cli-api-and-migration.md`：现代 Noun-Verb CLI 契约、Host HTTP API 边界、冒烟验证与 v1 数据一次性迁移契约。
- `v2-05-web-baseline.md`：Web 界面重写任务一：删除 v1 界面，按涂鸦手绘日记风格重建三页骨架、文案模块与设计令牌，并恢复 `/ui` 托管。
- `v2-06-web-home.md`：Web 界面重写任务二：首页「今天」，按天展示对话、记下的内容与待确认规则，含热力图、状态卡、审核防错位（412）与交互动效。
- `v2-07-out-of-box.md`：开箱即用（后端）：监听全部地址只服务私网来源、模型可后填、结构化设置接口与客户端预设、进程内重启。
- `v2-08-web-settings.md`：Web 界面重写任务三：设置页（配置 / 运行日志 / 关于），网页配模型与客户端、保存后重启生效，含测试连接、冲突重载、模态对话框、按钮与卡片变种及动效。
- `v2-09-web-memory.md`：Web 界面重写任务四：记忆页（画像 / 主线 / 细节页 / 对话）与顶栏搜索，含 Markdown 与 wikilink 渲染、过期确认、修改历史、按月对话账本与分段阅读器、把握墨水条及动效。

---

## 目标

将 TacitMemory 从 v1（MCP + Skills + Reranker + 月度流水/整理报告 + WebDAV 备份 + 鉴权）重构为轻量、高信噪比、低维护成本的 v2 后端：
1. 解决跨机器（Windows 主力 + 常驻无头服务器）、跨 Shell 能力客户端（Claude Code / omp / Antigravity）开新会话时的三类缺失：如何合作（Persona）、正在做什么（Workstreams）、以前发生过什么（Pages + Transcripts）。
2. 以纯文本 Markdown / JSONL + 私有 Git 仓库作为唯一真相源，派生索引随时可删重建。
3. 基于阶段 0 基准结论（分支 `bench/v2-retrieval`），删除 Reranker，采用 `Embedding + FTS5 RRF Top-16 -> jev 17 选 1` 单次完成精排与弃答门控。

## 非目标

- **本轮不调整 Web 前端**（`web/` 前端改造延后至后端定型后另立 spec；本轮后端更新 `web/openapi.json` 快照，不要求跑通 `web/` 旧 UI 适配）。
- 不做 MCP 服务端、Skills 生成/链接、`ServerInstructions` 握手下发。
- 不做后台自动记忆抽取器（仅做第 0 层原始会话归档）。
- 不做产品内 `tacit migrate` 命令（v1 数据通过一次性手工改写新分支完成）。
- 不做 WebDAV、本地压缩包备份/恢复、登录鉴权/密码/Cookie、检索追踪调试页、整理报告、`recent/` 月度流水、进程内配置热重载与同步冲突选边向导。
- 不做目录（`cwd`）到 Workstream 的自动映射。
- 不做自定义外部 `prompts/` 文件编辑（所有提示词与 `tacit guide` 文案内置固定）。

---

## 决策

### 1. 四层正式命名与全英文结构词
- 术语与文件结构词**仅保留英文，不做中翻**（正文内容不限语言）：
  - **Transcripts**（第 0 层，原始记录，目录 `raw/`）：原料，从不注入，只能检索或按 `Sources` 回溯。
  - **Persona**（画像，文件 `persona.md` + `candidates.md`）：协作行为约定与能力声明。
  - **Workstreams**（主线，目录 `workstreams/<slug>.md`）：有目标、有下一步、会结束的工作交接单。
  - **Pages**（精选页，目录 `pages/<slug>.md`）：平铺存放的决策、教训与参考事实。
- CLI 输出、日志、错误消息及内置提示词统一使用简洁英文；取消 `config.yaml` 中的 `language` 字段与 Core/Host 双语消息表。

### 2. `~/.tacit/` 目录布局与双私有 Git 仓库
```text
~/.tacit/
├── config.yaml                  # 本机配置（不进 Git；密钥走环境变量）
├── logs/                        # 按天服务日志（YYYY-MM-DD.log）
├── state/                       # 本机运行态（同步状态、采集水位线等，不进 Git）
├── cache/
│   └── index.db                 # 本机派生索引（覆盖 Pages + Transcripts，随时可删重建）
├── memory/                      # 私有 Git 仓 #1（默认路径，可配）
│   ├── persona.md
│   ├── candidates.md
│   ├── workstreams/<slug>.md
│   └── pages/<slug>.md
└── raw/                         # 私有 Git 仓 #2（默认路径，可配）
    └── <machine>/<client>/<YYYY-MM>/<session>.jsonl
```
- 两台机器均为完整独立常驻节点，都能读写与同步。
- **换行与编码**：`tacit init` 为两个仓库都写入 `.gitattributes`（`* text=auto eol=lf`，`memory/` 另含 `/candidates.md merge=union`）；服务调用 `git` 时统一附加 `-c core.autocrlf=false`（沿用 v1 `GitCli`）；所有仓库文件以 UTF-8 无 BOM、LF 换行写出。避免 Windows 上 CRLF 转换破坏内容哈希幂等或产生整文件 diff。
- 派生索引库放本机非仓库目录 `~/.tacit/cache/index.db`，绝不进入两个 Git 仓库。

### 3. `config.yaml` 契约与模型必填
- `server`：`port`（默认 `18888`，始终监听 `127.0.0.1`）、可选 `host`（单个额外监听 IP，如 Tailscale 网卡 IP；无鉴权，启动日志记录一行提示）、可选 `allowedHosts`（允许非本机请求使用的自定义主机名白名单，如 Tailscale MagicDNS 主机名；留空时仅允许监听 IP）。
- `machine`：`name`（小写字母/数字/连字符，≤ 32 字符；缺省由主机名规整）、可选单行 `description`。
- `memory`：`path`（默认 `~/.tacit/memory`）。
- `raw`：`path`（默认 `~/.tacit/raw`）、`scanMinutes`（默认 `60`，`0` 关闭定时采集）、`idleMinutes`（默认 `5`，活跃会话静默窗口）。
- `sync`：`pullMinutes`（默认 `30`，`0` 关闭定时拉取；双仓共用单一拉取周期）。
- **远端唯一来源是各仓库自身的 Git `origin`**，`config.yaml` 不设 `remote` 键（避免两处来源不一致）；仓库无 `origin` 时只做本地提交，不报错。远端由 `tacit init --memory-remote/--raw-remote` 设置，或用户自行 `git clone`。
- `clients`：列表直接写在 `config.yaml`（取消单独的 `bindings.json`），每项含：
  - `name`（必填，小写字母/数字/连字符，用于 `{client}` 过滤与原始仓分端）；
  - `contextFile`（必填，全局上下文文件路径；**多个客户端不得指向同一文件**，重复时配置校验报错，避免按不同客户端过滤的区块互相覆盖）；
  - `sessionsDir`（可选，原始会话目录；留空则只注入不采集）；
  - `format`（可选，`claude | omp | antigravity`；当 `sessionsDir` 非空且 `name` 不是上述标准名或 `agy` 别名时必填，否则配置校验报错）。
- `models`：**`embedding` 与 `decision`（`jev`）均为必填配置**，缺少任一项时服务启动与配置校验直接失败；**删除 `reranker`**。密钥支持环境变量 `TACIT_EMBEDDING_API_KEY`、`TACIT_DECISION_API_KEY`（非空时优先于配置明文）。
- `retrieval`（可选，仅暴露需微调的 2 项）：`topK`（默认 `5`）、`abstainThreshold`（默认 `0.80`，经阶段 4 真实模型回归验证帕累托优于 `0.75`）。`candidates=30`、`choicePool=16`、`minItemProb=0.01` 及守门员阈值（经真实 `jev` 标定固化为 `0.50`）均内置固定，不暴露为配置键。
- 严格拒绝未知键（报错并指出键路径）。**不维护“已删除 v1 键”专用清单**：v1 遗留键（如 `backup`、`models.reranker`、`sync.remote`）作为未知键被同一规则拦下；v1 数据迁移只做一次，不为旧配置保留兼容代码。
- **配置生效方式**：不做进程内热重载；通过 `PUT /api/config` 或手改 `config.yaml` 后，一律重启 `tacit serve` 生效。

### 4. NuGet 依赖增删清单
- **删除**：
  - `ModelContextProtocol.AspNetCore`（`TacitMemory.Host`）——随 MCP 服务端移除。
- **保留**：
  - `TacitMemory.Core`：`Microsoft.Data.Sqlite`、`Dapper`、`SimpleExec`、`YamlDotNet`。
  - `TacitMemory.Host`：`Microsoft.AspNetCore.OpenApi`。
  - `TacitMemory.Cli`：`ConsoleAppFramework`、`Spectre.Console`（暂留依赖，本轮后端 CLI 暂不使用、保持简洁纯文本输出，留待后续决定用法）、`Serilog`、`Serilog.Extensions.Logging`、`Serilog.Sinks.File`。
  - 测试与构建：`MinVer`、`Microsoft.NET.Test.Sdk`、`xunit`、`xunit.runner.visualstudio`。
- **新增**：**无（0 个新增第三方包）**。JSONL 解析、正则打码、SHA-256 幂等哈希、SIMD 余弦相似度与 HTTP 客户端全部基于 .NET 11 内置能力自写；Git 同步继续调用系统 `git` CLI（不引入 `LibGit2Sharp`）。

### 5. 相对 v1 的后端删除与同步清理清单
- Reranker 模型、配置与阈值门控；
- MCP 服务端（`/mcp` 端点、工具目录、资源、`ServerInstructions`）；
- 三个内置 Skills 与按绑定写 Skill 链接；
- `prompts/` 外部自定义目录、校验器与热加载；
- `recent/` 月度流水、周/月汇总、`work` 页面类型、`related` 页头字段、`aliases` 页头字段、`## Overturned` 特殊小节解析；
- `ShortCode`（6 位十六进制短码）；
- 整理报告、`tacit-consolidate` 流程、`JudgmentPool` 与整理提醒；
- WebDAV 与本地自动/手动备份、恢复预览与安装子系统；
- 登录鉴权、密码、Cookie 会话、`access.json` 与 `ClientRecords`；
- 面向 Web 的检索追踪契约（`RecallTrace`）、进程内配置热重载与回滚引擎、同步冲突选边向导、模型 30 秒冷却状态机；
- `bindings.json` 与 Core/Host 双语消息本地化表；
- `TacitMemory.Benchmarks` 与 `TacitMemory.Benchmarks.Tests` 同步适配 v2 公开接口（保留 `perf` 与 v2 检索评测能力），保证整个 `TacitMemory.slnx` 编译与测试通过。
- **保留的 v1 小模块**：`/api/update-check` 版本更新检查保留。

### 6. 开发分支与文档同步
- 从 `main` 切出长期开发分支 `v2`（已含 `bench/v2-retrieval` 的阶段 0 基准提交），`main` 在 v2 验证通过前保持 v1 稳定。
- 公开仓库（`docs/`、`README*`、`AGENTS.md`、源码注释与测试夹具）严禁出现个人主机名、内网地址或私人路径；v2 合并 `main` 前统一更新脱敏后的正式 `docs/` 与 `AGENTS.md`。

---

## 验收标准

1. `rg "ModelContextProtocol" src/ tests/` -> 无任何命中，`dotnet test TacitMemory.slnx` 全部通过（含适配后的 `TacitMemory.Benchmarks.Tests`）。
2. 缺少 `models.embedding` 或 `models.decision` 时运行 `tacit serve` -> 退出码为 `1`，stderr 明确指出缺失的必填模型，服务不启动。
3. `config.yaml` 中两个客户端配置相同 `contextFile` -> 配置校验报错（退出码 `1`）；出现任意未知键（含 v1 遗留键如 `backup`、`models.reranker`）-> 配置加载报错（退出码 `1`）并指出键路径，不静默忽略；`rg` 检查配置加载代码中不存在 v1 键名的专用清单。
4. 同时配置 `config.yaml` 明文 `apiKey` 与环境变量 `TACIT_EMBEDDING_API_KEY` / `TACIT_DECISION_API_KEY` -> 环境变量非空时优先于明文生效，且日志与 `tacit status` 不输出任何明文密钥。
5. 运行 `tacit init` -> 在目标 `TACIT_HOME` 下生成 `config.yaml`、`memory/`（若尚无 `.git` 则初始化）、`raw/`（若尚无 `.git` 则初始化）、`cache/`、`state/`、`logs/`，不生成 `prompts/`、`skills/`、`backups/`、`bindings.json` 或 `memory/recent/`。
6. 删除 `~/.tacit/cache/index.db` 后重启服务或执行 `tacit reindex` -> 自动从 `memory/` 与 `raw/` 完整重建索引；使用确定性 stub 模型时，重建前后的切块集合、FTS5/向量初筛结果与 Top-16 候选池完全一致。
7. 开发与测试全程不触碰真实 `~/.tacit` 与 `18888` 端口（全部使用隔离临时目录与独立端口）。

## 停止条件

- 若某项配置默认值在实测中与模型协议/行为偏差显著，停下汇报后再调整。
- 若发现 `build/package.sh` 或 CI 流程因 `web/` 暂缓而需要调整发布管线，先向用户确认处理方案。
