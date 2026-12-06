# TacitMemory v2 — 数据格式、Transcripts 采集与双仓同步

## 目标

定义三类记忆文件（Persona / Workstreams / Pages）与第 0 层原始记录（Transcripts）的精确格式规范、三端原始会话采集与脱敏行为，以及记忆仓库与原始仓库的双仓 Git 同步规则。

## 非目标

- 不包含写入守门员与写入 CLI 交互细节（见 `v2-02`）。
- 不包含检索排序与托管区块渲染（见 `v2-03`）。
- 不做后台自动记忆抽取或会话摘要生成。

---

## 决策

### 1. Persona（`memory/persona.md` 与 `memory/candidates.md`）
- 仅记录与“能干 Agent 默认做法”不同的协作规范与背景；**不设条数或 token 上限，也不做超限提醒**；**不使用 `ShortCode`**。
- 固定顶层小节（全英文标题，缺省可省略空节）：
  - `## Must`：硬红线，仅当用户当场明确破例才可违反。
  - `## Defaults`：默认偏好与沟通风格，当下明确指令优先。
  - `## About me`：一两句个人背景简介。
  - `## Capabilities`：可用工具、环境与服务能力清单。
- 领域作用域块：`## Domain: <slug>`，首行写 `Trigger: <触发条件>`，其下可放 `### Must` / `### Defaults` 等条目列表，按需经 `tacit rules show <slug>` 读取，不常驻展开。
- 机器/客户端双维度适用过滤前缀：
  - 严格匹配行首语法 `^\{[a-z0-9-]+(?:[,|][a-z0-9-]+)*\}\s+`（大小写不敏感、标签间不含空格，避免误匹配 JSON/模板花括号如 `- {"foo": "bar"}`）。
  - 匹配语义（无需维护“全网已知机器表”）：当前渲染上下文的适用集合为 `ActiveTags = { currentMachineName, currentClientName }`；**优先级固定为逗号 `,` 分割 AND 子句、竖线 `|` 分割子句内 OR 选项**。例如 `{workstation,claude|omp}` 等价于 `workstation AND (claude OR omp)`；`{workstation}` 在其他机器上因不在 `ActiveTags` 中自动过滤。
- `candidates.md`：采用**极简单行 Markdown 列表**（天生单节、单行、`merge=union` 安全、人眼可读可手改；拒绝即直接删除该行，不维护 Rejection list）：
  - 格式：`- [<section>] <可选 {expr}> <内容>` 或领域候选 `- [<section> @<domain>] <可选 {expr}> <内容>`（例如 `- [defaults] {workstation} Prefer pwsh over PowerShell 5.1`、`- [must @network] Always verify TLS chain`）。
  - 若目标 Domain 在 `persona.md` 中尚不存在，候选必须携带触发条件：`- [<section> @<domain> trigger: <触发条件>] ...`（`tacit rules add --domain <新领域>` 未给 `--trigger` 时以退出码 `2` 拒绝）；`approve` 时据此创建 `## Domain: <slug>` 与 `Trigger:` 行。
  - `tacit review` 按 1-based 序号定位，从不注入托管区块。

### 2. Workstreams（`memory/workstreams/<slug>.md`）
- 每条主线独立一页，文件名 `<slug>.md`（`a-z`、`0-9`、`-`，不以符号开头）。
- YAML 页头：
  - `status`（必填）：`active` | `paused` | `done`。
  - `summary`（可选）：单行概述，用于常驻索引；缺省时依次回退取 `## State`（若无则取 `## Now` 或首个非空小节）的首句。
- **推荐 4 节模板 + 解析器宽松兼容**：
  - `tacit guide` 与新建主线骨架采用精简 4 节英文模板：
    - `## Background`：目标背景与关键位置/路径。
    - `## Conventions`：本主线专属约定。
    - `## State`：当前做到哪 + 下一步与未决项。
    - `## Log`：会话交接流水，每会话一行附日期与机器名；通过 `tacit ws log` 写入时自动仅保留最近 10 行（旧行留 Git 历史）。
  - **宽松解析**：允许省略空节，也允许用户手改或 `tacit ws set` 添加额外自定义 `## <Section>`（如 `## Experiments`、`## Where`），不报格式错误；仅 `## Log` 带有自动附日期/机器名与截断 10 行的特殊语义。

### 3. Pages（`memory/pages/<slug>.md`）
- 全部平铺在 `pages/` 下，无子目录；`<slug>` 唯一标识该页。
- YAML 页头（极简 6 字段，移除 `aliases` 与 `related`）：
  - `title`（必填）：页面标题。
  - `type`（必填）：`decision` | `lesson` | `reference`。
  - `tags`（可选列表，推荐填主线名/领域名）：用于归类与过滤。
  - `verified`（`YYYY-MM-DD`）：最后确认有效日期，通过 `tacit` 新建/更新/印证时自动刷新。
  - `supersedes`（可选 slug 列表）：本页取代的旧页面。
  - `deprecated`（可选布尔，默认 `false`）：**唯一废弃/推翻状态开关**（不再硬编码解析 `## Overturned` 特殊小节；推翻说明作为普通正文书写即可）。
- 关联与来源：
  - 页面间关联全部写在正文 `[[slug]]` 或 `[[slug|label]]`（wikilink），由索引解析器提取建图（跳过代码块与行内代码）。
  - 固定小节 `## Sources`：列表项记录原始对话来源，统一格式 `raw:<machine>/<client>/<YYYY-MM>/<session>`（或手工补充的文本来源）。

### 4. Transcripts（`raw/<machine>/<client>/<YYYY-MM>/<session>.jsonl`）
- **定位**：原料而非记忆，从不注入上下文，仅参与检索与 `Sources` 回溯。
- **单行 JSONL 规范化格式**（每条记录一行 JSON，UTF-8 无 BOM）：
  - 用户发言：`{"ts":"<ISO8601>","role":"user","text":"<全部用户文本>"}`
  - 助手可见发言：`{"ts":"<ISO8601>","role":"assistant","text":"<全部可见文字，不含 thinking/reasoning>"}`
  - 工具调用摘要：`{"ts":"<ISO8601>","role":"tool","summary":"<tool_name>: <简短命令或路径>"}`
  - **绝不存入**：thinking/reasoning 块、工具输出（stdout/stderr/文件内容/diff）、base64 图片或二进制块。
- **三端源格式解析与会话 ID 规则**：
  - 解析器按客户端配置中的 `format`（`claude | omp | antigravity`，缺省由标准 `name` 推断）分发。
  - **Claude Code (`claude`)**：扫描 `sessionsDir` 下 `*.jsonl`，默认跳过子代理日志（`*/subagents/agent-*.jsonl`），提取 user/assistant 文本与 `tool_use` 摘要，跳过 `thinking` 与 `tool_result`；`<session>` 取会话 UUID 文件名（跨项目目录若极端重名则附短哈希消歧）。
  - **omp (`omp`)**：扫描 `sessionsDir`（如 `~/.omp/agent/sessions/`）下 `*.jsonl`，提取 `type == "message"` 的 `user`/`assistant` `text` 块与 `toolCall` 摘要，跳过 `thinking` 与 `toolResult`；`<session>` 取会话文件名。
  - **Antigravity (`antigravity`)**：扫描 `sessionsDir`（如 `~/.gemini/antigravity-cli/brain/`）下 `*/.system_generated/logs/transcript.jsonl`（同目录存在 `transcript_full.jsonl` 时优先读它：`transcript.jsonl` 会截断长字段；待用真实样本核对），提取 `USER_INPUT`、`PLANNER_RESPONSE` 可见正文与 `tool_calls` 摘要，跳过 `thinking` 与 `GENERIC` 工具返回体；**`<session>` 必须取 `<conversation-uuid>` 目录名**。
  - **容错与空会话过滤**：损坏的 JSON 行或未知事件类型跳过并记 warning 日志，不中断整场会话或其他文件采集；可提取的 user/assistant 条目数为 0 的空/纯系统会话跳过，不生成空文件。
- **采集节奏、跨月稳定性与幂等**：
  - 定时周期默认 **60 分钟**（`raw.scanMinutes`，可配，支持 `tacit raw scan` 随时手动触发）。
  - **静默窗口默认 5 分钟**（`raw.idleMinutes`）：源文件 `mtime` 距今不足 5 分钟的活跃会话暂不采集，避免会话进行中反复碎提交。
  - 首次启动（或新接入客户端）导入现存全部满足静默条件的原始会话。
  - **跨月不重复建档**：`<YYYY-MM>` 固定取自该会话**首条消息时间戳**（若缺失则取首次采集时的文件时间），并将 `sourcePath -> { outputRelPath, sha256, mtime }` 水位线持久化在 `~/.tacit/state/`；跨月续聊后原地更新同一 `<YYYY-MM>/<session>.jsonl` 文件。
  - 按规范化内容 SHA-256 哈希幂等：内容未变则跳过；每轮采集若有文件新增或更新，在 `raw/` 仓库合并为**一次** Git 提交。
- **凭据打码**：
  - 写入 `raw/` 前对每条文本与工具摘要执行内置正则打码，命中串替换为 `[REDACTED]`，覆盖：Bearer/Basic 认证头、常见 API Key 前缀（`sk-`、`ghp_`/`github_pat_`、`AIza`、`AKIA`、`xox[baprs]-`、`glpat-` 等）、PEM 私钥块、URL 内嵌账密（`scheme://user:pass@host`）、JWT、`PASSWORD/TOKEN/SECRET/API_KEY` 键值赋值。**不包含泛化 Base64 长串正则**，避免误打码 Git commit hash、长路径或正常令牌 ID。
  - 提供 `tacit raw scan --dry-run`：执行完整解析与打码统计，输出将新增/更新会话数与命中打码次数，不写入磁盘、不提交 Git。

### 5. 双仓库 Git 同步（精简，去除冲突选边向导）
- **记忆仓库（`memory/`）**：写前拉取、写后立即异步推送、按 `sync.pullMinutes` 定时拉取；`.gitattributes` 为 `/candidates.md` 配置 `merge=union`。
  - **手改自动提交**：文件监听（排除 `.git/`）发现 `memory/` 下文件被用户直接修改（如手改 `persona.md`），防抖约 5 秒后自动提交（提交信息 `manual: <相对路径>`）并推送。服务自身写入的文件按"刚由服务写出的内容哈希"去重，不重复提交、不引发监听循环。每次服务写入与定时拉取前，若工作区存在未提交改动，先按上述规则提交再拉取。
  - **离线写入**：写前拉取失败（断网/远端不可达）不阻塞写入，照常本地提交，在 `tacit status` 标注"N commits ahead, push pending"，下次拉取/推送成功时补推。
  - **冲突自动重放**：每次 CLI 写入都是一个确定的操作（如 `ws log my-app "..."`）。拉取或推送被拒后 rebase 冲突时，若冲突的本地提交全部是服务写入产生的，则中止 rebase、重置到远端最新版本，并按顺序**重放**这些写入操作（重放同样经过凭据检测，跳过 `jev` 守门员），再推送；本机需持久化尚未推送的写入操作队列（`~/.tacit/state/`）以支持重放。只有冲突涉及手改提交时，才中止 rebase、暂停该仓自动同步并在 `tacit status` / 日志中明确报错，由用户用原生 `git` 在 `~/.tacit/memory` 解决后执行 `tacit sync` 恢复。
  - **索引联动**：`memory/` 的任何变更来源（服务写入、手改、拉取合并）都触发派生索引增量更新；涉及 `persona.md` 或 `workstreams/*.md` 时再触发托管区块重新渲染。
- **原始仓库（`raw/`）**：按 `<machine>/<client>/` 分目录隔离，正常无跨机冲突；采集提交后异步推送、与记忆仓库共用 `sync.pullMinutes` 定时拉取；拉取合并后触发派生索引增量更新，使本机立刻可搜到另一台机器导入的原始记录。仓库无 `origin` 时仅本地提交，不报错。
- **远端接入**：`tacit init` 检测已有 `.git` 目录直接复用（用户可自行 `git clone` 已有私有仓）；传 `--memory-remote <url>` / `--raw-remote <url>` 时对空目录执行 `git clone`（远端为空仓则 `git init` 后设 `origin`）。第二台机器上线流程：安装 → `tacit init --memory-remote ... --raw-remote ...` → 补模型配置 → `tacit serve`。

---

## 验收标准

1. 解析包含 `Must`、`Defaults`、`About me`、`Capabilities`、`Domain: network`（含 `Trigger:`）、`{workstation,claude|omp}` 前缀以及以 `- {"foo": "bar"}` 开头的普通规则的 `persona.md` -> 全部条目与前缀无损解析，JSON 开头条目不被误判为过滤标签，写入超过 40 条 / 2k token 无拒写或提醒。
2. 解析单行 `candidates.md`（含 `- [defaults] {workstation} ...` 与 `- [must @network] ...`）-> 无损解析节、可选领域、可选 `{expr}` 与正文；两份克隆各自追加一行后经 `git merge=union` 合并 -> 两行完整保留无冲突。
3. 解析 `workstreams/my-app.md`（含标准 4 节及用户自定义的 `## Experiments` 小节，或省略空 `## Conventions`）-> 零格式告警，正确提取状态与摘要（含缺省回退到 `## State` 首句）；缺少 `status` 或取值非法时报告格式错误。
4. 解析 `pages/valkey-decision.md`（仅含 `title`/`type`/`tags`/`verified`/`supersedes`/`deprecated`，正文含 `[[incident-a]]`、`[[guide-b|指南]]` 与代码块内的 `[[ignored-code]]`，`## Sources` 含 `raw:...`）-> 零格式告警，提取出 wikilink 目标 `["incident-a", "guide-b"]`（不含代码块内文本）与来源列表；状态仅由 `deprecated: true` 决定。
5. 对 Claude Code、omp、AGY 三种合成夹具会话文件执行采集：
   - 源文件中含 `thinking`、大段工具 stdout/diff、普通 SHA-256 哈希串及常见 API key / Bearer token -> 生成的 `raw/<machine>/<client>/<YYYY-MM>/<session>.jsonl` 不含 `thinking` 与工具输出，工具调用缩为单行摘要，敏感凭据替换为 `[REDACTED]`，普通哈希串保留；AGY 输出文件名取 `<conversation-uuid>`，Claude Code 子代理日志被跳过。
   - 源文件含损坏 JSON 行或未知事件类型 -> 跳过该行并记录 warning，同文件其余合法对话正常导入；仅含系统事件的空会话不生成文件。
   - 连续执行两次采集（源文件未改）-> 第二次 0 写入、0 新 Git commit（哈希幂等）；同一会话跨月新增轮次再次静默后 -> 原地更新原 `<YYYY-MM>/<session>.jsonl`，不新建第二个月份副本。
   - 源文件 `mtime` 为 1 分钟前（小于 `idleMinutes=5`）-> 本轮跳过；`mtime` 超过 5 分钟后再扫 -> 正常导入。
   - `tacit raw scan --dry-run` -> 输出待导入会话数与打码命中数，`raw/` 与 Git 历史无任何变更。
6. 双机（两份本地克隆指向同一 bare 远端）同步测试：
   - 机器 A 与机器 B 各自向 `raw/box-a/...` 与 `raw/box-b/...` 提交并同步 -> 零冲突合并，且机器 A 同步后能检索到机器 B 的原始记录。
   - 机器 A 与机器 B 在推送前各自执行 `tacit ws log same-ws` -> 后推送的一方自动重置并重放，最终 `## Log` 同时含两条记录（按 10 条截断规则），同步不暂停。
   - 机器 A 与机器 B 同时**手改** `memory/pages/same.md` 同一行 -> `memory/` 同步中止 rebase 并暂停，在 `tacit status` 明确提示冲突及所在仓库路径；用原生 `git` 解完冲突后执行 `tacit sync` -> 恢复正常同步。
   - 机器 B 从远端拉取到机器 A 新建的 Page -> 无需手动 `reindex`，机器 B 上 `tacit search` 可检索到该页。
7. 手改与离线：
   - 用户手改 `memory/persona.md` 保存 -> 约 5 秒后产生一次 `manual: persona.md` 提交并重渲染托管区块；服务自身写入不产生额外 `manual:` 提交，监听不进入循环。
   - 断开远端后执行 `tacit page new ...` -> 写入成功并本地提交，`tacit status` 显示待推送；恢复远端后自动补推。
8. 换行与编码：在 Windows（或模拟 `core.autocrlf=true` 的全局配置）下连续两次采集同一会话 -> 第二次 0 写入；仓库内文件均为 LF、UTF-8 无 BOM。

## 停止条件

- 若在真实样本抽查中发现 Claude Code / omp / AGY 任一客户端新版会话格式与预期字段不一致，停下补充夹具并向用户确认解析规则。
