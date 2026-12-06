# TacitMemory v2 — 检索、精排门控与上下文注入

## 目标

基于阶段 0 基准结论实现 v2 检索管线（Pages + Transcripts 分层配额召回、`[[wikilink]]` 与 `supersedes` 图扩展、`jev` 单次 17 选 1 传完整切块精排与门控、运行时降级）以及托管区块双维度过滤注入；完成后用新管线重跑 LongMemEval-S 与自有语料同口径子集双重回归复核。

## 非目标

- 不再保留 Reranker 模型、Reranker 配置或 `minRerankScore`。
- 不使用客户端 Hook 做会话中动态注入。
- 不做目录（`cwd`）到 Workstream 的自动匹配。
- 不将 Transcripts 或 `candidates.md` 待审候选注入到上下文文件。

---

## 决策

### 1. 统一派生索引与切块策略
- 本机 `~/.tacit/cache/index.db` 索引两类内容：
  - **Pages**：短页（正文 ≤ 2000 字）按自然小节或整页索引不强行切碎；超长小节按约 1200–1500 字自然边界切块。
  - **Transcripts**：按轮次窗口约 **1200–1500 字**切块（长单轮按自然边界切分不丢内容，相邻块保留短重叠）。
- 沿用 v1 的 FTS5 中文二字切分（`IndexText`）与按内容哈希缓存的本地向量扫描；向量同步在后台异步补全，同步完成前已就绪向量正常参与搜索。
- **增量更新来源**：`memory/` 与 `raw/` 的任何变更（服务写入、手改、拉取合并、原始采集）都触发对应文件的增量索引更新，无需手动 `reindex`。
- 关联图基于 Pages 正文 `[[wikilink]]` 与页头 `supersedes` 建立并落索引表（既支撑检索图扩展，也为后续 Web 反向链接查询提供数据源）。

### 2. Top-8 + Top-8 分层配额与图扩展
- 检索范围默认覆盖 `Pages + Transcripts`，支持 `--scope all|pages|raw`、`--tag <tag>`、`--type <type>` 过滤（指定 `--tag`/`--type` 时仅检索 Pages）。
- **分层独立初筛 + 简单配额合并（零魔数先验）**：
  - `scope=all` 时，**Pages 层与 Transcripts 层各自独立跑 FTS5（Top-30）+ 向量（Top-30）并各自 RRF（`k=60`）**，按来源去重分组（每篇 Page / 每场 Transcripts 会话保留最相关片段）。
  - 对 Pages 层种子页执行有界图扩展：
    - 若命中 `deprecated: true` 旧页，自动反向追踪并拉入其现行替代页（`supersedes` 指向该旧页的活跃页，不受 `--tag`/`--type` 过滤阻断）；
    - 有界 1 跳 `[[wikilink]]` 邻居扩展（遵守 `--tag`/`--type` 过滤），每个种子页最多扩展 2 个邻居。
    - **扩展页的排位**：现行替代页插在其废弃旧页**之前**；wikilink 邻居插在其种子页**之后**（已在列表中的页不重复）；扩展后的 Pages 列表仍受该层 8 个配额约束，超出部分从尾部截断。
  - **合并进入 Top-16 候选池**：`scope=all` 时取 **Top-8 Pages + Top-8 Transcripts**，若任一层不足 8 个则由另一层按 RRF 顺延补满 16 个；单一 `scope` 时直接取该层 Top-16。移除 v1 残余的 `0.90` 原始先验与精排后 tie-break 魔数。
- 若候选池为空（FTS5 与向量均 0 命中），**直接跳过 `jev` 调用**返回 `No relevant memory.`。

### 3. `jev` 单次 17 选 1 精排与门控（阶段 0 基准结论）
- 将合并后的前 16 个候选 + 选项 `none`（“都答不上”）拼成一道 `choice` 多选题发给 `jev`：
  - **必须传完整切块**（修正阶段 0 基准中截断到 600 字导致长对话误拒的问题）。
  - 决策模型单次请求超时放宽至 **15–20 秒**（并支持 1–2 次短重试，移除 v1 的 30 秒隐藏冷却状态机）。
  - 每个选项附带清晰来源标记：现行页标 `[page <slug>]`，废弃页标 `[page <slug> (deprecated)]`，原始记录标 `[raw <machine>/<client>/<YYYY-MM>/<session>]`。
- 判定与截断规则：
  - **整体弃答**：`P(none) >= 0.80`（`retrieval.abstainThreshold`，可配；经阶段 4 真实模型全量 chunk 回归从 `0.75` 调至 `0.80`）时，直接返回 `No relevant memory.`。
  - **单条保留**：当 `P(none) < 0.80` 时，保留所有 `P(o_i) >= 0.01`（内置）的候选，严格按 `jev` 概率降序取最多 `topK`（默认 5）条；若无任何条目达到 `0.01`，返回 `No relevant memory.`。
- **返回格式**：返回命中的**完整切块原文**（即发给 `jev` 的同一份文本，不截断、不另做摘要）而非整页；短页本身即一个切块，等同整页；不设额外输出字数预算，需要更少时由调用方传 `--limit`；Pages 显示 `slug`、`title`、`type`、`verified` 日期、废弃标注（附现行替代页 slug）与关联提示；Transcripts 明确标 `raw transcript`、日期与带行区间的完整 `raw:<id>#L<from>-<to>`（命中切块在规范化 JSONL 中的起止行号，可直接传给 `tacit raw show` 跳到该处深读）。

### 4. 运行时降级（可组合）
- 虽然 `embedding` 与 `jev` 为启动必填配置，但运行时若临时遇到外部故障：
  - `jev` 断网/限流/超时/报错 → 自动退回融合顺序（Top-`topK`，Pages 在前）、不做弃答门控，并在结果末尾标注 `Note: unranked (decision model unavailable).`。
  - `embedding` 临时不可用 → 自动退回纯 FTS5 检索并标注 `Note: full-text only (embedding model unavailable).`。
  - 两者同时不可用 → 两者自然叠加（纯 FTS5 顺序返回 Top-`topK`，同时输出两条降级提示，退出码仍为 `0`）。

### 5. 上下文托管区块注入
- 服务根据 `config.yaml` 中配置的每个客户端（`name` + `contextFile`）分别渲染受管区块（`<!-- tacit:begin ... -->` 到 `<!-- tacit:end -->`），区块外用户手写内容字节级保留；文件不存在时自动创建。
- 区块固定包含（全英文结构词与内置固定文案）：
  1. 当前机器行（`Machine: <name> — <description>`）。
  2. 过滤后的 **Persona**：按 `ActiveTags = { currentMachine, currentClient }` 过滤全局 `Must` / `Defaults` / `About me` / `Capabilities` 条目（输出时剥离已匹配的 `{...}` 前缀）；以及领域触发器索引（每行 `<domain>: <Trigger>`，引导按需运行 **`tacit rules show <domain> --client <currentClient>`**；若某 Domain 下所有条目均被过滤为空，则省略该 Domain 行）。
  3. 仅 `status: active` 的 **Workstreams** 单行索引（每条一行 `<slug>: <summary>`，引导切入某主线时运行 `tacit ws show <slug>`）。
  4. 简短原则与 CLI 入口：
     - 查证原则：能通过文件/命令/工具直接查证的事实，先查证再动手；
     - 写入时机：被纠正时先问一次再写 Persona、工作告一段落更新 Workstream、值得留存的决策/教训/参考写 Page、用户明确说记住时当场写；
     - 高频读命令一行速查：`tacit search <query>`、`tacit ws show <name>`、`tacit rules show <domain> --client <currentClient>`；写入或不确定用法前先运行 `tacit guide`。
  - 待确认候选不写入托管区块（由 `tacit status`、`tacit review` 及后续 Web 概览页展示）。
- 触发时机：服务启动时，以及 `memory/persona.md` 或 `memory/workstreams/*.md` 发生任何来源的变动（服务写入、手改、拉取合并）时自动重新渲染；**仅当渲染结果与文件中现有区块不同时才写文件**。

---

## 验收标准

1. **弃答与精确返回**：无相关记录查询（`P(none) = 0.88`）或 `P(none) = 0.40` 但所有选项均 `< 0.01` -> 返回 `No relevant memory.`；多跳正例（`P(none) = 0.02`，主结果 `0.94`，次结果 `0.03`，其余 `0.00`）-> 返回两条完整切块原文按概率降序并附 `verified` 日期；初筛 0 命中 -> 不调用 `jev`，直接返回 `No relevant memory.`。
2. **完整切块传给 `jev`**：一段 1200 字的原始对话切块，关键事实在第 900–1200 字 -> 发往 `jev` 的选项文本完整包含该事实（未被 600 字截断），检索正确命中。
3. **阶段 4 双回归复核**：使用新管线（Top-8+Top-8 配额 + 完整切块 + `wikilink`/`supersedes` 扩展）同时重跑：
   - **结构变化说明**：阶段 0 的 B 组使用单一融合池（原始记录 RRF 分 × 0.90），未测过 Top-8+Top-8 配额，本次回归即为对新结构的首次验证；所有指标在 `none` 阈值 **0.75 与 0.80 两个点**同时报告（阶段 0 扫描点不含 0.75）。
   - **LongMemEval-S 80 题**：相较阶段 0 的 600 字截断基线（`none<0.80` 误拒率 18.0%、`Recall@5` 78.2%）验证误拒率下降且召回不退化；
   - **自有语料同口径子集**（剔除已删除的 v1 `recent/` 活动/周月汇总旧题，保留全部 Pages + 10 原始对话题 + 全部 19 道负例）：与阶段 0 B 组在**同一子集**上的指标（`Recall@5`、`Hit@1`、`MRR`、误拒率、弃答准确率）1:1 对比，确认没有退化；
   - 将两套对比结果一并向用户汇报。任一指标明显退化时停下来汇报。
4. **Top-8+Top-8 配额与图扩展**：
   - 在含 500+ 条同关键词原始切块与 1 篇精选 Page 的语料中搜索 -> 精选 Page 稳进 Top-16 候选并排在首位；
   - 查询命中 `deprecated: true` 旧 Page 的旧术语 -> 反向追踪自动拉入其 `supersedes` 现行替代页，输出中旧页标注 `deprecated` 与替代页 slug；
   - 查询命中包含 `[[linked-page]]` 的种子页 -> 1 跳扩展能把 `linked-page` 拉入候选池。
5. **运行时降级组合**：
   - 仅 `jev` 返回 503 -> 返回融合 Top-5 并标注 `unranked`，退出码 `0`；
   - 仅 `embedding` 返回 503 -> 纯 FTS5 + `jev` 精排，并标注 `full-text only`，退出码 `0`；
   - 两者同时返回 503 -> 纯 FTS5 Top-5 并同时标注两条提示，退出码 `0`。
6. **托管区块双维度过滤与空领域隐藏**：`persona.md` 含 `{workstation}`、`{server-box}`、`{omp}`、`{workstation,claude|omp}`、无标签条目，以及仅含 `{server-box}` 条目的 `Domain: linux-only`；在 `workstation` 上分别配置 `omp` 和 `claude` -> `omp` 文件含无标签 + `{workstation}` + `{omp}` + `{workstation,claude|omp}`，不含 `{server-box}` 且不列出 `linux-only` 触发器，引导命令带 `--client omp`；`claude` 文件不含 `{omp}`、含 `{workstation,claude|omp}`、引导命令带 `--client claude`；区块外手写内容字节级保留，`paused`/`done` 主线与 `candidates.md` 候选均不出现。

## 停止条件

- 若 LongMemEval 完整切块重跑后发现 16 × 1200–1500 字触发 `jev` 上下文长度上限或延迟显著恶化（如平均 > 2.5s），或自有语料回归中任一指标相对阶段 0 B 组同口径基线明显退化，停下向用户汇报实测数据后再决定下一步。
- 若发现 `jev` 阈值 `0.75` 在完整切块下不再是最优平衡点，停下展示扫描曲线请用户拍板是否微调默认值。
