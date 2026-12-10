# TacitMemory 记忆文件格式

TacitMemory 将数据拆分为两个独立私有 Git 仓库：长期提炼记忆（`memory/`，白盒 Markdown）与原始对话归档（`raw/`，规范化 JSONL）。服务写出的所有仓库文件均采用 **UTF-8 无 BOM** 与 **LF 换行**；`tacit init` 会为两仓写入 `.gitattributes`（`* text=auto eol=lf`，`memory/` 另含 `/candidates.md merge=union`）。

## 1. 目录结构

```text
memory/
├── .gitattributes
├── persona.md                  # 行为规则与按需加载的领域规则
├── candidates.md               # 待审阅规则（单行列表，merge=union 安全）
├── workstreams/
│   └── <slug>.md               # 活跃 / 暂停 / 已完成的工作主线
└── pages/
    └── <slug>.md               # 扁平存放的决策、教训与参考页

raw/
├── .gitattributes
└── <machine>/<client>/<YYYY-MM>/<session>.jsonl
```

文件名 `<slug>` 仅允许小写字母、数字与连字符（`a-z`、`0-9`、`-`，首尾非连字符），可使用 `tacit check` 离线检查 `memory/` 的格式完整性、失效内链与遗留结构。

## 2. `persona.md`

由顶层四节与任意数量的 `## Domain: <slug>` 构成，允许存在多行规则（如缩进代码块），不设条数与字数硬上限：

```markdown
# Persona

## Must
- Always verify before acting.
- {workstation} Use pwsh instead of legacy Windows PowerShell.

## Defaults
- {workstation,claude|omp} Keep terminal command outputs concise.

## About me
- Maintains a home server and a desktop workstation.

## Capabilities
- Local tools installed: rg, fd, jq, duckdb.

## Domain: network-proxy
Trigger: When editing proxy rules or debugging routing latency.

### Must
- {dev-box} Never expose loopback-only proxies to public interfaces.
```

- **固定四节名称**：`Must`、`Defaults`、`About me`、`Capabilities`（Domain 内的三级小节同样使用这四个名称）。
- **Domain 声明**：`## Domain: <slug>` 后紧跟 `Trigger: <单行触发条件>`。当某 Domain 按当前机器与客户端过滤后没有任何适用规则时，托管区块会自动隐藏该 Domain。
- **适用标签前缀 `{expr}`**：紧贴列表项 `- ` 开头、形如 `^{<expr>}\s+` 的严格匹配前缀才会被识别为适用过滤条件（代码块或 JSON 字面量不会误判）：
  - 标签名仅限 `[a-z0-9-]+`，可同时写机器名与客户端名；
  - `,` 表示 **AND**（所有项均须匹配），`|` 表示 **OR**（任一项匹配即可），`|` 优先级高于 `,`（如 `{workstation,claude|omp}` 表示在 `workstation` 上且客户端为 `claude` 或 `omp`）；
  - 省略前缀表示对所有机器与客户端生效；渲染到托管区块时自动剥离 `{...}` 前缀。

## 3. `candidates.md`

用于暂存尚未经用户批准的规则建议，采用严格单行列表格式以兼容 Git `merge=union`：

```markdown
- [defaults] Prefer explicit timeouts in automation scripts.
- [must @network-proxy] {dev-box} Verify TLS SAN entries after rotating certificates.
```

- 语法：`- [<section>] <rule>` 或 `- [<section> @<domain>] <rule>`；新增未知 Domain 且携带触发器时写在同一方括号内：`- [<section> @<domain> trigger: <触发条件>] <rule>`。
- 审批操作按文件当前从上到下的 **1-based 序号** 执行（`tacit review approve 1 3` / `tacit review reject 2`），不维护持久条目 ID。

## 4. `workstreams/<slug>.md`

以 YAML frontmatter 声明状态与可选单行摘要，正文默认采用 4 节模板，同时宽容解析——允许省略空节或增加自定义 `## <Section>`：

```markdown
---
status: active
summary: Migrate the batch pipeline from cron to a lightweight DAG runner.
---

## Background
Replaced host crontab scripts with a local DAG runner for backfill support.

## Conventions
- Keep backfill tasks idempotent by partition date.

## State
Core scheduler deployed; monitoring dead-letter retries.

## Log
- 2026-10-19 (dev-box): Finished partition backfill validation.
- 2026-10-20 (workstation): Added retry metrics dashboard.
```

- **页头键**：仅允许 `status`（`active | paused | done`，必填）与 `summary`（单行，可选）。省略 `summary` 时自动回退为 `## State`（其次 `## Now`，再次首个非空小节）的第一句。
- **`## Log` 约束**：仅通过 `tacit ws log` 写入时自动补齐 `YYYY-MM-DD (<machine>): ` 前缀，并按最新顺序截断保留 **10 行**，更早的交接记录保留在 Git 历史中。

## 5. `pages/<slug>.md`

全部平铺在 `memory/pages/` 下，页头限定 6 个字段：

```markdown
---
title: Shared session cache uses Valkey
type: decision
tags: [my-app, caching]
verified: 2026-10-18
supersedes: [in-memory-cache-decision]
deprecated: false
---

## Context
Running two replicas exposed cache inconsistency described in [[cache-stampede-incident]].

## Decision
Use Valkey with key-level TTL jitter and singleflight fill.

## Sources
- raw:dev-box/claude/2026-10/0f3c2a
```

- **页头键**：
  - `title`（必填）：页面标题；
  - `type`（必填）：`decision | lesson | reference`；
  - `tags`（可选）：字符串列表，用于 `tacit search --tag` 与 `tacit page list --tag` 过滤；
  - `verified`（推荐，`YYYY-MM-DD`）：最近核验日期，经服务写入/印证时自动刷新为当天；
  - `supersedes`（可选）：被本页替代的旧页 slug 列表，检索命中废弃页时沿反向链追踪现行替代页；
  - `deprecated`（可选布尔值，默认 `false`）：**唯一废弃开关**，服务不再根据正文小节标题推断废弃状态。
- **内链与来源**：
  - 正文代码块之外的 `[[slug]]` 会自动入索引图，供检索 1-hop 邻页扩展与 `tacit check` 死链校验；
  - `## Sources` 记录证据来源（如 `raw:<machine>/<client>/<YYYY-MM>/<session>`），`tacit page corroborate` 会去重追加来源。

## 6. `raw/<machine>/<client>/<YYYY-MM>/<session>.jsonl`

每行一个规范化 JSON 对象（LF 换行，无 BOM），不含 thinking、工具输出与图片：

```json
{"ts":"2026-10-30T09:00:00.000Z","role":"meta","title":"Fix build failure","cwd":"~/projects/my-app"}
{"ts":"2026-10-30T09:00:00.000Z","role":"user","text":"Why does the build fail?"}
{"ts":"2026-10-30T09:00:02.000Z","role":"tool","summary":"bash: Run unit tests (Makefile)"}
{"ts":"2026-10-30T09:00:05.000Z","role":"assistant","text":"The fixture hash was outdated."}
```

- 可选首行 `role: "meta"`：当客户端提供原生会话标题或工作目录时写入（`ts` 取首条已提取对话记录时间，`title` 与缩短至 `~` 的 `cwd` 均经脱敏与单行规整）；无元信息的客户端或历史文件省略该行，展示层自动回退为首句 `user` 发言截断。
- 对话与工具行 `role` 取 `user` / `assistant`（字段 `text`）或 `tool`（字段 `summary`，优先使用客户端原生工具意图摘要并在需要时附短路径，脱敏后再截断至 160 字符）。
- 归档目录 `<YYYY-MM>` 固定按首条已提取记录定月（跨月续聊原位更新），列表排序、活跃月过滤与首页归天统一按文件最后一条真实记录的 `ts`。
- 落盘前自动对 PEM 私钥、Authorization 头、URL 账密、JWT、常见 API Key 前缀与敏感键值赋值替换为 `[REDACTED]`；刻意不对通用长 Base64 字符串做正则替换，避免误伤 commit hash 与长路径。
- 引用一条原始会话片段的标准标识为 `raw:<machine>/<client>/<YYYY-MM>/<session>#L<from>-<to>`，可直接传给 `tacit raw show`。
