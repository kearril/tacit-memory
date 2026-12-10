# v1 记忆库迁移到 v2：操作手册

本手册用于指导 agent 或开发者将 v1 记忆库一次性迁移至 v2 格式。迁移由 agent 逐个文件手工改写，不提供自动转换程序；`tacit check` 负责离线核验迁移结果。

## 0. 开始前

1. **向用户确认记忆库路径与迁移分支名**（默认建议 `v2-migration`），得到明确答复后再动手。
2. 不改原分支，不停也不碰正在运行的 v1 服务（默认端口 18888）与它的配置文件，不推送迁移分支，除非用户要求。
3. 在记忆库中确认工作区干净，然后 `git switch -c <迁移分支>`。
4. 准备 v2 版 `tacit`（v2 发行包或从源码构建），只用它的离线命令 `tacit check --memory <记忆库路径>`；迁移期间不运行 v2 的 `tacit serve`。
5. 先运行一次 `tacit check`，保存输出作为待办清单。

## 1. 改写规则

结构词一律英文；正文保持原语言，不翻译、不缩写、不删信息。拿不准归属时保留原文放进最接近的位置，并在最后的报告里列出。

### persona.md

v2 只有四节与领域块：`## Must`、`## Defaults`、`## About me`、`## Capabilities`，以及 `## Domain: <slug>`（首行 `Trigger: …`，其下 `### Must` / `### Defaults` 等）。

| v1 | v2 |
| :--- | :--- |
| `## Red lines` | `## Must` |
| `## Working rules`、`## Preferences` | `## Defaults` |
| `## Profile` 中关于人的事实 | `## About me` |
| `## Profile` 中关于机器、工具、环境的事实 | `## Capabilities` |
| `## Domain: <slug>` 块 | 保留，块内三级标题按上表改名 |
| `## Workstream: <name>` 块 | 移到 `workstreams/<name>.md` 的 `## Conventions`，persona 中删除 |

- 只对某台机器或某个客户端成立的条目，在 `- ` 之后加前缀（标签只用 `a-z`、`0-9`、`-`），如 `- {workstation} …`、`- {claude|omp} …`、`- {workstation,claude} …`（逗号为且，竖线为或）。机器名取各机器配置里的 `machine.name`。
- 删除条目下的来源注释（`<!-- 2026-10-25 quote「…」 -->`）：v2 不再记录原话。

### candidates.md

- 待审候选改成一行一条：`- [<section>] <可选 {expr}> 正文`，section 为 `must`、`defaults`、`about me`、`capabilities`；属于某领域时写 `- [<section> @<domain>] …`，领域尚未在 persona 中存在时写 `- [<section> @<domain> trigger: <触发条件>] …`。
- 原 `Belongs to:` 按上表换成 v2 节名；`Scope: workstream:<name>` 的候选改为直接写进该主线的 `## Conventions`，并在报告中列出。
- 删除 `## Candidates`、`## Rejection list` 标题与证据行；拒绝列表不迁移（v2 不保留）。没有待审候选时删除整个文件。

### workstreams/<slug>.md

每条主线一页，汇总 `workstreams.md` 的条目、`recent/*.md` 中带 `[<name>]` 的活动、原 `pages/<name>/` 下 `type: work` 的页，以及 persona 中该主线的约定：

```markdown
---
status: active
summary: 一句话概述（可选）
---

## Background
<Background: 的内容，加上关键位置与路径>

## Conventions
- <persona 中 Workstream 块的条目>

## State
<当前进度、下一步与未决项；取 Recent:、最近的活动与 work 页的 Leftovers>

## Log
- 2026-10-31 (dev-box): <近期活动，一行一条，最多 10 行，新的在后>
```

- 文件名取主线名；v1 允许的 `.` 与 `_` 换成 `-`（如 `my_app.v2` → `my-app-v2`），并同步改写页面 `tags` 与 persona 前缀中对它的引用。
- `status`：近期仍有活动为 `active`，搁置为 `paused`，已完成为 `done`。
- `Log` 行的机器名取活动的 `on <机器名>` 注释，缺失时省略括号。超出 10 行的旧活动不写入（留在 Git 历史），其中仍有价值的结论写进 `State` 或对应页面。
- 不属于任何主线的活动：有长期价值的写成页面，其余丢弃，在报告中列出数量。

### pages/<slug>.md

- `pages/<ws>/<slug>.md` 与 `pages/_topics/<slug>.md` 全部平铺到 `pages/<slug>.md`。重名时给其一加主线前缀（如 `my-app-backup-script`），并同步改写所有指向它的链接与 `supersedes`。
- `type`：`incident` → `lesson`，`decision` 不变，`entity` → `reference`。`work` 页不再是页面，内容并入对应主线（见上）；若它记录了可复用的结论，另写成 `reference` 或 `lesson` 页。
- `tags`：原所在主线名（`_topics` 下的页可不加，或按领域加）。
- `related: [a/b, c/d]` 删除，改为正文中的 `[[b]]`、`[[d]]`：写进最相关的段落，没有合适位置时在正文末尾加一行 `Related: [[b]], [[d]]`。
- `supersedes`：改为平铺后的 slug。
- 含 `## Overturned` 的页加 `deprecated: true`；该小节保留为普通正文。
- 删除 `aliases`；`dates` 删除，`verified` 取原 `dates.last`，没有时取该文件最后一次提交的日期（`git log -1 --format=%cs -- <文件>`）。
- 页面原有的来源说明保留；不必补 `## Sources`。

### 删除

改写完成后删除 `recent/` 与 `workstreams.md`，以及已平铺而空出的子目录。`.cache/` 不进 Git，可留可删。

## 2. 验收与交付

1. `tacit check --memory <记忆库路径>` 输出 `no problems`、退出码 `0`。它也会指出常见的 v1 残留：来源注释、`###` 下的 v1 节名、不合法的 `{...}` 前缀、含 `## Overturned` 却没有 `deprecated: true` 的页、缺 `verified` 的页。有问题就改到零为止，不要为了通过检查删除内容。
2. 按文件类型分成几次提交（persona/candidates、workstreams、pages、删除 v1 文件），提交信息用 `migrate: …`。
3. 停下来交给用户审查 `git diff <原分支>...<迁移分支>`，同时附上报告：每类文件的数量变化、重命名与消歧的页面、归属拿不准的条目、未迁移的内容（拒绝列表、过期活动）及原因。
4. 合并时机与各台设备切换到 v2 由用户决定。

## 3. 配置与环境切换收尾

- **重写 `config.yaml`**：`config.yaml` 不在迁移范围内，切换到 v2 时在网页设置页重新填写或手改。v2 校验严格，v1 留下的未知键会使服务无法启动，常见的有：`server.host`（v2 始终监听全部地址、只服务私网来源，删除此键即可）、嵌入模型的 `provider`（嵌入模型只支持 OpenAI Embeddings 协议）、`models.reranker`、`language`、`backup`。
- **初始化原始对话仓（`raw/`）**：v2 新增独立的 `raw/` Git 仓库；在各设备切换时运行 `tacit init`（或按需加 `--raw-remote <地址>`）初始化缺失目录，已存在的 `memory/` 不会被覆盖。
- **清理客户端旧接线**：移除各客户端配置里的 v1 本地 HTTP MCP 条目（`http://127.0.0.1:18888/mcp`）以及旧版 `tacit-memory` / `tacit-remember` / `tacit-consolidate` Skill 链接。上下文文件中原有的 `<!-- tacit:begin ... -->` 托管区块会在 v2 服务启动后自动原位更新，区块外的手写内容保持不变。
- **清理旧目录残留（可选）**：确认 v2 正常运行后，可安全删除 `~/.tacit/` 下 v1 遗留的 `backups/`、`prompts/`、`bindings.json`、`access.json` 与 `.cache/`。
