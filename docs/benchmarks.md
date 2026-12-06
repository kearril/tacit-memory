# TacitMemory 检索与性能基准测试

仓库内置了独立的基准测试控制台工具 `benchmarks/TacitMemory.Benchmarks` 与脱敏语料 `benchmarks/corpus/`，用于量化评测本地检索索引性能与不同辅助模型组合的召回质量。该工具仅面向开发调优与模型选型，不包含在预编译发行包内，也不随 `dotnet test` 自动执行。

## 1. 两种评测模式

- **`perf`（索引与本地检索性能）**：按指定规模（默认约 `500` / `2000` / `10000` 个切块，`1024` 维向量）确定性生成合成 Pages 与原始对话，用进程内即时应答的模型替身，测量冷建同步（`SyncCold`）、无变更增量同步（`SyncInc`）、Pages 层 `FTS5` 全文检索、全文加向量的混合检索（`Hybrid`）与完整 v2 检索管线（双层检索、图扩展、16 选 1 决策，`EndToEnd`）的 P50/P95 延迟及托管堆分配。
- **`v2-eval`（阶段 0 检索方案对比）**：在 `t2` 与 LongMemEval-S 上对比 A0/A/B 三组检索与门控方案，是选定「jev 17 选 1 精排与门控」、移除 Reranker 的依据。它需要嵌入、重排与决策三个真实端点，模型响应缓存在 `benchmarks/.cache/`（已忽略提交）。

v1 的 `recall` 模式已随 v1 检索管线删除；在 v2 检索管线上复跑召回回归的命令另行补上。

## 2. 常用命令

```bash
# 运行本地索引与检索性能压测（建议 Release 构建）
dotnet run -c Release --project benchmarks/TacitMemory.Benchmarks -- perf

# 复用本机 config.yaml 中的模型端点（只读取 models 一节，不打开记忆仓库），重排端点另行指定
dotnet run -c Release --project benchmarks/TacitMemory.Benchmarks -- v2-eval \
  --from-config ~/.tacit/config.yaml \
  --reranker-url http://127.0.0.1:8082/v1/rerank --reranker-model my-reranker
```

完整命令行参数以 `dotnet run --project benchmarks/TacitMemory.Benchmarks -- --help` 为准。

## 3. 内置语料设计

`benchmarks/corpus/` 为完全脱敏的中文为主、混合英文技术术语与代码标识的语料库（38 篇细节页，含 4 条 `supersedes` 演进链、跨 4 个月的 47 条活动与 11 条周/月汇总、92 条查询，通过 `--strict-corpus` 零格式告警校验），覆盖 12 类检索场景。该语料仍为 v1 格式（活动流水、周/月汇总、`Overturned` 小节与 `related` 字段），转换到 v2 格式后用于召回回归：

| 类别 | 数量 | 评测目标 |
| :--- | ---: | :--- |
| `exact-code` | 8 | 错误码、配置键、CLI 参数与代码标识的精确词面召回 |
| `paraphrase-zh` | 9 | 口语化中文改写与弱词面重叠下的语义召回 |
| `bilingual` | 8 | 纯英文与中英混排提问对中文记忆页的跨语言召回 |
| `cross-field` | 5 | 标题与小节正文跨字段组合匹配 |
| `filtered` | 5 | `workstream`、`from`/`to`、`kind` 联合筛选与周汇总命中 |
| `distractor` | 10 | 同主线高混淆近邻页面间的精准排序区分 |
| `temporal` | 10 | 跨月演进、已推翻决策（`Overturned`）与历史原因追溯、历史活动/月汇总定位 |
| `current-state` | 6 | 泛化现状提问下现行替代页须压过旧版 `Overturned` 页与历史活动 |
| `activity-vs-page` | 4 | 通用检索中权威细节页须压过同主题单行活动记录 |
| `graph-hop` | 4 | 借助 `supersedes` 与 `related` 关联跨页召回演进链与因果页 |
| `multi-hop` | 6 | 需同时召回两篇关联细节页的复合问题（检验 `All@5`） |
| `negative` | 17 | 仓库未记录的主题与同技术栈近邻陷阱（检验误召回与拒答边界） |

## 4. 参考基线

v1 的性能与召回基线已不适用于 v2 的切块、双层检索与决策模型门控。v2 基线待在本地 Release 构建与真实模型上重新测量后补入。
