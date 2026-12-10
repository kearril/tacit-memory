# TacitMemory 文件格式规范

持久化数据分属两个独立私有 Git 仓库：长期提炼记忆（`memory/`，Markdown）与原始对话归档（`raw/`，JSONL）。服务写出的全部仓库文件均采用 **UTF-8 无 BOM + LF 换行**；`tacit init` 写入 `.gitattributes`（`* text=auto eol=lf`，`memory/` 另设 `/candidates.md merge=union`）。

## 1. 目录布局与命名

```text
memory/
├── .gitattributes
├── persona.md                  # 行为规则与按需加载的领域规则
├── candidates.md               # 待审阅规则（单行列表，merge=union 安全）
├── workstreams/<slug>.md       # 持续推进的主线
└── pages/<slug>.md             # 扁平存放的决策、教训与参考页

raw/
├── .gitattributes
└── <machine>/<client>/<YYYY-MM>/<session>.jsonl
```

文件名 `<slug>` 限定 `[a-z0-9-]` 且首尾非连字符；可用 `tacit check [--memory <路径>]` 离线校验全部格式与内链。

## 2. `persona.md` 与 `candidates.md`

### `persona.md`

由四个固定顶层节（`Must`、`Defaults`、`About me`、`Capabilities`）与任意 `## Domain: <slug>` 块组成（块内三级小节同样使用这四个名称），支持多行规则，不设字数与条数上限：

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

- **Domain 声明**：`## Domain: <slug>` 后紧跟 `Trigger: <单行触发条件>`；按当前环境过滤后无有效规则的 Domain 不会注入托管区块。
- **适用标签前缀 `{expr}`**：仅识别紧贴列表项开头的 `^{<expr>}\s+`（不误判代码块或 JSON）：
  - 标签名限定 `[a-z0-9-]+`，可混写机器名与客户端名；
  - `,` 为 **AND**、`|` 为 **OR**，**`|` 优先级高于 `,`**（如 `{workstation,claude|omp}` = `workstation AND (claude OR omp)`）；
  - 省略表示全局生效；渲染托管区块时自动剥离 `{...}` 前缀。

### `candidates.md`

严格单行列表，按从上到下 **1-based 序号** 审批，不维护持久条目 ID：

```markdown
- [defaults] Prefer explicit timeouts in automation scripts.
- [must @network-proxy] {dev-box} Verify TLS SAN entries after rotating certificates.
- [defaults @release-notes trigger: When drafting changelogs] Keep notes user-facing.
```

语法：`- [<section>] <rule>`、`- [<section> @<domain>] <rule>`，新增未知 Domain 时写在同一方括号内：`- [<section> @<domain> trigger: <触发条件>] <rule>`。

## 3. `workstreams/<slug>.md`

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
```

- **页头键**：仅允许 `status`（`active | paused | done`，必填）与单行 `summary`（可选；省略时依次回退取 `## State`、`## Now`、首个非空小节首句）。
- **宽容解析与 `## Log`**：默认生成四节模板，解析时允许省略空节与新增自定义 `## <Section>`；经 `tacit ws log` 追加时自动补齐 `YYYY-MM-DD (<machine>): ` 前缀并截断保留最近 **10 条**（更早记录留存在 Git 历史）。

## 4. `pages/<slug>.md`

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
- raw:dev-box/claude/2026-10/0f3c2a#L2-10
```

| 页头键 | 约束与语义 |
| :--- | :--- |
| `title` | 必填，页面标题 |
| `type` | 必填，`decision \| lesson \| reference` |
| `tags` | 可选，字符串列表，供 `--tag` 过滤 |
| `verified` | 推荐，`YYYY-MM-DD`，经服务写入/印证自动刷新为当天 |
| `supersedes` | 可选，被本页替代的旧页 slug 列表，供检索反向链置前 |
| `deprecated` | 可选布尔值（默认 `false`），**唯一废弃开关**（不按正文标题推断） |

正文代码块之外的 `[[slug]]` 自动入图供 1-hop 扩展与死链校验；`## Sources` 记录证据来源（`corroborate` 按并集去重追加）。

## 5. `raw/<machine>/<client>/<YYYY-MM>/<session>.jsonl`

每行一个 JSON 对象（LF、无 BOM），不含 thinking、工具输出与图片：

```json
{"ts":"2026-10-30T09:00:00.000Z","role":"meta","title":"Fix build failure","cwd":"~/projects/my-app"}
{"ts":"2026-10-30T09:00:00.000Z","role":"user","text":"Why does the build fail?"}
{"ts":"2026-10-30T09:00:02.000Z","role":"tool","summary":"bash: Run unit tests (Makefile)"}
{"ts":"2026-10-30T09:00:05.000Z","role":"assistant","text":"The fixture hash was outdated."}
```

- **可选首行 `meta`**：存在原生标题或工作目录时写入（`ts` 取首条对话时间，`title` 与 `~` 缩短后的 `cwd` 均经脱敏与单行规整）；缺失时展示层回退至首句 `user` 发言截断。
- **角色与摘要**：`user` / `assistant` 含 `text`，`tool` 含单行 `summary`（优先原生意图 + 短路径，脱敏后截断至 `160` 字符）。
- **双时间口径**：目录 `<YYYY-MM>` 按首条已提取消息定月（跨月续聊原位更新）；列表排序、活跃月过滤与首页归天按最后一条真实记录的 `ts`。
- **脱敏边界**：落盘前替换 PEM 私钥、Authorization 头、URL 账密、JWT、常见 API Key 前缀与敏感键值赋值为 `[REDACTED]`；不对通用长 Base64 字符串做正则替换，避免误伤 commit hash 与路径。
- **片段引用格式**：`raw:<machine>/<client>/<YYYY-MM>/<session>#L<from>-<to>`（可直接传给 `tacit raw show`）。
