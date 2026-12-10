<div align="center">
  <img src="docs/images/logo.png" width="88" alt="TacitMemory" />
  <h1>TacitMemory</h1>
  <p>去客户端化的个人 AI Agent 白盒记忆系统，跨客户端与多设备共享。以纯 Markdown 与脱敏 JSONL 保存在两个本地 Git 仓库中，通过轻量 CLI 与托管上下文区块接入任意 Agent，支持 macOS、Windows 与 Linux。</p>
  <p>
    <a href="https://github.com/kearril/tacit-memory/releases"><img src="https://img.shields.io/github/v/release/kearril/tacit-memory?include_prereleases&label=version&color=4C566A" alt="Version" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache--2.0-5E81AC" alt="License" /></a>
    <img src="https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white" alt=".NET 11" />
    <img src="https://img.shields.io/badge/Bun-Web_UI-14151a?logo=bun&logoColor=fbf0df" alt="Bun" />
    <img src="https://img.shields.io/badge/CLI-Git%20Backed-2E3440" alt="CLI + Git" />
    <img src="https://img.shields.io/badge/platform-macOS%20%7C%20Windows%20%7C%20Linux-434C5E" alt="Platforms" />
  </p>
  <p>
    <a href="README.md">English</a> · <strong>简体中文</strong>
  </p>
</div>

![TacitMemory 今天](docs/images/today.png)

> **从 v1 升级？** v2 为架构级大版本（纯 CLI + 托管区块、双 Git 仓库、双辅助模型，移除 MCP 与内置 Skill）。请按 [`docs/migration-v2.md`](docs/migration-v2.md) 完成一次性迁移。

## 为什么做 TacitMemory

**记忆属于用户本身，不应绑定在单一厂商或客户端中。**

同时使用多个 AI 编程助手并在多台设备间切换时，厂商云端或客户端私有记忆会把你的协作规则、过往决策与长期主线锁在孤岛里。TacitMemory 为所有 Agent 提供同一套本地、白盒、可迁移的个人记忆层：

- **白盒双 Git 仓库**：长期提炼记忆以纯 Markdown 保存在 `memory/`，自动采集并脱敏的原始对话以 JSONL 保存在 `raw/`；每次写入均为原子 Git 提交，本地 SQLite FTS5 + 向量索引（`cache/index.db`）仅为可随时删除重建的派生缓存。
- **纯 CLI + 托管区块，零协议粘合成本**：服务按机器名与客户端名过滤规则，将精炼的 `<!-- tacit:begin ... -->` 托管区块写入各客户端全局上下文文件（区块外内容原样保留）。Agent 按需执行 `tacit` CLI 检索与写入，不再占用 MCP 工具 schema 上下文，也无需维护客户端 Skill 符号链接。
- **主会话决策、服务端护栏**：不运行后台生成式 LLM 擅自改写旧记忆。由持有完整上下文的主会话决定写什么、更新还是替代旧页；服务端只负责凭据硬拦截、1 步查重守门、原子提交、索引与后台多机同步。
- **双层混合检索 + 单次 17 选 1 决策门控**：在细节页（含 `supersedes` 与 `[[slug]]` 演进图扩展）与原始对话两层分别做全文 BM25 + SIMD 向量融合，将至多 16 个完整切块原文与 `none` 选项一次性交给概率型决策模型精排与弃答，无需额外维护 Reranker。
- **多客户端原始会话自动采集**：后台静默采集 Claude Code、Oh My Pi（`omp`）与 Antigravity（`agy`）主会话，提取原生标题、单行工具意图摘要与脱敏对话，自动跳过子代理日志、thinking 过程、工具输出与短探活会话。
- **纸面书桌 Web 界面**：在日光尺上回看今日对话与记录、一键拍板待确认规则、浏览画像/主线/细节页/原始对话与双层检索结果，并在浏览器直接配置模型与客户端；底层采用手绘纸面设计，附带可调强度的原生 WebGL2 纸面质感引擎。

## 安装

运行时仅需本机 `PATH` 中有 **`git`**。所有预编译发行包均为**自包含二进制，无需预装 .NET 11 运行时或 Bun**，覆盖 `osx-arm64`、`win-x64`、`linux-x64` 与 `linux-arm64`。

### 方式一：由 AI Agent 自动安装与配置

如果本机已有可运行终端命令的 AI Agent，将下方提示词发给它即可：

```text
请阅读 https://github.com/kearril/tacit-memory 的文档，在当前机器上安装并初始化 TacitMemory，配置 `tacit serve` 后台常驻运行，并协助我完成客户端接入、两个辅助模型以及可选的多机 Git 同步配置。涉及模型端点或远端仓库地址时，先向我确认再执行。
```

### 方式二：包管理器或手动安装

**Homebrew（macOS Apple Silicon / Linux x64 / Linux ARM64）**

```bash
brew install kearril/tap/tacit
# 升级（升级前请先停止 tacit serve）
brew upgrade kearril/tap/tacit
```

**Scoop（Windows x64）**

```powershell
scoop bucket add kearril https://github.com/kearril/scoop-bucket
scoop install tacit
# 升级（升级前请先停止 tacit serve）
scoop update tacit
```

<details>
<summary>手动下载预编译包 / 从源码构建</summary>

**手动下载**：从 [GitHub Releases](https://github.com/kearril/tacit-memory/releases) 下载对应平台发行包，校验 `.sha256`（另可用 `gh attestation verify <发行包> --repo kearril/tacit-memory` 验证构建来源），解压至空目录并加入 `PATH`：

```bash
mkdir -p <安装目录> && tar -xzf tacit-<版本>-osx-arm64.tar.gz -C <安装目录>
ln -s <安装目录>/tacit ~/.local/bin/tacit
```

**从源码构建**（需要 .NET 11 SDK 与 Bun）：

```bash
dotnet publish src/TacitMemory.Cli -c Release -o <安装目录>
```

构建自包含裁剪包或跳过 Web 构建的方式见 [`docs/operations.md`](docs/operations.md)。

</details>

## 快速开始

1. **初始化双仓库与配置**

   ```bash
   tacit init
   # 在其他设备接入已有双仓：
   # tacit init --memory-remote <memory仓库地址> --raw-remote <raw仓库地址>
   ```

   在 `~/.tacit` 下创建 `config.yaml`、`memory/` 与 `raw/`。

2. **启动本地常驻服务**

   ```bash
   tacit serve
   ```

   启动后访问 `http://127.0.0.1:18888/` 进入 Web 界面（同局域网或 Tailscale 等私网内的其他设备也可直接访问，无登录密码、按来源地址严格仅放行私网）。

3. **在网页设置页完成模型与客户端配置**

   进入 **「设置」**（`/ui/settings`）：
   - 填写 **嵌入模型** 与 **决策模型**，可直接点「测试连接」验证连通性；
   - 从内置预设（Claude Code、Codex、OpenCode、Pi、Oh My Pi、Antigravity、DeepSeek Harness、Hermes）或自定义路径添加客户端；
   - 点击 **重启** 生效，托管区块与后台会话采集随即就绪。

<details>
<summary>常用 CLI 命令与多机同步</summary>

Agent 随时可通过 `tacit guide` 获取完整写入指南，或 `tacit <命令> --help` 查看完整选项：

```bash
tacit search "缓存 TTL 抖动"                 # 双层混合检索（细节页 + 原始对话）
tacit page new <slug> --type decision ...    # 新建细节页（触发 1 步查重守门员）
tacit ws show <name>                         # 读取活跃主线完整交接记录
tacit rules show <domain> --client claude    # 按需拉取领域规则
tacit raw list --limit 10                    # 按最后活跃时间查看近期原始对话
tacit raw scan --force && tacit sync         # 切机前强制采集活跃会话并同步双仓
tacit review list                            # 查看待审批候选规则
tacit status                                 # 集中检查版本、双仓同步、模型与客户端状态
```

**多机 Git 同步**：为 `memory/` 与 `raw/` 各自配置一个空私有 Git 远端（自建 `git init --bare` 或托管平台空私有仓）。服务默认每 5 分钟拉取一次，遇并发写入冲突时自动在远端之上重放未推送的服务提交（旧提交留存在 `refs/tacit/replayed`），仅当手改冲突时安全暂停等待原生 `git` 处理。详见 [`docs/operations.md`](docs/operations.md)。

</details>

## 工作原理

### 四层记忆结构

| 层级 | 存储位置 | 内容 | 进入上下文方式 |
| :--- | :--- | :--- | :--- |
| **画像（Persona）** | `memory/persona.md` 与 `candidates.md` | 行为规则（`Must`、`Defaults`、`About me`、`Capabilities`）与按场景触发的 `Domain` 块，支持 `{machine,client\|client}` 过滤 | 过滤后的全局规则与领域触发器常驻托管区块；领域正文按需 `tacit rules show` |
| **主线（Workstreams）** | `memory/workstreams/<slug>.md` | 持续推进事项（`Background`、`Conventions`、`State`、最近 10 条 `Log`）与 `active \| paused \| done` 状态 | 活跃主线的一行摘要常驻托管区块；进入主线时 `tacit ws show` 读取全文 |
| **细节页（Pages）** | `memory/pages/<slug>.md` | 扁平存放的决策（`decision`）、教训（`lesson`）与参考（`reference`），含 `[[slug]]` 互链、`supersedes` 演进链与 `## Sources` | 按需经 `tacit search` 检索，优先于原始对话返回 |
| **原始对话（Transcripts）** | `raw/<machine>/<client>/<YYYY-MM>/<session>.jsonl` | 带原生标题与单行工具摘要的脱敏主会话归档 | 不注入上下文；作为兜底检索层，返回精确行号引用 `raw:<id>#L<from>-<to>` |

### 系统流转

```mermaid
flowchart LR
    Session[Agent 会话] <-->|托管区块| Context[客户端上下文文件]
    Session -->|tacit 检索 / 写入 CLI| Service[TacitMemory 服务]
    Service -->|凭据硬检 +<br>1 步查重守门| Memory[(memory/<br>Markdown + Git)]
    Clients[客户端会话日志] -->|后台采集<br>+ 自动脱敏| Raw[(raw/<br>JSONL + Git)]
    Memory & Raw -->|增量同步| Index[(cache/index.db<br>SQLite FTS5 + SIMD)]
    Index -->|Top-8 + Top-8<br>+ 17 选 1 决策| Service
    Service <-->|私网 HTTP| Web[纸面书桌 Web 界面]
```

## 辅助模型

TacitMemory 只需 **两个轻量级 HTTP 模型**（不再需要 Reranker）。模型留空时服务仍可启动以便前往网页填写；配齐后开放检索与写入，运行时若模型临时不可用，检索自动降级为纯全文或未精排结果。

| 模型 | 职责 | 支持协议 |
| :--- | :--- | :--- |
| **嵌入模型（Embedding）** | 为细节页与原始对话生成向量，用于语义召回与查重近邻筛选 | **OpenAI Embeddings**（兼容 OpenAI、Ollama、`llama.cpp`、vLLM、Cloudflare Workers AI 等） |
| **决策模型（Decision）** | 单次多选概率打分：负责检索精排与弃答（`17 选 1`，默认 `abstainThreshold = 0.85`）以及写入查重守门（`6 选 1`，`0.50`），不生成自由文本 | **System One** 协议（如 TypeSafe `jev-latest`）；内置 `provider: cloudflare` 适配 Cloudflare Workers AI |

<details>
<summary>常见模型组合参考</summary>

任意兼容的本地推理服务或云端 API 均可接入，以下为两套常见组合：

- **零本地部署（Cloudflare Workers AI）**：
  - 嵌入模型：Cloudflare OpenAI 兼容端点（`https://api.cloudflare.com/client/v4/accounts/<ACCOUNT_ID>/ai/v1/embeddings`），模型 `@cf/baai/bge-m3`。
  - 决策模型：`provider: cloudflare`，模型 `@cf/cloudflare/clef` 或 `@cf/cloudflare/clef-flash`。
- **本地嵌入 + 云端决策**：
  - 嵌入模型：本地 `llama.cpp` / Ollama / vLLM 运行 `Qwen3-Embedding-0.6B`（`/v1/embeddings`），索引文本不出本机。
  - 决策模型：云端 TypeSafe `jev-latest`（默认 System One 协议）。

密钥可存入 `config.yaml`（设置接口永不回显明文），也可通过环境变量 `TACIT_EMBEDDING_API_KEY`、`TACIT_DECISION_API_KEY` 提供。默认阈值基于 `jev-latest` 标定，换用其他决策模型时请参阅 [`docs/configuration.md`](docs/configuration.md) 核对 `retrieval.abstainThreshold`。

</details>

## 安全边界

TacitMemory 面向个人本机与受信任私网（局域网 / Tailscale）使用：

- 监听 `0.0.0.0:<port>`、无登录密码，按直连套接字来源地址**仅放行回环与私网地址**（`127/8`、`10/8`、`172.16/12`、`192.168/16`、`100.64/10`、`fc00::/7`、`fe80::/10`），不信任 `X-Forwarded-For`（请勿置于反向代理或公网负载均衡之后）。
- 强制校验 `Origin` 同源、`Host` 防 DNS 重绑定（回环、直连 IP、本机名/`.local`/`.ts.net` 或 `server.allowedHosts`）以及写请求 `Content-Type: application/json`。
- 写入 `memory/` 前硬拦截疑似明文密钥，采集 `raw/` 对话落盘前自动脱敏凭据。

## 界面一览

<details open>
<summary>展开查看纸面书桌界面（画像、主线、细节页、原始对话、全库检索、外观引擎）</summary>

| 画像与领域规则 | 主线与交接记录 |
| :---: | :---: |
| ![画像](docs/images/memory-persona.png) | ![主线](docs/images/memory-workstreams.png) |

| 细节页与演进关系 | 原始对话阅读器 |
| :---: | :---: |
| ![细节页](docs/images/memory-pages.png) | ![原始对话](docs/images/memory-raw.png) |

| 双层混合检索 | 纸面质感外观（WebGL2） |
| :---: | :---: |
| ![双层混合检索](docs/images/memory-search.png) | ![纸面质感外观](docs/images/settings-appearance.png) |

</details>

## 性能与基准测试

仓库内置可复现基准套件 `benchmarks/TacitMemory.Benchmarks`，包含本地索引/检索压测（`perf`）与三数据集召回弃答回归（`regress`）。

### 本地索引与检索性能（`perf`）

Apple Silicon macOS，Release 构建，`1024` 维向量（不含外部模型推理耗时）：

| 切块规模 | 冷建同步 | 增量同步 | FTS5 P50 / P95 | Hybrid P50 / P95 | End-to-End P50 / P95 |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 500 | 139.1 ms | 6.8 ms | 0.24 / 0.36 ms | 1.32 / 1.55 ms | 5.12 / 6.57 ms |
| 2,000 | 471.5 ms | 30.1 ms | 0.48 / 1.21 ms | 4.91 / 6.36 ms | 22.88 / 29.35 ms |
| 10,000 | 2,493.9 ms | 135.5 ms | 1.89 / 6.05 ms | 22.64 / 26.94 ms | 133.98 / 202.47 ms |

### 召回与弃答基线（`regress`，默认 `abstainThreshold = 0.85`）

本地 `qwen3-embedding-0.6b` + 云端 `jev-latest` 实测（新增决策调用平均约 240 ms）：

| 数据集 | 样本规模 | Recall@5 | Hit@1 | All@5 | MRR | 正例误拒 | 负例弃答 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: |
| 内置语料（`own`） | 92 题（73 正 / 19 负） | 99.3% | 100.0% | 98.6% | 1.000 | 0.0% | 89.5% |
| LongMemEval-S | 487 题（458 正 / 29 负） | 83.2% | 88.4% | 74.7% | 0.893 | 9.4% | 65.5% |
| LoCoMo | 1,982 题（全正例，含 446 对抗题） | 86.1% | 81.5% | 81.6% | 0.852 | 6.6% | — |

按类别拆解、阈值扫描与复现命令见 [`docs/benchmarks.md`](docs/benchmarks.md)。

## 文档导航

- [`docs/design.md`](docs/design.md) — 四层记忆、1 步守门员、双层检索、Web 界面与安全边界
- [`docs/decisions.md`](docs/decisions.md) — 当前有效的设计决策、权衡依据与未选方案
- [`docs/configuration.md`](docs/configuration.md) — `TACIT_HOME`、环境变量、`config.yaml` 校验与网页设置范围
- [`docs/memory-files.md`](docs/memory-files.md) — `memory/` Markdown 与 `raw/` JSONL 文件格式
- [`docs/operations.md`](docs/operations.md) — 数据布局、双仓 Git 同步、原始会话采集、后台常驻、排障与打包
- [`docs/development.md`](docs/development.md) — 代码地图、测试接缝、新增会话采集格式清单、前端约定与术语速查
- [`docs/benchmarks.md`](docs/benchmarks.md) — 检索召回与索引性能基准指南与基线
- [`docs/migration-v2.md`](docs/migration-v2.md) — v1 记忆库迁至 v2 手动改写手册与 `tacit check` 验收
- [`CHANGELOG.md`](CHANGELOG.md) — 中英双语版本更新日志

## 许可与反馈

采用 [Apache License 2.0](LICENSE) 开源许可发布。发行包中附带的第三方许可声明见包内 `THIRD-PARTY-NOTICES.txt`。欢迎通过 [GitHub Issues](https://github.com/kearril/tacit-memory/issues) 提交问题、建议或使用反馈。
