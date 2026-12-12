# TacitMemory 系统设计

本文档描述 TacitMemory 的核心工程架构与子系统不变量：四层数据模型、检索管道、写入与守门事务、双仓 Git 同步重放、原始对话采集、托管区块注入以及安全模型。架构取舍见 [`decisions.md`](decisions.md)，文件格式、配置表与运维操作见 [`memory-files.md`](memory-files.md)、[`configuration.md`](configuration.md) 与 [`operations.md`](operations.md)。

## 1. 架构边界与四层数据模型

TacitMemory 是围绕人本身、跨客户端与跨设备的本地个人记忆系统。所有持久化真相源仅存于两个独立私有 Git 仓库（`memory/` 与 `raw/`），本地 SQLite 索引（`cache/index.db`）与水位线（`state/`）均为可重建派生状态。

| 层级 | 真相源 | 核心不变量 | 进入上下文方式 |
| :--- | :--- | :--- | :--- |
| **Persona** | `memory/persona.md` | 四固定节（`Must` / `Defaults` / `About me` / `Capabilities`）+ 按需 `Domain`；支持 `{machine,client\|client}` 过滤 | 过滤后注入托管区块；`Domain` 仅注触发器，正文按需经 `tacit persona` 读取 |
| **Workstreams** | `memory/workstreams/<slug>.md` | `status` 取 `active \| paused \| done`；`## Log` 滚动保留最近 4 条 | `active` 主线单行摘要注入托管区块；全文按需读取 |
| **Pages** | `memory/pages/<slug>.md` | 扁平目录、永不硬删除；`deprecated: true` 为唯一废弃开关；`[[slug]]` 与 `supersedes` 构图 | 不注入；经检索管道按需召回并优先于 Transcripts |
| **Transcripts** | `raw/<machine>/<client>/<YYYY-MM>/<session>.jsonl` | 仅存脱敏主会话文本与单行工具意图，只追加/原位更新不手改 | 不注入；作为检索兜底层，返回精确行号引用 `raw:<id>#L<from>-<to>` |

**明确不做的事**：不运行后台生成式 LLM 抽取或改写记忆；不做人格注入；不维护 MCP 服务端或客户端 Skill 链接；不做 `cwd` 到 Workstream 的自动映射；不提供硬删除记忆文件的写入命令；Web 记忆页保持只读（正文编辑交给本地编辑器或 CLI）。

## 2. 检索管道（Two-Layer Hybrid Retrieval）

检索请求（`POST /api/search` / `tacit search`）在本地单进程内完成双层召回与图扩展，再交由概率型决策模型一次性精排与弃答：

```mermaid
flowchart LR
    Q["Query + scope/tag/type"] --> Emb["Embedding"]
    Q --> FTS["SQLite FTS5 (BM25)"]
    Emb --> Vec["SIMD Cosine Scan"]
    FTS & Vec --> RRF_P["Pages RRF Top-30<br>(Best chunk / source)"]
    FTS & Vec --> RRF_R["Transcripts RRF Top-30<br>(Best chunk / source)"]
    RRF_P --> Graph["Pages 图扩展<br>supersedes 置前 · [[slug]] 后置"]
    Graph --> Pool["配额合并池 ≤ 16<br>Top-8 Pages + Top-8 Transcripts"]
    RRF_R --> Pool
    Pool --> Gate["单次 17 选 1 决策门控<br>(≤16 完整切块 + none)"]
    Gate --> Out["P(none) < 0.85 且 P ≥ 0.01<br>按概率取 Top-K 原文"]
```

1. **切块与索引（`SearchIndex` / `Chunker`）**：
   - Pages 总长 `≤ 2000` 字符保持单块不拆，超长按二级小节与段落切分；
   - Transcripts 跳过首行 `meta`，按对话轮次窗口切至 `~1200–1500` 字符并记录原 JSONL 起止行号，同时将 `meta.title` 与项目名并入索引文本；
   - 索引库显式禁用连接池（`Pooling=False`），启动时执行 `PRAGMA quick_check`，损坏自动删库重建。
2. **双层独立召回与 RRF 融合**：Pages 与 Transcripts 各自执行 FTS5（经 `IndexText` 对英文与中文双字切分）与零拷贝 SIMD 余弦扫描，各自取前 `30` 条按 RRF 融合，每个来源保留最高分切块；指定 `tag` 或 `type` 时仅检索 Pages。
3. **Pages 演进图扩展**：命中的 `deprecated` 页沿 `supersedes` 反向链递归定位现行替代页并插在旧页**之前**（不受 `--tag`/`--type` 阻断）；每个种子页沿正文 `[[slug]]` 外链补充至多 2 篇符合过滤条件的邻页插在种子页**之后**，超出 8 席从尾部截断。
4. **互补配额合并**：取 **Top-8 Pages + Top-8 Transcripts** 组成至多 `16` 条候选池（任一层不足 8 条由另一层补齐，Pages 居前）；候选池为空时直接返回 `No relevant memory.`，跳过模型调用。
5. **单次 17 选 1 决策门控**：将候选池完整切块原文与 `none` 拼成一次 `choice` 请求（单次尝试超时 15 秒，429/5xx/网络错误短重试）：
   - `P(none) >= retrieval.abstainThreshold`（默认 `0.85`）：整体弃答；
   - 否则保留所有 `P(o_i) >= 0.01` 的候选，按概率降序取最多 `topK`（默认 `5`）条输出原文；若全部低于 `0.01` 同样返回空。
6. **正交运行时降级**：嵌入模型不可用或向量维度不匹配时退回纯 FTS5；决策模型不可用时按融合顺序返回未精排结果；两者可独立或叠加降级并附带说明，退出码仍为 `0`。

## 3. 写入与守门事务管道（Write & Gatekeeper）

所有面向 `memory/` 的服务写入均在每仓串行锁内按固定事务阶段执行，保证落盘原子性与零静默丢失：

```mermaid
flowchart LR
    Req["写入请求"] --> Lock["持仓串行锁 + 在线预拉取"]
    Lock --> Cred["凭据硬检测<br>(--force 不可跳过)"]
    Cred --> Gate["1 步查重守门<br>Top-5 + none (0.50)"]
    Gate -->|拦截| Return["拒绝落盘<br>返回相似条目交回主会话"]
    Gate -->|放行| Commit["UTF-8/LF 原子写盘<br>+ 单次 Git 提交 (Tacit-Op)"]
    Commit --> Side["写 WriteJournal · 增量索引<br>刷新托管区块 · 异步推送"]
```

1. **凭据硬检测（`CredentialCheck`）**：正则拦截疑似明文密钥、私钥与账密。`--force` 仅跳过查重守门，绝不跳过凭据检测；确认误报须显式传 `--confirm-no-secret`。
2. **1 步查重守门员（`Gatekeeper`）**：仅 `page new` 触发（`update` / `corroborate` / `supersede` 或 `--force` 跳过）：
   - Page 在未废弃页中以向量 + FTS5 取 Top-5；无候选直接放行；
   - 否则发起 1 次 Top-5 + `none` 决策：`P(none) >= 0.50` 放行；`< 0.50` 拒绝落盘并返回相似条目列表，由主会话决定改用 `update` / `corroborate` / `supersede` 或 `--force`；决策模型运行时不可用时中止写入，不盲写。
3. **原子落盘与语义不变量**：所有服务写入均以 UTF-8 无 BOM / LF 原子替换写盘并在单次提交落库（含 `supersede` 同时更新新页与标记旧页 `deprecated: true`，以及 `ws new` / `ws update` 单次提交多字段更新）；`persona.md` 不再经服务端队列或 CLI 写入，而是在用户要求或同意后由 Agent 直接用原生文件工具编辑（`memory/` 根目录路径与格式由 `tacit guide` 离线给出），随后运行 `tacit check` 校验；新建主线由 `tacit guide` 约定先征得用户同意，低频精修主线或编辑自定义小节亦可直接编辑 `workstreams/<slug>.md`，服务端不另建审批队列。
4. **手工编辑闭环**：文件监听忽略编辑器临时/交换文件，在 `memory/` 静默 **5 秒**后按文件逐个提交为 `manual: <path>`，刷新索引、托管区块并触发异步推送。

## 4. 双仓 Git 同步与冲突重放机制（Dual-Repo Sync & Replay）

`memory/` 与 `raw/` 各自独立维护串行同步锁，外部调用系统 `git` CLI（强制 `-c core.autocrlf=false`、`-c core.quotepath=off`、`BatchMode=yes` 与超时保护），仓库远端唯一来源是各自的 Git `origin`：

- **离线容错与 `WriteJournal`**：远端不可达时标为 `offline`，服务照常本地提交（先提交挂起手改，再提交本次写入），所有服务提交附带 `Tacit-Op` trailer 并记入本地 `state/journal-memory.json`（无 `origin` 的纯本地仓自动清空 journal）。
- **冲突自动重放**：拉取 rebase 发生冲突时，若可先干净重放手改提交，服务将远端作为新基线，从 `WriteJournal` 顺序重放未推送的服务写入（重放时**跳过决策模型查重，但仍执行凭据检测**），并将被替换的旧提交保存在 `refs/tacit/replayed` 防意外丢失；基于 `Tacit-Op` trailer 识别已提交记录，原生 `git pull --rebase` 不会触发重复重放。
- **手改冲突暂停**：当手改提交本身与远端冲突，或仓库存在 `.git/index.lock`、未完成 rebase/merge、游离 HEAD 时，暂停该仓自动同步并写入 `state/sync-<repo>-paused.txt`，等待人工用原生 `git` 解完后跑 `tacit sync` 恢复。

## 5. 原始对话采集管道（Transcript Capture Pipeline）

后台服务按 `raw.scanMinutes` 定时触发采集（`tacit raw scan` 可即时触发，`--force` 单次跳过静默窗口）：

1. **格式注册表分发（`ITranscriptFormat`）**：内置 `claude`、`omp`、`antigravity`（别名 `agy`）三种格式实现，按格式规则发现主会话文件并排除子代理目录（如 Claude `subagents/`、OMP 同名子目录、无 `role == "user"` 的会话）。
2. **提取、噪音清洗与双哨兵**：仅提取 `user` / `assistant` 文本、单行 `tool` 意图摘要（优先客户端原生 `intent` / `description` / `toolSummary` + 短路径）与可选首行 `meta`（标题与 `~` 缩短的 `cwd`）；清洗 `user` 侧系统注入标签并丢弃 thinking、工具输出与图片；对损坏行、孤立代理字符或无法识别事件按行跳过并记 warning（带消息结构与零提取双哨兵防止格式漂移静默丢数据）。
3. **质量过滤与静默窗口**：按文件 `mtime` 过滤处于 `raw.idleMinutes`（默认 5 分钟）活跃窗口内的写入中会话；丢弃无助手回复残局与极短无工具单轮探活。
4. **先脱敏后截断**：对 PEM 私钥、Authorization 头、URL 账密、JWT、常见 API Key 前缀及敏感键值替换为 `[REDACTED]`，之后再将工具摘要与标题截断至 `160` 字符。
5. **双时间口径与幂等水位线**：归档路径 `<YYYY-MM>` 锚定首条已提取消息时间并持久化在 `state/transcripts.json`（跨月续聊原位更新），同时以 SHA-256 哈希去重保证幂等；列表排序、活跃月过滤与首页按天归属统一按文件最后一条真实记录的时间戳，经 `TranscriptFiles` O(1) 头尾读取完成。

## 6. 上下文托管区块注入（Managed Block Injection）

服务按 `config.yaml` 中每个客户端（`name` + `contextFile`，禁止多个客户端共用同一文件）独立渲染 `<!-- tacit:begin ... -->` 至 `<!-- tacit:end -->` 区块：

- 区块外手写内容字节级保留，仅当渲染输出变化时写盘，目标文件不存在时自动创建。
- 渲染内容统一使用英文结构词，依次包含：本机标识、经当前机器名与客户端名 `{expr}` 过滤并剥离前缀后的 Persona 四节、过滤后非空的 `Domain` 触发器列表（命令提示为 `tacit persona <domain> --client <name>`）、所有 `active` 主线单行索引，以及精炼读写与协作引导（不在托管区块输出本地路径，写前由 `tacit guide` 提供本机 `memory/` 根目录实际路径与格式规范）。
- `raw/` 永不注入托管区块。

## 7. 安全模型与网络边界（Security Model）

TacitMemory 面向单用户本机或受信任私网（局域网 / Tailscale），不设登录密码鉴权：

- **直连私网白名单**：监听 `0.0.0.0:<port>`，严格基于直连套接字对端 IP 放行回环、`10/8`、`172.16/12`、`192.168/16`、`100.64/10`、`fc00::/7`、`fe80::/10`，其余一律返回 `403 ApiSourceRefused`。不读取 `X-Forwarded-For`，禁止置于反向代理或公网负载均衡之后。
- **CSRF、DNS 重绑定与路径边界**：所有 `/api/*` 与 `/ui/*` 请求校验 `Origin` 同源与 `Host`（回环地址、直连 IP、本机名含 `.local` / `.ts.net` 或 `server.allowedHosts`）；所有 `POST` / `PUT` 强制 `Content-Type: application/json`；所有 slug 与相对路径读取拒绝目录穿越。
- **密钥与配置隔离**：`GET /api/settings` 永不回显 `apiKey` 明文（附 `Cache-Control: no-store`），环境变量密钥不可经网页修改；模型未配置时允许启动以便前往设置页填写，期间读写与检索统一返回 `503 ModelsNotConfigured`。
- **Web 界面边界**：托管于 `/ui`（仅响应 `GET`/`HEAD`），定位为只读白盒浏览器与轻量控制台——仅提供主线切状态、180 天未核验细节页「仍然有效」印证、设置保存与进程内重启；顶栏搜索直接复用 `/api/search`。
