# TacitMemory v2 — 现代 CLI、Host HTTP API 边界与 v1 迁移

## 目标

定义重构后的现代 Noun-Verb CLI 契约（彻底去除 MCP 式 `--op` 习惯与 `ShortCode`）、Host 精简 HTTP API 契约（去除已删除子系统、保留版本更新检查与基础防 CSRF 护栏、为 CLI 与未来 Web 服务）、后端冒烟验证，以及阶段末一次性迁移用户真实 v1 记忆库的安全与验收契约。

## 非目标

- **本轮不包含 Web 前端界面改造**（`web/` 暂缓，待后端定型后另立 Web spec）。
- 不保留 v1 的 MCP 端点、Skills、登录鉴权、`connect`/`disconnect`/`show` 命令、备份恢复命令、进程内配置热重载或同步冲突选边向导。
- 不提供通用 `tacit migrate` 产品命令。

---

## 决策

### 1. 现代 Noun-Verb CLI 契约（全英文简洁纯文本/Markdown 输出，标准退出码：`0` 成功 / `1` 错误 / `2` 用法错）

**通用正文输入规则**：所有需要正文的写命令同时支持三种输入方式（优先级：`--body <text>` > `--file <path>` > 管道 `stdin`）；三者均未提供且 `stdin` 为交互 TTY 时立刻报退出码 `2`（不挂起）。不需要正文的命令绝不读 `stdin`。CLI 的 `stdin`/`stdout`/`stderr` 一律强制 UTF-8（Windows PowerShell 5.1 管道默认非 UTF-8，中文会损坏）；`tacit guide` 提示 Windows 上传中文正文优先用 `--file`。Agent 读命令默认输出紧凑纯文本/Markdown，支持 `--json`。

**Agent 日常用（除 `guide` 离线外，统一直连本机常驻 `tacit serve`）：**
- `tacit guide`：离线打印精简 Agent 使用手册（四层边界、写入把关规则、全部常用命令示例）。
- `tacit search <query>`：检索 Pages + Transcripts，支持 `--tag <tag>`、`--type <decision|lesson|reference>`、`--scope <all|pages|raw>`、`--limit <n>`、`--json`。
- **Pages**：
  - `tacit page get <slug>`：读取整篇精选页（支持 `--json`）。
  - `tacit page new <slug> --type <decision|lesson|reference> --title <title> [--tags a,b] [--sources raw:...] [--body|--file|stdin] [--force] [--confirm-no-secret]`：新建页（过 `jev` 1 步守门员）。
  - `tacit page update <slug> [--section <name>] [--append] [--title <title>] [--type <type>] [--tags a,b] [--sources raw:...] [--body|--file|stdin] [--confirm-no-secret]`：默认替换正文/小节，显式 `--append` 追加；自动刷新 `verified`。
  - `tacit page corroborate <slug> [--sources raw:...]`：印证，不读正文，追加去重来源并刷新 `verified`。
  - `tacit page supersede <new-slug> <old-slug> --type <type> --title <title> [--tags a,b] [--sources raw:...] [--body|--file|stdin] [--confirm-no-secret]`：单次原子提交中写新页（附 `supersedes`）并将旧页标 `deprecated: true`。
  - `tacit page list [--tag <tag>] [--type <type>] [--deprecated]`：列出 Pages（`slug`、`title`、`type`、`verified`；默认不含废弃页，`--deprecated` 时包含并标注）。
  - `tacit page history <slug> [--limit <n>]`：输出该页 Git 变更历史（基于 `git log -p -- pages/<slug>.md`）。
- **Workstreams**：
  - `tacit ws list [--status active|paused|done]`：列所有主线。
  - `tacit ws show <name>`：读取整篇主线交接单。
  - `tacit ws set <name> --section <Section> [--summary <text>] [--body|--file|stdin] [--confirm-no-secret]`：替换指定小节正文（不存在的主线自动建 4 节模板骨架）。
  - `tacit ws log <name> [--body|--file|stdin] [--confirm-no-secret]`：追加带 `YYYY-MM-DD (<machine>): ` 前缀的交接日志并自动截断留最近 10 条。
  - `tacit ws status <name> <active|paused|done> [--summary <text>]`：更新主线状态/摘要（不读正文）。
- **Persona Rules**：
  - `tacit rules list`：列所有 Domain 及其 `Trigger`。
  - `tacit rules show <domain> [--client <name>] [--all]`：按当前机器 + `--client` 过滤输出该领域规则；省略 `--client` 时仅按本机过滤且保留带客户端前缀的条目原样显示；`--all` 输出全量。
  - `tacit rules add --section <must|defaults|about|capabilities> [--domain <slug>] [--trigger <text>] [--when <expr>] [--confirmed] [--body|--file|stdin] [--force] [--confirm-no-secret]`：默认写入 `candidates.md`，传 `--confirmed` 直写 `persona.md`（均过 `jev` 1 步守门员）。
- **Transcripts**：
  - `tacit raw list [--machine <name>] [--client <name>] [--month <YYYY-MM>]`：列出原始会话（id、首条时间、条目数）。
  - `tacit raw show <id> [--from <line>] [--limit <n>]`：按 `raw:<machine>/<client>/<YYYY-MM>/<session>`（可省略 `raw:` 前缀）分页读取原始对话；id 带 `#L<from>-<to>` 后缀时等价于对应的 `--from`/`--limit`。

**人 / 运维用：**
- `tacit review list`（或 `tacit review`）：按 1-based 序号列出 `candidates.md` 中的待确认候选。
- `tacit review approve <n...>` / `tacit review reject <n...>`：按序号批量确认移入 `persona.md` 或直接删除。
- `tacit init [--memory <path>] [--raw <path>] [--memory-remote <url>] [--raw-remote <url>]`：初始化 `~/.tacit/`；已有 `.git` 目录直接复用；给了远端则 `git clone`（空远端则 `git init` 并设 `origin`），否则 `git init`；为两个仓写入 `.gitattributes`；生成初始 `config.yaml` 模板并提示补齐 `models.embedding`、`models.decision` 后再启动 `tacit serve`。
- `tacit serve`：启动常驻服务（HTTP API、文件监听、托管区块自动渲染、定时同步、定时原始采集）。
- `tacit status`：展示服务状态、待审候选数量、模型配置状态、双仓库同步状态（含冲突提示）、原始采集统计、客户端注入状态。
- `tacit sync [--repo memory|raw|all]`：立即触发同步（遇冲突暂停并提示路径，由开发者用原生 `git` 解完后再运行 `tacit sync` 恢复）。
- `tacit raw scan [--dry-run]`：手动立即扫描客户端会话。
- `tacit reindex`：重建本机派生索引 `cache/index.db`。
- `tacit probe [embedding|decision]`：离线直连配置端点探测连通性与延迟（不依赖 `tacit serve` 运行，成功 `0` / 失败 `1` / 用法错 `2`）。

### 2. Host HTTP API 边界、安全护栏与冒烟验证
- 始终监听 `127.0.0.1:<port>`；当配置 `server.host`（如 Tailscale 网卡 IP）时额外绑定该地址，并在启动日志记录一行非回环无鉴权提示。
- **删除鉴权但保留基础防 CSRF / DNS 重绑定护栏**：移除所有登录/密码/Cookie 中间件、`/api/session`、`/api/access-password` 及 OpenAPI 中的 `401` 声明；**保留** `SameOrigin`、`LoopbackHost` 与写请求 `application/json` `Content-Type` 校验。
- 保留并更新 `/api/openapi.json`（及 `web/openapi.json` 快照）覆盖以下端点簇：
  - 状态与运维：`/api/status`、`/api/probe`、`/api/reindex`、`/api/sync`、`/api/raw/scan`、`/api/update-check`（保留版本检查）、`/api/logs`、`/api/config`（`GET` 读取，**返回时屏蔽所有 `apiKey` 明文**；`PUT` 校验并写入 `config.yaml`，**仅接受回环地址发起的请求**（复用 v1 `LoopbackHost` 判断），写入时未改动的屏蔽密钥保留原值，返回需重启生效提示，不做进程内热重载）。
  - 记忆读/写（供 CLI 与未来 Web 共用）：`/api/search`、`/api/persona`、`/api/candidates`（列表 + 序号 approve/reject）、`/api/rules`、`/api/workstreams`、`/api/pages`（含 `/history`、`/corroborate`、`/supersede`）、`/api/raw`（列表与分页读取）。
- 彻底移除：`/mcp`、`/api/session`、`/api/access-password`、`/api/backup*`、`/api/restore`、`/api/consolidation`、`/api/prompts*`、`/api/memory/activity*`、`/api/recall/trace`、`/api/bindings*`、`/api/sync/preview`、`/api/sync/side`。
- `build/smoke.sh` 同步适配 v2 后端（起轻量本地 stub 满足必填模型配置，验证 `init` / `serve` / `/api/status` / 核心 Noun-Verb CLI 闭环，移除对已删接口与暂缓 `/ui/` 的断言）。

### 3. v1 真实记忆库一次性迁移契约（最后阶段）
- **隔离原则**：在用户真实记忆库（由用户明确授权路径与分支名后才进入）上**新建迁移分支**（如 `v2-migration`），绝不修改原分支，绝不触碰运行中的 v1 服务（`18888`）与原配置文件。
- **改写范围**：
  1. `persona.md` 按新 4 节（`Must` / `Defaults` / `About me` / `Capabilities`）与 `Domain:` 块改写，剥离主线专属约定移入对应 Workstream 的 `Conventions`，补齐机器/客户端 `{expr}` 前缀；结构词统一英文。
  2. 原 `workstreams.md` + `recent/*.md` + 原 `work` 类型页面归纳整理为每条一页的 `workstreams/<slug>.md`（`status` + 4 节模板 `Background` / `Conventions` / `State` / `Log`）。
  3. 原分层 `pages/<ws>/<slug>.md` 平铺为 `pages/<slug>.md`（重名时加合适前缀消歧），页面 `type` 映射为 `decision` / `lesson` / `reference`，主线归属迁入 `tags`，页头 `related` 转为正文 `[[wikilink]]`，原 `## Overturned` 页标为 `deprecated: true`，删除 `aliases`，补齐 `verified` 日期。
  4. 删除 `recent/` 目录与 `workstreams.md`。
- **交付验收**：迁移完成后全部文件须通过 v2 解析器零格式告警校验，停下交由用户审查 `git diff`，仅在用户确认满意后由用户决定合并与双机切换时机。

---

## 验收标准

1. `tacit guide` 在 `tacit serve` 未运行时执行 -> 退出码 `0`，输出简洁完整的四层规则与全部现代 Noun-Verb 命令说明；`tacit search "foo"` 在服务未运行时执行 -> 退出码 `1`，stderr 明确提示服务未运行。
2. `tacit probe` 在服务未运行时执行 -> 离线直连配置的嵌入与 `jev` 端点并输出延迟，全部成功退出码 `0`，任一失败或配置缺失退出码 `1`。
3. 端到端 Noun-Verb CLI 闭环（隔离临时环境 + 启动 `tacit serve`）：
   - `tacit page new test-dec --type decision --title "Test" --tags app --body "Use Valkey."` -> 创建 `pages/test-dec.md` 并刷新 `verified`；
   - `tacit page get test-dec` -> 返回完整页面；`tacit page history test-dec` -> 输出包含该次创建的 Git 历史；
   - `tacit page update test-dec --append --body "Extra note."` -> 保留原正文并追加；
   - `tacit page corroborate test-dec --sources raw:box/omp/2026-12/s1` -> 无需正文即刷新 `verified` 并追加来源；
   - `tacit ws log app --body "done X"` -> 自动建骨架并写入带日期和机器名的 Log；`tacit ws show app` 可完整读出；`tacit ws status app done` -> 状态更新为 `done`；
   - `tacit rules add --section defaults --body "always use X"` -> 写入 `candidates.md`；`tacit review list` 显示编号 `1`；`tacit review approve 1` -> 移入 `persona.md` 且更新上下文文件；
   - `tacit page new test-dec2 --type decision --title "X"` 在交互 TTY 且无 `--body`/`--file`/管道输入时 -> 立刻返回退出码 `2` 不挂起。
4. `tacit rules show <domain>` 过滤行为：不带 `--client` 时按本机过滤且保留 `{omp}` 等客户端前缀条目；带 `--client omp` 时按本机 + `omp` 过滤；带 `--all` 时输出全量。
5. `tacit raw show <id> --limit 10` -> 仅返回该原始会话前 10 条规范化记录；`tacit raw show <id>#L40-52` -> 返回第 40–52 行；`tacit search` 命中原始记录时输出的 `raw:<id>#L..` 可直接传入；不存在的 `<id>` 返回退出码 `1`。
6. 配置 `server.host` 为非回环 IP 启动 `tacit serve` -> 服务正常启动无需密码，启动日志含非回环无鉴权提示；跨域非法 `Origin` 写请求仍被拒绝；`GET /api/update-check` 正常响应；`GET /api/config` 不含任何明文 `apiKey`；回环地址 `PUT /api/config` 校验写盘并返回需重启生效提示，经 Tailscale IP 发起的 `PUT` 被拒绝；请求已删 `/mcp`、`/api/session`、`/api/backup` -> 返回 `404`。
7. OpenAPI 快照测试（`OpenApiTests`）通过，且 `/api/openapi.json` 无残留 v1 已删路由或 `401` 声明；`build/smoke.sh` 在裁剪发布包上通过。
8. `[manual]` 迁移阶段结束后，用户审查真实记忆库迁移分支的 `git diff`，确认无信息丢失、结构符合预期。

## 停止条件

- 若 CLI 子命令语法在实测中与 `ConsoleAppFramework` 路由产生冲突，停下向用户说明并确认调整后的命令语法。
- 进入最终真实记忆库迁移前，必须先单独向用户确认仓库路径与分支名，获批后再动手。
