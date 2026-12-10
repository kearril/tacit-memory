# TacitMemory 运维指南

本文档涵盖日常运维操作：数据布局、双仓 Git 同步、原始对话采集、日志与索引维护、排障以及发布打包。CLI 用法见 `tacit --help` 与 `tacit guide`，配置项见 [`configuration.md`](configuration.md)。

## 1. 数据布局

`TACIT_HOME` 默认为 `~/.tacit`：

```text
~/.tacit/
├── config.yaml                 # 配置文件（修改后需重启：设置页「重启」或重启 tacit serve）
├── logs/                       # 按天滚动的服务日志（tacit-YYYYMMDD.log，保留 14 天）
├── state/                      # 本机运行状态（不进 Git 仓库）
│   ├── transcripts.json        # 原始会话采集水位线（输出路径、SHA-256、mtime）
│   ├── journal-memory.json     # 待推送的服务写入日志（用于冲突自动重放）
│   └── sync-*-paused.txt       # 冲突暂停提示（存在时该仓库暂停自动同步）
├── cache/
│   └── index.db                # 可随时删除重建的本地派生检索索引（SQLite + FTS5 + 向量）
├── memory/                     # 独立私有 Git 仓库：长期提炼记忆
└── raw/                        # 独立私有 Git 仓库：原始对话归档
```

`memory/` 与 `raw/` 各自依托私有 Git 仓库完成版本历史与多机容灾，不再提供内置 zip 备份或 WebDAV 备份。

## 2. 双仓多机 Git 同步

多台机器共享记忆时，各自作为独立常驻节点运行并配置不同的 `machine.name`，共享 `memory/` 与 `raw/` 两个私有 Git 远端：

1. **准备两个空私有远端**：在自建服务器/NAS 建裸仓库（如 `git init --bare ~/tacit-memory.git` 与 `~/tacit-raw.git`），或在托管平台建两个**空**私有仓库（不勾选生成 README）。
2. **首台机器**：运行 `tacit init --memory-remote <地址> --raw-remote <地址>`（或在既有仓库内自行 `git remote add origin <地址>`），启动 `tacit serve`，在网页设置页填好两个模型并重启生效（或运行 `tacit sync`）。
3. **新增机器**：同样运行 `tacit init --memory-remote <地址> --raw-remote <地址>` 克隆两个仓库，启动 `tacit serve` 后在网页设置页填写本机的客户端与模型。

**非交互认证**：后台同步禁用终端交互（SSH 启用 `BatchMode=yes`，单次 Git 远端命令受超时保护），并统一附加 `-c core.autocrlf=false` 与 `-c core.quotepath=off`。
- SSH：提前在终端完成一次主机指纹确认，并在 `~/.ssh/config` 显式配置 `IdentityFile`（适合 `launchd` / `systemd` / Windows 计划任务常驻运行）。
- HTTPS：先在终端完成一次 `git fetch` 缓存凭据。
- 配置完成后运行 `tacit sync` 验证常驻服务能否正常拉取与推送。

**离线、手改与冲突处理**：
- **离线容错**：远端不可达时 `memory/` 标为 `offline`，写入前仍会先提交挂起的手改，再照常本地提交服务写入并附带 `Tacit-Op` trailer 记入 `state/journal-memory.json`（无 `origin` 的纯本地仓会自动清空 journal），网络恢复后的下次同步自动推送。
- **手改提交**：文件监听在 `memory/` 静默 5 秒后将手工编辑按文件逐个提交为 `manual: <path>` 并推送（自动忽略编辑器临时文件与 `*.tacit-tmp`）。
- **自动重放与暂停**：拉取发生 rebase 冲突时，若可先干净重放手改提交，服务会把未推送的服务写入在远端之上重新执行（重放时跳过决策模型查重守门员，但仍执行凭据检测；旧提交保留在 `refs/tacit/replayed` 以防意外丢失）；若手工编辑本身与远端冲突，或仓库存在 `.git/index.lock`、未完成 rebase/merge、游离 HEAD，自动同步暂停并写入 `state/sync-<repo>-paused.txt`。此时在对应仓库中用原生 `git`（如 `git pull --rebase`，因基于 `Tacit-Op` trailer 识别不会触发重复重放）解决冲突或清理遗留锁文件后，运行 `tacit sync` 即可清除暂停并恢复同步。

**后台常驻与环境变量**：
- `tacit serve` 默认前台运行，可交由系统服务管理器长期托管：macOS 用 `~/Library/LaunchAgents/*.plist`（`KeepAlive: true`），Linux 用 `systemd --user` 单元（`Restart=on-failure`），Windows 用计划任务或轻量托盘启动器。
- 系统服务管理器通常**不会**读取交互式 shell profile（如 `~/.zshrc`、`~/.bashrc`）；若通过 `TACIT_EMBEDDING_API_KEY`、`TACIT_DECISION_API_KEY` 或 `TACIT_HOME` 传入密钥与路径，须在服务单元的环境变量配置中显式声明（并确保 `PATH` 包含 `git`）。

## 3. 原始对话采集

- 服务启动后（当 `raw.scanMinutes > 0`）会立即触发一次后台采集，随后按 `raw.scanMinutes`（默认 15 分钟）定期扫描。
- 手动操作（完整参数见 `tacit raw --help`）：
  - `tacit raw scan --dry-run`：仅统计新增/更新会话数、活跃等待数与脱敏命中数，不改写 `raw/` 与 `state/transcripts.json`。
  - `tacit raw scan`：立即采集、脱敏、提交并触发增量索引与推送；加 `--force` 可单次跳过 `raw.idleMinutes` 静置窗口立即采集仍在活跃期的会话（切机前可紧接 `tacit sync`）。
  - `tacit raw list`：按最后活跃时间倒序列出已采集会话（支持按机器、客户端、活跃月份与条数过滤）。
- **源格式要点与行级容错**：Antigravity 优先读取完整日志 `transcript_full.jsonl`（会话 ID 取所在 UUID 目录名）；Claude Code 在跨项目出现同名会话文件时自动附短哈希消歧；遇到损坏的 JSON 行、孤立代理字符或无法识别的事件类型时按行跳过并记 warning，不中断整次采集。
- `state/transcripts.json` 若损坏或被删除，下次扫描会自动全量重读，依托文件 SHA-256 校验保证内容未变的会话不会重复写盘或产生空提交。

## 4. 日志、索引与仓库校验

- **服务日志**：仅 `tacit serve` 写入 `TACIT_HOME/logs/tacit-YYYYMMDD.log`，保留 14 天，可通过 `GET /api/logs` 与 `GET /api/logs/{date}` 查看；绝不记录记忆正文、对话原文或模型密钥。
- **重建索引与自愈**：派生索引 `cache/index.db` 在打开时执行 `PRAGMA quick_check`，遇数据页损坏会自动删库重建；更换嵌入模型或同模型向量维度变化时，执行 `tacit reindex` 会删库彻底重建并清空旧向量，随后在后台补算全部向量。
- **离线格式检查**：运行 `tacit check [--memory <路径>]` 可不启动服务直接检查 `memory/` 的页头、主线、`persona.md`、`candidates.md`、`[[slug]]` 死链、`supersedes` 目标及旧版遗留文件；未指定 `--memory` 时还会校验 `config.yaml`（如未知键）。

## 5. 排障速查

CLI 退出码：`0` 成功，`1` 运行/服务端失败（含配置无效、服务未运行、写入拦截），`2` 命令行用法错误（如缺少参数或在交互终端漏传正文）。

- **首要定位入口**：运行 `tacit status`，集中查看服务版本、双仓同步状态（含暂停原因）、待审候选数、模型配置、已采集会话数、客户端托管区块状态、监听告警，以及「配置已保存但未重启生效」与上次重启失败的原因。
- **启动失败或配置报错**：检查 `config.yaml` 中是否存在未知键（如 v2 已删除的 `server.host`）、模型只写了 `url` 或 `model` 之一，或多个客户端指向了同一 `contextFile`。
- **检索或写入返回 503 `ModelsNotConfigured`**：模型尚未配置，到网页设置页填写后重启。
- **设置页重启后配置没生效**：新配置无法启动（如端口被占用）时，服务会退回原配置继续运行，原因写在 `tacit status` 与服务日志中。
- **模型连通性排查**：执行 `tacit probe`（或 `tacit probe embedding` / `tacit probe decision`）验证 `url`、`model`、`provider` 与密钥；未配置的模型显示 `not configured` 并以退出码 `1` 结束。修改环境变量后须重启终端与服务。
- **他机访问被拒（HTTP 403）**：来源不是私网地址时被拒（`ApiSourceRefused`）；`Host` 不是所连 IP、本机名（含 `.local` / `.ts.net`）或 `server.allowedHosts` 中的名称时也会被拒。
- **他机连不上（超时）**：检查系统防火墙。Windows 需放行入站端口（管理员 PowerShell）：

  ```powershell
  New-NetFirewallRule -DisplayName "TacitMemory" -Direction Inbound -Protocol TCP -LocalPort 18888 -Action Allow -Profile Private
  ```

  若改过 `server.port`，把 `18888` 换成对应端口；网络类型为「公用」时需改为「专用」或在 `-Profile` 中加上 `Public`。macOS 首次启动时在弹窗中允许 `tacit` 接受传入连接即可。
- **托管区块未更新**：检查目标上下文文件是否为合法 UTF-8，且 `<!-- tacit:begin ... -->` / `<!-- tacit:end -->` 成对未被破坏（服务日志会记录具体失败文件）。
- **Windows 管道传入中文乱码**：CLI 对 `stdin`/`stdout`/`stderr` 强制使用 UTF-8；Windows PowerShell 5.1 管道默认非 UTF-8 会损坏非英文正文，改用 PowerShell 7（`pwsh`）或改传 `--file <路径>`。

## 6. 升级与发布

### 升级与校验

升级不会触碰 `~/.tacit` 数据目录。升级前请先停止当前运行的 `tacit serve`，替换完成后重启并执行 `tacit status` 核对版本。

- **Homebrew（macOS / Linux）**：`brew upgrade kearril/tap/tacit`
- **Scoop（Windows）**：`scoop update tacit`
- **手动下载发行包**：先校验 SHA-256（另可用 `gh attestation verify <发行包> --repo kearril/tacit-memory` 验证构建来源），再**清空安装目录**后解压新版：

```bash
sha256sum -c tacit-<版本>-<平台>.<扩展名>.sha256        # Linux / Git Bash
shasum -a 256 -c tacit-<版本>-osx-arm64.tar.gz.sha256   # macOS
```

### 本地打包与源码构建

版本号由带 `v` 前缀的 Git tag 推导（需完整 Git 历史）。打包自包含裁剪发行包需 .NET 11 SDK、Bun、`jq` 与 bash（Windows 下用 Git Bash），并在目标平台本机执行：

```bash
build/package.sh <win-x64|osx-arm64|linux-x64|linux-arm64> <输出目录>
build/smoke.sh <输出目录>/tacit
```

仅从源码发布依赖框架版本（需预装 ASP.NET Core 11 运行时）：

```bash
dotnet publish src/TacitMemory.Cli -c Release -o <输出目录>
```

不需要构建 Web 资源时可加 `/p:TacitSkipWebBuild=true`。推送 `v*` tag 至 GitHub 时，发布工作流会在三操作系统（四目标架构）自动完成测试、打包、冒烟、来源证明并截取 `CHANGELOG.md` 对应章节创建 Release；正式版 tag（不含 `-` 预发布后缀）还会自动更新 Homebrew tap 与 Scoop bucket。
