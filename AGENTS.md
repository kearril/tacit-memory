# AGENTS.md

`TacitMemory` 是一个跨客户端通用的个人记忆系统（.NET 11 + Bun/React Web 界面）。

## 1. 文档导航

| 文档 | 内容 | 动手前读 |
| :--- | :--- | :--- |
| `docs/design.md` | 系统行为：记忆分层、读写检索整理规则、Web 界面与安全边界 | 改动记忆行为、规则或界面功能 |
| `docs/decisions.md` | 当前有效的设计决定、理由与未选方案 | 改动会推翻或绕开既有决定 |
| `docs/configuration.md` | 环境变量、`config.yaml` 配置项与提示词文档规则 | 改动配置项或提示词校验 |
| `docs/memory-files.md` | 记忆仓库目录结构与 Markdown 文件格式 | 改动文件读写或解析格式 |
| `docs/operations.md` | 备份恢复、Git 同步、日志、排障与发布打包 | 改动运维行为或发布脚本 |
| `docs/development.md` | 代码地图、测试接缝、提示词/UI 约束与易混术语速查 | 改动模块、提示词、Web 界面、测试或公开文案 |
| `docs/benchmarks.md` | 检索召回与索引性能基准用法、语料口径与基线 | 改动基准工具、内置语料或更新基线 |

管理 API 以 `/api/openapi.json`（快照 `web/openapi.json`）为准，CLI 用法以 `tacit --help` 为准，MCP 工具说明以 `tacit show tools` 为准，不另写重复文档。

## 2. 验证命令

默认只运行与当前改动直接关联的定向测试，不自动跑全量测试：

```bash
dotnet test tests/TacitMemory.Core.Tests                  # 按需替换为 Host.Tests / Cli.Tests
dotnet format --verify-no-changes TacitMemory.slnx        # .NET 格式检查
cd web && bun run check                                   # 前端类型、ESLint、Prettier、Vitest 与构建
```

- 改动管理 API 契约后，更新并验证 OpenAPI 快照：
  `TACIT_UPDATE_OPENAPI=1 dotnet test tests/TacitMemory.Host.Tests --filter "FullyQualifiedName~OpenApiTests"`
- 裁剪发行包冒烟验证：`build/smoke.sh <发布目录>`；macOS 首次跑 Host/CLI 测试需添加 `127.0.0.2` 回环别名（详见 `docs/development.md`）。

## 3. 开发与提交规范

- **深模块边界**：`TacitMemory.Core` 仅公开门面 `Tacit`、`MemoryService` 及其子门面、契约类型与 `Localized`，其余保持 `internal`；`Host` 与 `Cli` 只调 `Core` 公开接口，`Cli` 引用 `Host` 仅用于挂载端点、工具目录、管理 API 契约与 `HostMessages`。v2 过渡期例外：v2 的 `TacitService`、`TacitHost`/`TacitApi` 与 CLI 经 `InternalsVisibleTo` 直接使用 `Core` 的 v2 内部类型，`Host` 同样对 CLI（程序集 `tacit`）开放内部类型，CLI 用 `TacitHost`、`TacitApi.Json` 与 API 契约记录；阶段 7 删除 v1 后再收敛为公开契约。
- **语言与文风**：代码注释用英文；`README.md` 用英文，`README.zh-CN.md` 与 `docs/` 用简体中文，`CHANGELOG.md` 中英双语。公开文档、界面 i18n 与内置提示词使用客观克制的书面技术语言，判断三档统一写作「确定 / 不确定 / 否定」，核心术语以 `docs/development.md`「易混术语速查」为准。
- **示例去个人化**：公开文档、源码注释、内置示例与测试夹具不得出现个人主机名、内网地址、私人路径或个人项目名，统一用通用虚构示例（如 `my-app`、`db-migration`、`dev-box`、`workstation`）。
- **前端目标**：Web 界面面向现代桌面浏览器（Baseline Newly Available），不引入重量级 polyfill。
- **同步文档**：合入 `main` 前同步更新受影响的 `docs/` 文档；推翻既有决定时就地改写 `docs/decisions.md`，不保留取代链。文档只保留代码里重建不出来的理由、规则与地图。
- **提交与合并**：遵循 Conventional Commits（`<type>(<scope>): <summary>`），提交信息须自解释；特性分支合入 `main` 采用 `git merge --no-ff`，合并提交写作 `chore(merge): <summary>`。
