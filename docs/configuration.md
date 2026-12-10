# TacitMemory 配置参考

本文档说明 `TACIT_HOME`、环境变量与 `config.yaml` 的全部配置项及校验规则。配置变更在重启后生效：可在网页设置页点「重启」（`POST /api/restart`，在同一进程内按磁盘上的配置重新启动），也可手动重启 `tacit serve`。

## 1. `TACIT_HOME` 与环境变量

配置与数据根目录默认为 `~/.tacit`，可通过 `TACIT_HOME` 环境变量覆盖。所有环境变量均在进程启动时读取。

| 用途 | 环境变量 |
| :--- | :--- |
| 指定数据与配置根目录 | `TACIT_HOME` |
| 提供模型密钥（非空时优先于 `config.yaml` 明文） | `TACIT_EMBEDDING_API_KEY`、`TACIT_DECISION_API_KEY` |

## 2. `config.yaml` 结构与校验

`tacit init` 生成的配置不带注释，只写与默认值不同的项（全新安装时为空文件）；网页设置页保存时同样整份重写，改回默认值的项会从文件中删除，手写的注释不会保留。配置加载严格校验全部字段，**任意未知键（包括已移除的旧版配置键，如 `server.host`）与多文档 YAML 均会报错并列出键路径**。所有节均可省略并采用默认值。

```yaml
server:
  port: 18888
  allowedHosts: [dev-box, dev-box.tailnet.ts.net]
machine:
  name: dev-box
  description: Primary development workstation
memory:
  path: ~/.tacit/memory
raw:
  path: ~/.tacit/raw
  scanMinutes: 15
  idleMinutes: 5
sync:
  pullMinutes: 5
clients:
  - name: claude
    contextFile: ~/.claude/CLAUDE.md
    sessionsDir: ~/.claude/projects
  - name: omp
    contextFile: ~/.omp/agent/AGENTS.md
    sessionsDir: ~/.omp/agent/sessions
  - name: agy
    contextFile: ~/.gemini/config/AGENTS.md
    sessionsDir: ~/.gemini/antigravity-cli/brain
models:
  embedding:
    url: https://...       # OpenAI Embeddings 协议
    model: ...
    apiKey: ...            # 可选，建议改用 TACIT_EMBEDDING_API_KEY
  decision:
    provider: cloudflare   # 可选，省略时走通用 System One 协议
    url: https://...
    model: ...
    apiKey: ...            # 可选，建议改用 TACIT_DECISION_API_KEY
retrieval:
  topK: 5
  abstainThreshold: 0.85
```

### `server`

- `server.port`：HTTP API 监听端口，默认 `18888`（范围 `1–65535`）。服务监听本机全部 IPv4 地址的该端口，但只服务本机与私网来源（见 [`design.md`](design.md) 第 8 节），**无登录鉴权**。若无法监听全部地址，服务退回仅监听 `127.0.0.1` 并在 `tacit status` 中报告原因。
- `server.allowedHosts`：可选，其他设备访问时额外允许的主机名（如自定义 DNS 名），每项须为不含协议、端口、通配符或首尾点号的纯 DNS 主机名（自动规范为小写并去重）。本机名、`<本机名>.local`、`<本机名>.<tailnet>.ts.net` 与请求所连的 IP 已自动放行，无需写入。

### `machine`

- `machine.name`：本机标识，须为 1–32 个小写字母、数字或连字符（`a-z`、`0-9`、`-`）；省略时由系统主机名自动规整生成。用于 Persona `{expr}` 过滤、Workstream `## Log` 前缀与 `raw/<machine>/` 分目录。
- `machine.description`：可选单行说明，显示在托管区块 `Machine:` 行末尾，不能包含换行符。

### `memory`、`raw` 与 `sync`

- `memory.path`：长期记忆仓库路径，默认 `TACIT_HOME/memory`（支持 `~` 展开）。
- `raw.path`：原始对话仓库路径，默认 `TACIT_HOME/raw`（支持 `~` 展开）。
- `raw.scanMinutes`：定时采集原始对话间隔分钟数，默认 `15`（范围 `0–1440`，`0` 关闭定时采集）。
- `raw.idleMinutes`：活跃会话静默窗口分钟数，默认 `5`（范围 `1–1440`）；距离最后修改不足该时间的会话留待下次扫描。
- `sync.pullMinutes`：双仓库共用的定时拉取间隔分钟数，默认 `5`（范围 `0–1440`，`0` 关闭定时拉取）。

> 仓库远端的唯一来源是各自仓库的 Git `origin`（可通过 `tacit init --memory-remote/--raw-remote` 或原生 `git remote` 设置），`config.yaml` 不提供 `remote` 配置项。无 `origin` 的仓库仅做本地提交，不报错。

### `clients`

声明本机需要注入托管区块或采集原始会话的客户端列表，每项包含：

- `name`（必填）：客户端名，须为 1–32 个小写字母、数字或连字符，同一配置中不能重复。用于 `{expr}` 过滤与 `raw/<machine>/<client>/` 分端。
- `contextFile`（必填）：该客户端的全局上下文文件路径。**多个客户端不得指向同一文件**，否则校验报错，防止按不同客户端过滤的托管区块互相覆盖。
- `sessionsDir`（可选）：该客户端的原始会话目录；省略时只注入托管区块、不采集会话。
- `format`（可选）：会话格式，取值 `claude`、`omp`、`antigravity`（别名 `agy`）。当 `sessionsDir` 非空且 `name` 不是上述内置名称或 `agy` 时必填。

### `models`

`models.embedding` 与 `models.decision` 可以留空，服务照常启动，以便先启动再到网页设置页填写。**未配置期间检索与所有记忆写入（Pages、Workstreams、规则、候选审核）一律拒绝**（HTTP 503 `ModelsNotConfigured`，错误信息指出缺哪个模型并指向设置页），后台向量补算跳过，`tacit status` 显示该模型「not configured」。可用 `tacit probe [embedding|decision]` 测试连通性。

已配置但暂时连不上的模型沿用原有行为：写入因决策模型无应答而拒绝，检索退回全文或未精排结果并附说明。

- `url`、`model`：写了模型就两者都必填。`url` 为完整 `http` 或 `https` 请求地址，程序原样发起 POST，不自动拼接路径。
- `provider`（仅决策模型，可选）：省略时按 System One 协议请求；填 `cloudflare` 时使用 Cloudflare Workers AI 响应适配。嵌入模型只走 OpenAI Embeddings 协议，写 `provider` 报未知键。
- `apiKey`（可选）：配置时以 `Authorization: Bearer` 发送，未配置则不带认证头；对应环境变量非空时优先使用环境变量。设置接口只返回密钥来源、从不返回明文，来自环境变量的密钥在网页上不可修改；`tacit status` 同样只展示来源。

常见接入参考（不限定具体提供方）：
- **零本地部署（Cloudflare Workers AI）**：嵌入模型使用 OpenAI 兼容端点（`https://api.cloudflare.com/client/v4/accounts/<ACCOUNT_ID>/ai/v1/embeddings`，如 `@cf/baai/bge-m3`）；决策模型设 `provider: cloudflare`，指向 `@cf/cloudflare/clef` 或 `@cf/cloudflare/clef-flash` 的 `ai/run/<model>` 端点。
- **本地嵌入 + 云端决策**：嵌入模型接本地 `llama.cpp` / Ollama / vLLM 的 `/v1/embeddings`（如 `Qwen3-Embedding-0.6B`）；决策模型接支持 System One 协议的云端服务（如 TypeSafe `jev-latest`，省略 `provider`）。

> 默认 `retrieval.abstainThreshold = 0.85` 基于 TypeSafe `jev-latest` 标定；更换决策模型时建议结合 [`benchmarks.md`](benchmarks.md) 核对阈值。

### `retrieval`

- `retrieval.topK`：单次检索返回结果上限，默认 `5`（范围 `1–16`）。
- `retrieval.abstainThreshold`：决策模型整体弃答阈值 `P(none)`，默认 `0.85`（范围 `0–1`）。

> 每层召回候选数（`30`）、融合池上限（`16`，Pages 与 Transcripts 各占 8 席互补）、单条最低概率（`0.01`）及写入守门员查重阈值（`0.50`）均为内置常量，不暴露为配置项。

## 3. 网页设置页可改范围

`GET /api/settings` 返回每一项的当前值、默认值、来源（默认 / 配置文件）与是否可在网页修改，以及客户端预设；`PUT /api/settings` 只提交改动项，并带上读取时的 `hash`，期间文件被改过则返回 409。`POST /api/probe` 支持携带可选表单参数直测模型连通性，不读不写 `config.yaml`（无参或 CLI `tacit probe` 则测试已保存配置）。

| 可在网页修改 | 只读（改 `config.yaml` 后重启） |
| :--- | :--- |
| `server.allowedHosts`、`machine.description`、`raw.scanMinutes`、`raw.idleMinutes`、`sync.pullMinutes`、`clients`（全部字段）、两个模型、`retrieval` | `server.port`、`memory.path`、`raw.path`、`machine.name` |

提交中带有只读项时整体拒绝。设置页内置常见客户端预设（路径中的 `~` 已按当前系统展开），选用后可再修改。
