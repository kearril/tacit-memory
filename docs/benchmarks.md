# TacitMemory 检索与性能基准测试

仓库内置了独立的基准测试控制台工具 `benchmarks/TacitMemory.Benchmarks` 与脱敏语料 `benchmarks/corpus/`，用于量化评测本地检索索引性能与不同辅助模型组合的召回质量。该工具仅面向开发调优与模型选型，不包含在预编译发行包内，也不随 `dotnet test` 自动执行。

## 1. 两种评测模式

- **`perf`（索引与本地检索性能）**：按指定规模（默认约 `500` / `2000` / `10000` 个切块，`1024` 维向量）确定性生成合成 Pages 与原始对话，用进程内即时应答的模型替身，测量冷建同步（`SyncCold`）、无变更增量同步（`SyncInc`）、Pages 层 `FTS5` 全文检索、全文加向量的混合检索（`Hybrid`）与完整 v2 检索管线（双层检索、图扩展、16 选 1 决策，`EndToEnd`）的 P50/P95 延迟及托管堆分配。
- **`regress`（召回与弃答回归）**：用真实嵌入模型与决策模型跑服务所用的同一段检索代码（`MemorySearch`），输出 `Recall@5`、`Hit@1`、`All@5`、`MRR`、正例误拒率与负例弃答率，并按类别拆分。三个数据集，默认全跑：
  - `own`：内置语料 `benchmarks/corpus/`，开跑前按 v2 格式校验，页头或查询目标不合规时直接报错退出。
  - `longmemeval`：LongMemEval-S，每题的 haystack 会话写成 `raw/lme/user/<YYYY-MM>/<session>.jsonl` 后单独建索引，只检索 Transcripts 层，答案会话即目标，弃答题即负例。默认读 `--datasets-dir`（默认 `benchmarks/.cache/datasets/`）下的全量 500 题 `longmemeval_s_cleaned.json`（取自 Hugging Face 数据集 `xiaowu0162/longmemeval-cleaned`），`--longmemeval-file` 可换成同格式的抽样文件。数据文件不入库，字段与 LongMemEval 原始数据一致（`question_id`、`question_type`、`question`、`answer_session_ids`、`haystack_session_ids`、`haystack_dates`、`haystack_sessions`；原版以 `question_id` 结尾 `_abs` 标记弃答题，抽样文件也兼容显式布尔字段 `is_abstention`）。全量去重后的嵌入与推理在本机 0.6B 嵌入模型上冷缓存约需 1–2 小时。
  - `locomo`：LoCoMo（`locomo10.json`，取自 GitHub `snap-research/locomo`，放在 `--datasets-dir`）。10 段长对话各为一个 haystack，同一对话的问题共用一份索引；每个 session 写成 `raw/locomo/<对话>/<YYYY-MM>/s<n>.jsonl`，发言以说话人名为角色，分享的图片以其描述代入正文；题目 `evidence`（`D<session>:<turn>`）所在的 session 即目标，按 session 计分。类别按 LoCoMo 论文编号命名（1 multi-hop、2 temporal、3 open-domain、4 single-hop、5 adversarial）。对抗题（adversarial）把一人的经历安到另一人头上，证据仍在对话中，按正例计入单独类别；LoCoMo 因此没有负例，只测召回与排序，弃答看 `own` 与 `longmemeval`。没有可用 evidence 的 4 题跳过。
  - 模型响应按请求缓存在 `benchmarks/.cache/model-cache.db`（已忽略提交），`--no-cache` 强制直连。`--abstain` 可给多个弃答阈值（默认 `0.8,0.85`），同一批检索逐个阈值复跑；缓存命中时不再调用模型，因此标定阈值几乎没有额外开销。`--baseline` 指定上次保存的 `regress` 报告，逐项打印差值。`--no-cache` 时每个阈值都会重新调用模型，各阈值之间的答案可能不同。
  - 决策请求与服务一样每次限时 15 秒，超时算作模型不可用；模型调用失败时该次检索按服务的降级路径继续（报告里记下 note，stderr 打印原因），不中断整轮。结束时打印未命中缓存的决策调用平均耗时，对照 v2-03 停止条件（平均超过 2.5 秒）。
  - 与阶段 0 B 组对比（v2-03 验收 3）：阶段 0 的报告格式不同，不能直接作为 `--baseline`，需手工对照。同口径子集是阶段 0 自有语料去掉 `para-07`、`bi-06`、`filt-02`、`filt-03`、`filt-04`、`temp-06` 至 `temp-10` 这 10 题后的 92 题（题号不变）。另有两处结构差异，汇报时一并说明：v2 页面没有 `aliases`；原始对话改用服务的切块器，选项只标月份，不再带具体会话日期。

阶段 0 的 A0/A/B 方案对比（`v2-eval`，含 Reranker 组）已完成使命并删除，结论见 `docs/v2-specs/v2-03-retrieval-and-injection.md`。

## 2. 常用命令

```bash
# 运行本地索引与检索性能压测（建议 Release 构建）
dotnet run -c Release --project benchmarks/TacitMemory.Benchmarks -- perf

# 复用本机 config.yaml 中的两个模型（只读取 models 一节，不打开记忆仓库），扫三个弃答阈值。
# 配置须为 v2 格式：v1 留下的未知键会被拒绝，此时可把 models 一节抄到临时文件再传入
dotnet run -c Release --project benchmarks/TacitMemory.Benchmarks -- regress \
  --from-config ~/.tacit/config.yaml --abstain 0.6,0.75,0.9

# 只跑内置语料，与上次结果对比
dotnet run -c Release --project benchmarks/TacitMemory.Benchmarks -- regress \
  --from-config ~/.tacit/config.yaml --datasets own \
  --baseline benchmarks/results/baseline.json --save benchmarks/results/candidate.json
```

完整命令行参数以 `dotnet run --project benchmarks/TacitMemory.Benchmarks -- --help` 为准。

## 3. 内置语料设计

`benchmarks/corpus/` 为完全脱敏、中文为主并混有英文技术术语与代码标识的 v2 语料：`pages/` 下 38 篇 Pages（含 4 组 `supersedes` 演进链，被取代的旧页标 `deprecated: true`，页间以 `[[slug]]` 互链），`raw/` 下 6 段原始对话，`queries.yaml` 92 条查询。查询的 `targets` 写 `page: <slug>` 或 `raw: <machine>/<client>/<YYYY-MM>/<session>`，没有目标的为负例；可选 `tag` 与 `scope: pages|raw` 收窄检索。

语料由 v1 语料转换而来：`aliases` 删去，`related` 改为正文 wikilink，`## Overturned` 小节改为 `deprecated` 页头；只指向活动流水与周/月汇总的 10 条查询随 `recent/` 一起删除。转换后各类别：

| 类别 | 数量 | 评测目标 |
| :--- | ---: | :--- |
| `exact-code` | 8 | 错误码、配置键、CLI 参数与代码标识的精确词面召回 |
| `paraphrase-zh` | 8 | 口语化中文改写与弱词面重叠下的语义召回 |
| `bilingual` | 7 | 纯英文与中英混排提问对中文 Pages 的跨语言召回 |
| `cross-field` | 5 | 标题与小节正文跨字段组合匹配 |
| `filtered` | 2 | `tag` 与 `scope` 收窄后的命中 |
| `distractor` | 10 | 同主题高混淆近邻页之间的排序区分 |
| `temporal` | 5 | 跨月演进、已废止决策与历史原因追溯 |
| `current-state` | 6 | 泛化现状提问下现行替代页须压过已废止旧页 |
| `activity-vs-page` | 4 | 原为细节页对单行活动记录；现只检验细节页命中 |
| `graph-hop` | 4 | 借助 `supersedes` 与 wikilink 跨页召回演进链与因果页 |
| `multi-hop` | 6 | 需同时召回两篇关联页的复合问题（检验 `All@5`） |
| `raw-only` | 6 | 只记在原始对话里的细节 |
| `c-vs-raw` | 2 | Pages 与原始对话都有记录时 Pages 排在前面 |
| `negative` | 17 | 仓库未记录的主题与同技术栈近邻陷阱（检验误召回与弃答） |
| `raw-negative` | 2 | 原始对话风格的未记录提问 |

## 4. 参考基线

以下基线测自 v2 后端实现（Apple Silicon macOS，Release 构建，嵌入模型 `qwen3-embedding-0.6b`，决策模型 `jev-latest`）。

### 索引与检索性能（`perf`，1024 维，warmup=5，iterations=30）

| 切块规模 | 冷建 `SyncCold` | 增量 `SyncInc` | `FTS5` P50 / P95（分配） | `Hybrid` P50 / P95（分配） | `EndToEnd` P50 / P95（分配） |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 500 | 139.1 ms | 6.8 ms | 0.24 / 0.36 ms（54.9 KB） | 1.32 / 1.55 ms（1.16 MB） | 5.12 / 6.57 ms（2.85 MB） |
| 2000 | 471.5 ms | 30.1 ms | 0.48 / 1.21 ms（55.1 KB） | 4.91 / 6.36 ms（4.35 MB） | 22.88 / 29.35 ms（9.28 MB） |
| 10000 | 2493.9 ms | 135.5 ms | 1.89 / 6.05 ms（55.1 KB） | 22.64 / 26.94 ms（21.72 MB） | 133.98 / 202.47 ms（44.19 MB） |

### 召回与弃答回归（`regress`）

以下三套全量数据测于 2026-12-10（同口径复用响应缓存、各题各阈值共用同一决策回答；新增 488 次云端决策调用平均 240 ms，`longmemeval` 仅 `0.70` 首轮出现 1 次 15 秒超时降级，后续阈值均正常完成）。

| 数据集 | 样本规模 | `abstain` | `Recall@5` | `Hit@1` | `All@5` | `MRR` | 正例误拒 | 负例弃答 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `own` | 92 题（73 正 / 19 负） | 0.70 | 99.3% | 100.0% | 98.6% | 1.000 | 0.0% | 94.7% |
| `own` | 92 题（73 正 / 19 负） | 0.75 | 99.3% | 100.0% | 98.6% | 1.000 | 0.0% | 94.7% |
| `own` | 92 题（73 正 / 19 负） | 0.80 | 99.3% | 100.0% | 98.6% | 1.000 | 0.0% | 94.7% |
| `own` | 92 题（73 正 / 19 负） | **0.85（默认）** | **99.3%** | **100.0%** | **98.6%** | **1.000** | **0.0%** | **89.5%** |
| `own` | 92 题（73 正 / 19 负） | 0.90 | 99.3% | 100.0% | 98.6% | 1.000 | 0.0% | 89.5% |
| `longmemeval` | 487 题（458 正 / 29 负，13 题会话 ID 碰撞跳过） | 0.70 | 77.0% | 83.0% | 68.8% | 0.834 | 15.5% | 69.0% |
| `longmemeval` | 487 题（458 正 / 29 负，13 题会话 ID 碰撞跳过） | 0.75 | 79.0% | 84.7% | 70.7% | 0.852 | 13.8% | 69.0% |
| `longmemeval` | 487 题（458 正 / 29 负，13 题会话 ID 碰撞跳过） | 0.80 | 80.9% | 86.7% | 72.7% | 0.872 | 11.8% | 65.5% |
| `longmemeval` | 487 题（458 正 / 29 负，13 题会话 ID 碰撞跳过） | **0.85（默认）** | **83.2%** | **88.4%** | **74.7%** | **0.893** | **9.4%** | **65.5%** |
| `longmemeval` | 487 题（458 正 / 29 负，13 题会话 ID 碰撞跳过） | 0.90 | 84.9% | 90.4% | 76.2% | 0.912 | 7.4% | 55.2% |
| `locomo` | 1982 题（全为正例，含 446 对抗题） | 0.70 | 81.2% | 77.6% | 76.8% | 0.809 | 11.9% | — |
| `locomo` | 1982 题（全为正例，含 446 对抗题） | 0.75 | 82.8% | 78.9% | 78.3% | 0.823 | 10.2% | — |
| `locomo` | 1982 题（全为正例，含 446 对抗题） | 0.80 | 84.4% | 80.2% | 79.9% | 0.837 | 8.4% | — |
| `locomo` | 1982 题（全为正例，含 446 对抗题） | **0.85（默认）** | **86.1%** | **81.5%** | **81.6%** | **0.852** | **6.6%** | — |
| `locomo` | 1982 题（全为正例，含 446 对抗题） | 0.90 | 87.4% | 82.8% | 82.8% | 0.865 | 4.9% | — |

#### LongMemEval-S 按类别拆解（`abstain` 0.85）

「命中」指至少一个目标 session 进入前 5，「漏检」指返回了结果但不含目标，「拒答」指什么都没返回。

| 类别 | 题数 | `Recall@5` | `Hit@1` | 命中 | 漏检 | 拒答 | 多目标题占比 |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `single-session-assistant` | 55 | 98.2% | 96.4% | 98.2% | 0.0% | 1.8% | 0% |
| `single-session-user` | 61 | 90.2% | 88.5% | 90.2% | 0.0% | 9.8% | 0% |
| `single-session-preference` | 29 | 86.2% | 82.8% | 86.2% | 3.4% | 10.3% | 0% |
| `knowledge-update` | 70 | 83.6% | 94.3% | 95.7% | 0.0% | 4.3% | 100% |
| `multi-session` | 118 | 80.0% | 90.7% | 90.7% | 0.8% | 8.5% | 100% |
| `temporal-reasoning` | 125 | 75.3% | 80.8% | 84.0% | 0.0% | 16.0% | 84% |
| `abstention`（负例） | 29 | — | — | — | — | 65.5% | — |

#### LoCoMo 按类别拆解（`abstain` 0.85）

| 类别 | 题数 | `Recall@5` | 命中 | 漏检 | 拒答 | 多目标题占比 |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: |
| `single-hop` | 841 | 96.4% | 96.4% | 2.9% | 0.7% | 0% |
| `temporal` | 321 | 92.9% | 93.8% | 2.5% | 3.7% | 9% |
| `multi-hop` | 282 | 72.4% | 96.1% | 2.1% | 1.8% | 96% |
| `open-domain` | 92 | 64.4% | 77.2% | 17.4% | 5.4% | 37% |
| `adversarial` | 446 | 74.7% | 74.7% | 2.5% | 22.9% | 0% |

解读：
- **底层召回极少漏检**：LongMemEval-S 458 道正例中，返回结果但未命中目标的仅 2 题（0.4%），其中 4 个类别漏检率为 0.0%。
- **时间推理题失分源于日期粒度与多目标**：`temporal-reasoning` 多问跨会话相隔天数/周数，而原始对话切块选项只标月份不带具体日期，决策模型在缺少精确日期时倾向保守拒答（16.0%）；只要未拒答，命中率达到 100%。
- **多目标题口径差异**：`knowledge-update`、`multi-session` 与 LoCoMo `multi-hop` 绝大多数为多目标题，`Recall@5` 要求全部目标会话齐聚前 5，而决策模型平均只保留相关度最高的几条（LoCoMo `multi-hop` 平均返回 3.7 个 session）；至少命中一个目标会话的比例在 90.7%–96.1%，Agent 可顺着线索继续查阅。
- **LoCoMo `adversarial` 与 `open-domain`**：对抗题把一人的经历安到另一人头上，失分主要来自决策模型按预期判为「记忆里没有」而拒答（22.9%，漏检仅 2.5%）；`open-domain` 依赖跨句推断（漏检 17.4%），题量小暂不针对优化。
- **默认阈值定在 `0.85`**：相对 `0.80`，`0.85` 在 LongMemEval-S 上保持负例弃答率不变（65.5%）并精准救回 11 道正例（全部命中目标，其中 7 题为 `temporal-reasoning`），在 LoCoMo 非对抗正例上误拒降至 1.8%；代价仅是在 `own` 放过 1 道同技术栈近邻负例（弃答 94.7% → 89.5%）。在「Agent 按需检索并阅读摘要」的模式下，把灰色地带交给主力 Agent 裁决优于误拒返回空；而 `0.90` 会使 LongMemEval-S 负例弃答骤降至 55.2%，不再采用。
- 公开的 LongMemEval / LoCoMo 成绩多为 LLM 打分的端到端答题准确率，不是检索召回，不能与上表直接对比。
