# TacitMemory 配置参考

本文档说明 `TACIT_HOME`、环境变量与 `config.yaml` 的全部配置项及校验规则。配置变更后一律重启 `tacit serve` 生效，不支持进程内热重载。

## 1. `TACIT_HOME` 与环境变量

配置与数据根目录默认为 `~/.tacit`，可通过 `TACIT_HOME` 环境变量覆盖。所有环境变量均在进程启动时读取。

| 用途 | 环境变量 |
| :--- | :--- |
| 指定数据与配置根目录 | `TACIT_HOME` |
| 提供模型密钥（非空时优先于 `config.yaml` 明文） | `TACIT_EMBEDDING_API_KEY`、`TACIT_DECISION_API_KEY` |

## 2. `config.yaml` 结构与校验

`tacit init` 生成初始模板；配置加载严格校验全部字段，**任意未知键（包括已移除的旧版配置键）与多文档 YAML 均会报错并列出键路径**。除 `models` 为必填外，其余各节均可省略并采用默认值。

```yaml
server:
  port: 18888
  host: 100.64.0.1
  allowedHosts: [dev-box, dev-box.tailnet.ts.net]
machine:
  name: dev-box
  description: Primary development workstation
memory:
  path: ~/.tacit/memory
raw:
  path: ~/.tacit/raw
  scanMinutes: 60
  idleMinutes: 5
sync:
  pullMinutes: 30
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
    provider: cloudflare   # 可选，省略时走通用 OpenAI Embeddings 协议
    url: https://...
    model: ...
    apiKey: ...            # 可选，建议改用 TACIT_EMBEDDING_API_KEY
  decision:
    provider: cloudflare   # 可选，省略时走通用 System One 协议
    url: https://...
    model: ...
    apiKey: ...            # 可选，建议改用 TACIT_DECISION_API_KEY
retrieval:
  topK: 5
  abstainThreshold: 0.80
```

### `server`

- `server.port`：HTTP API 监听端口，默认 `18888`（范围 `1–65535`），服务始终监听 `127.0.0.1:<port>`。
- `server.host`：可选，额外监听的单个纯 IP 地址（如 Tailscale 网卡 IP 或 `0.0.0.0`），不接受主机名、端口或 IPv6 方括号；写 `127.0.0.1` 等效于省略。额外地址**无登录鉴权**，启动日志会输出告警；若该地址启动时不可用（如私网尚未就绪），服务会退回仅监听 `127.0.0.1` 并在 `tacit status` 中报告原因。
- `server.allowedHosts`：可选，允许非本机请求使用的额外主机名白名单（如 MagicDNS 主机名），每项须为不含协议、端口、通配符或首尾点号的纯 DNS 主机名（自动规范为小写并去重）。留空时，来自其他设备的请求仅允许使用服务端监听的纯 IP 作为 `Host`。

### `machine`

- `machine.name`：本机标识，须为 1–32 个小写字母、数字或连字符（`a-z`、`0-9`、`-`）；省略时由系统主机名自动规整生成。用于 Persona `{expr}` 过滤、Workstream `## Log` 前缀与 `raw/<machine>/` 分目录。
- `machine.description`：可选单行说明，显示在托管区块 `Machine:` 行末尾，不能包含换行符。

### `memory`、`raw` 与 `sync`

- `memory.path`：长期记忆仓库路径，默认 `TACIT_HOME/memory`（支持 `~` 展开）。
- `raw.path`：原始对话仓库路径，默认 `TACIT_HOME/raw`（支持 `~` 展开）。
- `raw.scanMinutes`：定时采集原始对话间隔分钟数，默认 `60`（范围 `0–1440`，`0` 关闭定时采集）。
- `raw.idleMinutes`：活跃会话静默窗口分钟数，默认 `5`（范围 `1–1440`）；距离最后修改不足该时间的会话留待下次扫描。
- `sync.pullMinutes`：双仓库共用的定时拉取间隔分钟数，默认 `30`（范围 `0–1440`，`0` 关闭定时拉取）。

> 仓库远端的唯一来源是各自仓库的 Git `origin`（可通过 `tacit init --memory-remote/--raw-remote` 或原生 `git remote` 设置），`config.yaml` 不提供 `remote` 配置项。无 `origin` 的仓库仅做本地提交，不报错。

### `clients`

声明本机需要注入托管区块或采集原始会话的客户端列表，每项包含：

- `name`（必填）：客户端名，须为 1–32 个小写字母、数字或连字符，同一配置中不能重复。用于 `{expr}` 过滤与 `raw/<machine>/<client>/` 分端。
- `contextFile`（必填）：该客户端的全局上下文文件路径。**多个客户端不得指向同一文件**，否则校验报错，防止按不同客户端过滤的托管区块互相覆盖。
- `sessionsDir`（可选）：该客户端的原始会话目录；省略时只注入托管区块、不采集会话。
- `format`（可选）：会话格式，取值 `claude`、`omp`、`antigravity`（别名 `agy`）。当 `sessionsDir` 非空且 `name` 不是上述内置名称或 `agy` 时必填。

### `models`（必填）

`models.embedding` 与 `models.decision` **均为启动必填项**，缺失任一项时 `tacit serve` 与配置校验直接失败。可用 `tacit probe [embedding|decision]` 测试连通性。

- `url`（必填）：完整 `http` 或 `https` 请求地址，程序原样发起 POST，不自动拼接路径。
- `model`（必填）：模型名称。
- `provider`（可选）：省略时按通用协议请求（嵌入：OpenAI Embeddings；决策：System One）；填 `cloudflare` 时使用 Cloudflare Workers AI 响应适配。
- `apiKey`（可选）：配置时以 `Authorization: Bearer` 发送；对应环境变量非空时优先使用环境变量。`GET /api/config` 会将所有明文密钥掩码为占位符，`tacit status` 仅展示密钥来源，绝不回显明文。

### `retrieval`

- `retrieval.topK`：单次检索返回结果上限，默认 `5`（范围 `1–16`）。
- `retrieval.abstainThreshold`：决策模型整体弃答阈值 `P(none)`，默认 `0.80`（范围 `0–1`）。

> 每层召回候选数（`30`）、融合池上限（`16`，Pages 与 Transcripts 各占 8 席互补）、单条最低概率（`0.01`）及写入守门员查重阈值（`0.50`）均为内置常量，不暴露为配置项。
