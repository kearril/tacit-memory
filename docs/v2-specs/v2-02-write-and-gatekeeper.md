# TacitMemory v2 — 写入行为、`jev` 1 步守门员与确认流

## 目标

定义主会话通过现代 Noun-Verb CLI 向 Persona / Workstreams / Pages 写入时的把关分级、凭据硬拦截、`jev` 1 步查重报警守门员（将改写决策权留给主会话大模型，杜绝静默丢正文与误废弃）以及 Persona 候选审阅流。

## 非目标

- 不做后台自动抽取器或定时整理报告。
- 不做“未配置 `jev` 的降级写入模式”（`jev` 在 v2 为必填模型）。
- 不由服务端自动把 `page new` 静默改写为 `corroborate` 或自动给旧页标 `deprecated: true`。
- 不允许任何写入 CLI 硬删除既有记忆文件或 Persona 规则（删除旧 Persona 规则直接手改 `persona.md`）。

---

## 决策

### 1. 写入把关分级与各层操作语义
- **Persona**：
  - `tacit rules add` 默认写入 `candidates.md` 待审阅，**只有用户当场同意后**才传 `--confirmed` 直写进 `persona.md`。
  - 修改或删除已有 `persona.md` 规则由用户直接编辑白盒文件（服务通过文件监听自动同步托管区块）；不提供 CLI 按码修改/删除。
  - 候选条目通过 `tacit review approve <n...>`（1-based 序号，支持一次传多个序号）移入 `persona.md`，通过 `tacit review reject <n...>` 从 `candidates.md` 移除。
- **Workstreams**：
  - 主会话通过 `tacit ws set`、`tacit ws log`、`tacit ws status` 更新主线；新建主线与修改 `Conventions` 须先征求用户同意（由 `tacit guide` 与托管区块规则约束，服务端不另建审批队列）。
  - 目标 `workstreams/<name>.md` 不存在时自动创建 4 节模板骨架（默认 `status: active`）。
  - `tacit ws set <name> --section <Section>` **替换**该小节正文（支持标准 4 节或任意自定义小节名）；`tacit ws log <name>` **追加**交接行（多行按非空行逐条追加），每条自动补齐 `YYYY-MM-DD (<machine>): ` 前缀并截断保留最近 **10 条**（旧行留 Git 历史）；`tacit ws status <name> <active|paused|done>` 仅改状态不读正文。
- **Pages**（永不硬删除，4 个独立写动词）：
  - `tacit page new <slug>`：创建新页面（`--type` 与 `--title` 必填，需正文）；若 `<slug>` 已存在直接拒绝并提示改用 `update` / `corroborate` / `supersede`（永不静默覆盖）。经过 `jev` 1 步守门员检查。
  - `tacit page update <slug>`：目标页须已存在；默认**替换**整页正文（或指定 `--section <name>` 时替换该小节），传 **`--append`** 时显式追加（不再按 `type` 暗中改变行为）；`--tags` 与 `--sources` 以并集追加；自动刷新 `verified`。
  - `tacit page corroborate <slug>`：目标页须已存在；不读正文；向 `## Sources` 追加去重来源（若提供 `--sources`）并刷新 `verified` 为当天。
  - `tacit page supersede <new-slug> <old-slug>`：`<old-slug>` 必须存在（否则前置拒写）；在**单次原子 Git 提交**中同时创建/更新 `<new-slug>`（页头写入 `supersedes: [<old-slug>]`）并将 `<old-slug>` 标为 `deprecated: true`。

### 2. 凭据硬检测与显式豁免
- 所有写入 `memory/` 的内容落盘前必须经过凭据检测；命中疑似明文密钥/私钥/账密时**拒绝写入**并说明命中的凭据类型。
- `--force` **仅跳过 `jev` 查重报警，绝不跳过凭据检测**。若 `reference` 页面等确需记录合法示例/哈希而被误拦，必须使用独立的显式开关 `--confirm-no-secret`。

### 3. `jev` 1 步查重守门员（服务端）
- **触发时机**：执行 `tacit page new` 或 `tacit rules add` 时触发；`page update`、`page corroborate`、`page supersede` 或显式传入 `--force` 时跳过。
- **相似候选检索**：
  - Page：检索未废弃（`deprecated != true`）Pages 中与待写内容最相似的 Top-5 候选（向量 + FTS5 融合）。
  - Persona：检索同作用域（同 Global 或同 Domain）的 `persona.md` + `candidates.md` 中 Top-5 候选；若新旧条目的 `{expr}` 适用前缀互不相交（如 `{workstation}` 与 `{server-box}`），排除不比较。
  - 若嵌入模型临时不可用，退回纯 FTS5 检索相似候选；若无任何相似候选，直接视为全新内容写入。
- **1 步确定性判定（零静默改写，决策权归主会话大模型）**：
  - 向 `jev` 发起 **1 次** `choice`（`o1..oK` 候选 + `none`）：“这条新记忆是否与以下已有条目重复、高度重叠或冲突？”
  - 下文 `0.50` 已经第 5 节真实 `jev` 标定固化（32 例 Page + Rule：16 例真重复/冲突 `P(none)` 全部 ≤ `0.03`，`0.50` 下漏放率 0%、独立项误拦率 6.2%，原初值 `0.75` 误拦率 37.5%）。
  - **`P(none) >= 0.50`**（内置阈值）→ 确定为全新内容，直接写入。
  - **`P(none) < 0.50`** → **拦住本次新建（不落盘、不丢弃任何文本）**，返回按概率排序的相似旧条目列表（Page 返回 `slug`、`title`、摘要片段；Persona 返回所属节与原文），提示主会话自行决定改用 `tacit page update` / `corroborate` / `supersede`，或确认属于独立主题后带 `--force` 重试。
- **运行时 `jev` 不可用（断网/限流/超时/5xx）**：
  - 不静默盲写，直接中止写入并返回明确错误提示稍后重试（或主会话核对后带 `--force` 写入）。

### 4. 原子写入与自动维护
- 每次成功写入在服务写锁保护下执行：开启记忆库同步时先拉取（失败不阻塞，离线照常本地提交；冲突重放规则见 `v2-01` §5）→ 校验与守门 → 写文件 → **单次原子 Git 提交**（单页或 `supersede` 双页共一次 commit）→ 增量同步本地派生索引 → 触发托管区块刷新与后台异步推送。
- `page new` / `page update` / `page corroborate` / `page supersede` 自动将目标页头 `verified` 刷新为当天日期（`YYYY-MM-DD`）；不覆盖用户手工编辑的文件。

### 5. 守门员阈值重新标定
- 实现 1 步守门员后、进入阶段 4 前，构造一组小型标定集（可从自有语料与迁移前 v1 页面中选取）：
  - **真重复/冲突对**：同一事实换说法、旧决定被新决定推翻、同一规则不同措辞；
  - **非重复对**：同主题不同事实、同关键词不同领域、同主线不同决策。
- 对每对记录 `jev` 的 `P(none)`，扫描阈值并**同时报告两个方向**：误拦率（非重复被拦）与漏放率（真重复被放行）。
- 向用户展示扫描曲线与推荐值，**由用户拍板**后写入内置常量；不为此新增配置键。

---

## 验收标准

1. 写入含 `sk-...` 或 PEM 私钥块的正文到 Page / Workstream / Persona（即使附带 `--force`）-> 拒绝写入，目标文件与 Git 历史无变更；对合法示例附带 `--confirm-no-secret` -> 正常写入。
2. `tacit page new existing-slug ...`（slug 已存在）-> 拒绝写入并提示改用 `update`/`corroborate`/`supersede`，不覆盖原文件。
3. `tacit page update existing-slug --body "new text"` -> 替换正文并刷新 `verified`；加 `--append` -> 保留旧正文并追加新内容（对 `lesson`/`decision`/`reference` 行为一致）。
4. `tacit page corroborate existing-slug --sources raw:box/omp/2026-12/s1`（无正文输入）-> 正常执行不阻塞，刷新 `verified` 并去重追加来源。
5. 1 步守门员（通过决策模型测试替身）：
   - `P(none) = 0.88 >= 0.50` -> 仅 1 次 `jev` 调用，直接新建成功。
   - `P(none) = 0.15 < 0.50`（指向 `old-page`）-> 拒绝新建、磁盘无新文件、旧文件未被静默改写，输出列出 `old-page` 标题与片段及后续建议命令；主会话带 `--force` 重试 -> 成功新建。
   - Persona `{workstation}` 规则与 `{server-box}` 规则 -> 互不触发查重拦截。
6. 写入时 `jev` 端点返回 HTTP 503 或超时 -> 写入中止并报错，磁盘无半成品文件；嵌入端点临时不可用但 FTS5 召回候选时 -> 仍正常执行 `jev` 守门。
7. 连续向 `workstreams/my-app.md` 追加 12 条 `tacit ws log my-app --body "..."` -> 文件内 `## Log` 恰好保留最新 10 行且每行带 `YYYY-MM-DD (<machine>): ` 前缀，Git 日志保留全部 12 次提交；`tacit ws status my-app done` 不读正文直接更新状态。
8. `tacit rules add --section defaults --body "..."` -> 写入 `candidates.md`，托管区块中不出现；`tacit review list` 显示编号 `1`；`tacit review approve 1` -> 移入 `persona.md` 对应节并立刻出现在重渲染后的托管区块中；`tacit review reject 1` -> 从 `candidates.md` 删除。
9. `tacit page supersede new-dec missing-slug ...` -> 前置拒写，不创建孤立新页；`old-slug` 存在时单次提交完成两文件变更（新页含 `supersedes`，旧页标 `deprecated: true` 且文件不被删除）。

## 停止条件

- 第 5 节标定完成后停下，向用户展示误拦率/漏放率扫描曲线与推荐阈值，获批后再固化。
- 若标定后实测仍对明显不相关的页面误拦频繁，或真重复漏放明显，停下汇报分布数据并商定调整。
