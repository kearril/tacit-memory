# TacitMemory 设计

本文档说明 TacitMemory **做什么**：四层记忆结构、写入与查重守门、双层检索与门控、托管区块注入以及安全边界。架构取舍见 [`decisions.md`](decisions.md)，配置、文件格式与运维细节见 [`configuration.md`](configuration.md)、[`memory-files.md`](memory-files.md) 与 [`operations.md`](operations.md)。

## 1. 目标与原则

TacitMemory 是跨客户端、跨设备的本地个人记忆系统，面向日常使用多个 AI 编程助手的个人开发者：

- **白盒可读**：长期记忆全部以纯 Markdown 保存在私有 Git 仓库 `memory/`，原始会话归档以规范化 JSONL 保存在独立私有 Git 仓库 `raw/`，派生索引 `cache/index.db` 可随时删除重建。
- **单一通道**：各客户端通过全局上下文文件中的托管区块加载精炼规则与主线索引，按需调用 `tacit` CLI 检索与写入；不再维护 MCP 服务端或客户端 Skill 链接。
- **主会话决策、服务端护栏**：由高智能主会话决定“写什么、更新还是替代旧页”，服务端只承担凭据硬拦截、1 步查重报警、原子提交、索引与同步，绝不静默改写正文或擅自废弃旧页。

### 不做的事

- 不做后台自动记忆抽取器或定时整理报告（避免低智能模型替用户总结或篡改长期记忆）。
- 不做“人格注入”或社交化人设拼装；Persona 仅记录可验证的约束、偏好、背景与工具能力。
- 不做客户端私有协议（MCP / Skill 链接）适配，也不替客户端修改托管区块之外的上下文内容。
- 不提供硬删除既有记忆文件的写入命令，也不在查重命中时静默覆盖或丢弃待写正文。
- 不做按工作目录（`cwd`）自动映射 Workstream，也不在 Web 记忆浏览页提供正文编辑、新建或删除（白盒编辑交给本地编辑器或 CLI）。

## 2. 四层记忆

| 层级 | 存储位置 | 内容与职责 | 加载与检索方式 |
| :--- | :--- | :--- | :--- |
| **Transcripts（原始对话）** | `raw/<machine>/<client>/<YYYY-MM>/<session>.jsonl` | 各客户端主会话的规范化、脱敏纯对话与单行工具摘要（无 thinking / 工具输出 / diff） | 不注入上下文；作为兜底检索层按需检索，返回带行号区间 `raw:<id>#L<from>-<to>` |
| **Persona（画像）** | `memory/persona.md` 与 `memory/candidates.md` | 行为规则（`Must`、`Defaults`、`About me`、`Capabilities`）与按场景触发的 `Domain` 规则 | 按当前机器与客户端过滤后注入托管区块；`Domain` 仅注入触发器，正文按需 `tacit rules show` |
| **Workstreams（主线）** | `memory/workstreams/<slug>.md` | 长期推进项的 `Background`、`Conventions`、`State`、`Log`（允许额外自定义小节） | 活跃主线（`status: active`）的一行摘要注入托管区块；进入主线时 `tacit ws show` 读取全文 |
| **Pages（细节页）** | `memory/pages/<slug>.md` | 扁平存放的决策（`decision`）、教训（`lesson`）与参考（`reference`），含 `[[slug]]` 互链、`supersedes` 演进链与 `## Sources` | 不注入上下文；与 Transcripts 共同参与 `tacit search` 检索，优先于原始对话展示 |

## 3. 写入与 1 步守门员

### 分层写入规则

- **Persona**：`tacit rules add` 默认写入 `candidates.md` 待审阅，仅当用户当场同意时传 `--confirmed` 直写 `persona.md`；待审条目通过 `tacit review approve|reject` 按 1-based 序号批复。修改或删除已有规则直接编辑 `persona.md`，服务通过文件监听自动提交并刷新托管区块。
- **Workstreams**：目标文件不存在时自动生成 4 节模板（`status: active`）；新建主线与修改 `Conventions` 由 `tacit guide` 约定先征得用户同意（服务端不另建审批队列）。`tacit ws set` 替换指定小节，`tacit ws log` 追加交接记录（自动补齐 `YYYY-MM-DD (<machine>): ` 前缀并截断保留最近 **10 条**，旧记录留在 Git 历史），`tacit ws status` 仅改状态。
- **Pages（永不硬删除）**：`page new` 拒绝已存在的 slug；`page update` 默认替换整页或指定小节、传 `--append` 显式追加，标签与来源按并集追加并自动刷新 `verified`；`page corroborate` 仅追加来源并刷新 `verified`；`page supersede` 在单次原子提交中写入新页（记录 `supersedes`）并将旧页标为 `deprecated: true`。具体参数见 `tacit <command> --help`。

### 凭据硬检测

所有写入 `memory/` 的内容在落盘前均经过凭据检测，命中疑似明文密钥、私钥或账密时拒绝写入。`--force` **仅跳过查重守门，绝不跳过凭据检测**；确需记录合法示例被误拦时，须显式传入独立的 `--confirm-no-secret`。

### 1 步查重守门员

- **触发时机**：`tacit page new` 与 `tacit rules add` 触发；`update`、`corroborate`、`supersede` 或带 `--force` 时跳过。
- **候选召回**：
  - Page：在未废弃（`deprecated != true`）的 Pages 中以向量 + FTS5 融合取 Top-5（嵌入模型临时不可用时退回纯 FTS5）。
  - Persona：在同作用域（Global 或同 Domain）的 `persona.md` 与 `candidates.md` 中排除 `{expr}` 适用前缀互不相交的条目后取 Top-5。
- **判定动作**：无候选时直接写入；否则向决策模型发起 **1 次** `choice` 请求（Top-5 候选 + `none`）：
  - `P(none) >= 0.50`（内置标定阈值）：判定为独立新内容，直接写入。
  - `P(none) < 0.50`：拦住本次新建（不落盘、不丢弃任何正文），返回按概率排序的相似旧条目列表，由主会话决定改用 `update`/`corroborate`/`supersede`，或带 `--force` 重试。
  - 决策模型运行时不可用：中止写入并报错提示稍后重试或核对后带 `--force` 写入，不静默盲写。

### 原子维护与手工编辑

每次服务写入均持有仓库同步锁：在线时先拉取远端 → 校验与守门 → UTF-8 无 BOM / LF 写盘 → 单次原子 Git 提交 → 写入本地 `state/journal-memory.json` → 增量同步派生索引、刷新托管区块并触发后台异步推送。

用户手工编辑 `memory/` 时，文件监听在静默 **5 秒**后自动刷新索引与托管区块，并按文件逐个提交为 `manual: <path>`，再触发后台推送；编辑器的临时/交换文件（如 `.swp`、`~`、`.DS_Store`）会被跳过。

## 4. 检索与门控

`tacit search`（`POST /api/search`）支持按 `scope`（`all | pages | raw`）、`tag` 与 `type` 过滤（指定 `tag` 或 `type` 时仅检索 Pages）：

1. **分双层独立召回**：Pages 层与 Transcripts 层各自在本地 `cache/index.db` 上执行 FTS5 全文检索（BM25，经 `IndexText` 对英文与中文双字切分处理）与 SIMD 向量余弦召回，每层取前 `30` 条按 RRF 融合，每个来源保留最高分切块。
2. **图扩展（仅 Pages）**：命中的已废弃页自动沿 `supersedes` 反向链递归找到现行替代页并插在旧页之前（不受 `--tag` / `--type` 过滤阻断）；每个种子页按正文 `[[slug]]` 外链补充最多 2 篇符合过滤条件的相邻页并插在种子页之后，超出 8 席时从尾部截断。
3. **配额合并**：取 **Top-8 Pages + Top-8 Transcripts** 组成至多 `16` 条的候选池；任一层不足 8 条时由另一层补满至 16 条，Pages 排在前面。候选池为空时直接返回 `No relevant memory.`，跳过决策模型调用。
4. **单次 17 选 1 决策门控**：将候选池中最多 16 个**完整切块原文**与 `none` 选项拼成一道 `choice` 多选题发给决策模型（单次尝试超时 15 秒，可短重试）：
   - `P(none) >= retrieval.abstainThreshold`（默认 `0.85`）：整体弃答，返回 `No relevant memory.`。
   - `P(none) < retrieval.abstainThreshold`：保留所有 `P(o_i) >= 0.01` 的候选，按概率降序取最多 `topK`（默认 `5`）条直接输出完整切块原文（含来源标注、废弃替代提示、关联页提示或 `raw:<id>#L<from>-<to>`）；若没有任何候选达到 `0.01`，同样返回 `No relevant memory.`。
5. **可组合运行时降级**：
   - 嵌入模型临时不可用或向量维度不匹配：退回纯 FTS5 召回，附 `Note: full-text only (embedding model unavailable).`。
   - 决策模型临时不可用：按候选池融合顺序返回 Top-`topK`，附 `Note: unranked (decision model unavailable).`。
   - 两者同时不可用时两条提示同时输出，退出码仍为 `0`。

## 5. 上下文托管区块注入

服务按 `config.yaml` 中配置的每个客户端（`name` + `contextFile`）分别渲染受管区块（`<!-- tacit:begin ... -->` 至 `<!-- tacit:end -->`）：

- 区块外用户手写内容字节级保留，仅当区块内容实际变化时写盘；目标文件不存在时自动创建。
- 区块固定包含（全英文结构词与引导文案）：
  1. 本机标识（`Machine: <name>` 与可选单行描述）；
  2. 经当前机器名与客户端名 `{expr}` 过滤后的 `Must` / `Defaults` / `About me` / `Capabilities`（输出时剥离 `{...}` 前缀，空节省略）；
  3. 过滤后仍含有效规则的 `Domain` 触发器列表（命令提示自动带上 `--client <name>`）；
  4. 所有活跃主线（`status: active`）的一行索引；
  5. 精炼的记忆读写原则与高频 CLI 提示（引导写入前查阅 `tacit guide`）。
- 候选条目（`candidates.md`）与原始对话（`raw/`）永不注入托管区块；待审候选数通过 `tacit status`、`tacit review list` 与管理 API 暴露。

## 6. 原始对话采集

- 支持 `claude`（Claude Code）、`omp` 与 `antigravity`（别名 `agy`）三种会话格式。
- 自动跳过子代理日志：Claude Code 的 `subagents/` 目录、`omp` 的 `<session>/` 同名子目录，以及任何不含 `role == "user"` 发言的会话（过滤 Antigravity 无 `USER_INPUT` 的子代理会话）。
- 仅提取用户文本、助手文本、单行工具调用摘要（优先原生意图摘要，脱敏后再截断至 160 字符）及可选首行元信息（标题与缩短的工作目录），清洗客户端系统注入标签，丢弃 thinking、工具输出、图片，以及无助手回复或极短单轮无工具探活会话。
- 按文件修改时间应用 `raw.idleMinutes`（默认 5 分钟）静默窗口避免采到写入中的半成品；会话输出路径的 `<YYYY-MM>` 锚定首条消息时间并记录在 `state/transcripts.json` 中，跨月续聊稳定更新同一文件；内容经 SHA-256 哈希去重保证幂等。

## 7. Web 界面与活动回看

Web 界面定位为白盒浏览器与轻量运维控制台（今天、记忆、设置三页）：

- **只读浏览与有限写操作**：记忆页不提供网页正文编辑、新建或删除，正文修改交给本地编辑器或 CLI；网页仅提供首页待审候选审批、主线状态切换、180 天未核验细节页的「仍然有效」印证（刷新 `verified`），以及设置保存与服务重启。顶栏搜索直接复用与 Agent 相同的 `/api/search` 检索管线。
- **按天活动回看**（`GET /api/activity/days`、`GET /api/activity/{date}`，日期按请求给出的 IANA 时区划分，单次最多 126 天）：
  - **对话**：`raw/` 中当天最后活跃的会话，经轻量头尾读取获得起止时间与显示标题（优先首行 `meta.title`，无则回退首句用户发言截断），跨天或跨月续聊会随最新活跃时间归入当天；缺少有效时间戳或对话的会话不计入。
  - **记下了**：当天带 `Tacit-Op` 尾注的服务提交，即新建、更新或替代页面，改写主线章节、记录或状态，以及直接写入画像的规则；`manual:` 手工编辑、同步提交、互证（`corroborate`）、候选入列和审核提交不算。
  - **待确认**：`candidates.md` 中当前仍在等待的候选，按 `git blame` 得到的加入时间归到那一天；今日接口同时返回往日遗留未确认的候选（`earlierCandidates`）。
- **批准与驳回的防错位**：Web 界面按序号审核时一并提交它看到的候选原文，序号对应的条目已经变了或已不存在就拒绝（412），与其他拒绝（422）区分开，`candidates.md` 和 `persona.md` 都不变；CLI 不带原文，行为不变。

## 8. 访问与安全边界

TacitMemory 面向个人单用户本机或受信任私网（如 Tailscale）使用：

- **监听全部地址、只服务私网来源**：监听 `0.0.0.0:<port>`，无登录密码鉴权；按连接的来源地址放行本机回环、`10/8`、`172.16/12`、`192.168/16`、`100.64/10`（Tailscale）、`fc00::/7` 与 `fe80::/10`，其他来源一律以 403 `ApiSourceRefused` 拒绝并说明原因。判断只看直连的来源地址，不读 `X-Forwarded-For`，因此不要放在反向代理或负载均衡之后：同机反代转发来的请求会被当作本机请求，云负载均衡的回源地址也可能落在 `100.64/10` 而被当作私网。
- **防 CSRF 与 DNS 重绑定**：所有 `/api/*` 请求校验 `Origin` 同源；本机回环请求要求 `Host` 为 `127.0.0.1`、`localhost` 或 `[::1]`；其他设备的请求要求 `Host` 为所连的 IP、本机名（含 `.local` 与 `<tailnet>.ts.net` 形式，不区分大小写）或 `server.allowedHosts` 中的主机名；所有 `POST` / `PUT` 写请求强制 `Content-Type: application/json`。
- **敏感配置隔离**：`GET /api/settings` 从不返回 `apiKey` 明文并附 `Cache-Control: no-store`；密钥只写不读，未提交即保持不变，可显式清除，来自环境变量的密钥不可经网页修改。设置保存与 `POST /api/restart` 对私网来源开放，靠上述 `Origin` / `Host` / JSON 校验防跨站。
- **Web 界面**：服务在 `/ui` 下托管可执行文件旁 `web` 目录中的构建产物，`/` 重定向到 `/ui/`，与 `/api` 遵守同一套 `Origin` / `Host` 校验；只响应 `GET` / `HEAD`，拒绝路径穿越，前端路由回落到 `index.html`（`no-store`），带哈希的 `assets/` 文件长期缓存，缺少构建产物时返回说明如何构建的纯文本 404。
- **路径边界**：`/api/raw/lines`、Pages 与 Workstreams 读取均校验 slug / 相对路径，阻止目录穿越。
