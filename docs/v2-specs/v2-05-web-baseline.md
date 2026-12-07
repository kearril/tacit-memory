# Web 基线（v2 前端重写 · 任务一）

## 目标

删掉 `web/` 里全部 v1 界面代码，按 v2 API 和已定稿的「涂鸦手绘风格的日记」重建前端骨架，并恢复由常驻服务在 `/ui` 托管网页。完成后应得到一个能构建、能被服务托管、能在三页之间切换的空壳，供任务二（首页）和后续的记忆页、设置页在上面直接开发。

设计依据：claude.ai Design 画布「TacitMemory v2 首页样张」中的「首页定稿：桌面 / 手机」两块（下称"定稿"）。

## 非目标

- 首页的时间线、热力图、状态卡等具体内容，以及新增的后端接口：留给任务二。
- 记忆页、设置页的实际内容：本任务只放占位。
- shader、深色模式、i18n、正式产品图标（favicon 与各尺寸图标沿用现有文件）。
- 发布说明、README 重写。

## 决策

1. **工具链保留**：Bun、Vite、React、Tailwind、openapi-typescript / openapi-fetch、ESLint、Prettier、Vitest，以及 `bun run check`。其余依赖按需去留，v1 专用、已经不再引用的依赖要删掉。
2. **现在只出中文，但给英文留好位置**：
   - 删掉 v1 的 i18n 层、中英字典和语言切换。
   - 界面上的所有文字（包括 `aria-label`、`title`、`placeholder`、日期和数量的说法）统一放进一处文案模块，组件里不直接写中文字面量。
   - 文案模块的结构要让以后加一份英文文案时只新增文件、不改组件。带数字的句子、日期格式写成函数，不在组件里拼字符串。
   - 本任务不做语言切换和英文文案。
   - 结构词（Must、Defaults、About me、Capabilities、Domain 等）保留英文原样，不进翻译。
3. **去掉** v1 的登录、提示词、日志页、仪表盘、绑定、备份、调色盘 / 外观切换、深色模式切换，以及 GitHub 角标。
4. **三页结构**：今天（`/ui/`）、记忆、设置，路由集中定义在一处。未知路径显示一个"页面不存在"的空状态，并提供回到今天的链接。
5. **框架按定稿实现**：
   - 顶部横排导航，三个入口各配手绘图标；「今天」的图标按浏览器本地时间切换（白天太阳，晚上月亮）。当前页用手绘框标出。
   - 顶栏左侧放手绘产品标记（草稿版），右侧放常驻的搜索框「问问你的记忆」：本任务只做外观和 `/` 键聚焦，不接搜索。
   - 内容区居中，最宽约 1360px；点阵纸背景。
   - 手机宽度（≤ 720px）时导航改为底部图标栏，顶栏只留品牌和搜索按钮。
6. **手绘设计令牌和"一支笔"**：配色（底、墨、森林绿、琥珀、灰）、字体、间距、手绘不规则圆角、线宽，统一定义为设计令牌。手绘元素（抖动边框卡片、和纸胶带、手绘框、波浪下划线、手绘对勾和划线、标签）做成可复用的基础组件，同一种笔触、同一套颜色。基础组件要有一个可以目视检查的展示入口（形式不限，比如开发模式下的一条路由）。
7. **字体本地打包**：标题用思源宋体（Noto Serif SC），手写体用 Long Cang，都通过 `@fontsource` 这类包本地分片按需加载；正文用系统中文黑体（苹方、微软雅黑等字体栈）。运行时不向任何外部域名请求字体或资源。
8. **托管**：服务在 `/ui` 下托管 `web` 构建产物，行为与 v1 相同（参考 48e855b 删除的 `WebInterface.cs`）：
   - `/` 重定向到 `/ui/`。
   - 前端路由路径回落到 `index.html`。
   - 带扩展名但不存在的路径返回 404。
   - 拒绝路径穿越。
   - `index.html` 设 `no-store`，`assets/` 下带哈希的文件设长缓存。
   - 构建产物缺失时，`/ui` 返回一句说明怎么构建的纯文本 404。
   - 只接受 GET / HEAD。
   - 与 `/api` 一样遵守现有的 Host 校验和监听边界。
9. **开发代理**：`bun run dev` 的 `/api` 代理目标端口必须显式指定（如 `TACIT_SERVICE_PORT`），未指定时启动失败并提示怎么设置，不再默认 18888。
10. **API 层**：从当前的 `web/openapi.json` 重新生成类型，删掉过期的 `schema.ts`。数据请求统一走一处客户端封装。
11. **文档**：`docs/development.md` 的前端工程约定更新为新的结构、令牌与开发实例用法，删掉"适配 v2 后启用"这类过时说明；`docs/design.md` 或 `docs/operations.md` 中涉及 Web 托管的描述与实现保持一致。

## 验收标准

1. `cd web && bun install --frozen-lockfile && bun run check` -> 退出码 0（类型检查、ESLint、Prettier、Vitest、构建全过）。
2. `rg -n "useDictionary|palette|login|prompts|PROMPTS_PATH|LOGS_PATH" web/src` -> 无匹配；v1 的 `src/i18n/en.ts`、`zh.ts` 已删除。
2a. `rg -n "\p{Han}" web/src --glob '*.tsx' --glob '*.ts'`，排除文案模块和测试文件 -> 无匹配（组件里没有中文字面量）。
3. `rg -n "fonts.googleapis|fonts.gstatic" web/src web/index.html` -> 无匹配；构建产物 `web/dist` 中引用的外部 URL 为零（`rg -n "https?://" web/dist --glob '*.{html,css}'` 无外部域名）。
4. `cd web && bun run dev`（不设端口变量）-> 非零退出，并输出说明如何指定服务端口的提示。
5. `dotnet test tests/TacitMemory.Host.Tests` -> 全部通过，并新增以下托管用例：
   - `GET /` -> 302/307 到 `/ui/`。
   - `GET /ui/` 与 `GET /ui/memory` -> 200，返回 `index.html`，`Cache-Control: no-store`。
   - `GET /ui/assets/<哈希文件>` -> 200，带长缓存。
   - `GET /ui/missing.js` -> 404。
   - `GET /ui/..%2F..%2Fconfig.yaml` 等穿越路径 -> 404。
   - `POST /ui/` -> 不被网页托管处理。
   - 构建产物缺失时 `GET /ui/` -> 404，纯文本说明。
6. `TACIT_UPDATE_OPENAPI=1` 重跑 OpenAPI 快照测试后 `git diff web/openapi.json` 为空（本任务不改 API 契约），且 `dotnet test tests/TacitMemory.Host.Tests --filter "FullyQualifiedName~OpenApiTests"` 通过。
7. `dotnet format --verify-no-changes TacitMemory.slnx` -> 退出码 0。
8. 用临时 `TACIT_HOME` 与非 18888 端口发布并启动开发实例，浏览器打开 `/ui/` -> 看到顶栏（品牌、三个导航、搜索框）、点阵纸背景，今天页显示占位；点「记忆」「设置」切换路由，地址栏变化，刷新后仍停在该页；`/ui/nope` 显示"页面不存在"空状态。
9. 同一实例，浏览器宽度 390px -> 导航出现在底部，三个图标可点；1440px -> 顶部横排。
10. `/` 键 -> 焦点进入搜索框；Tab 键遍历时导航和搜索框有可见的焦点样式。
11. `[manual]` 框架与基础组件展示入口里的手绘元素，和定稿在配色、笔触、字体上一致，用户目视认可。
12. `build/smoke.sh <发布目录>` 通过，发布目录下的 `web/index.html` 存在，且服务能托管它。

## 停止条件

- 需要改动 `/api` 的任何契约（路径、字段、状态码）时。
- 发现 v1 托管行为中有与 v2 现行安全边界（`docs/design.md` §7）冲突、必须取舍的地方时。
- 任何步骤需要访问 `~/.tacit` 或 18888 端口时。

## 原分支

v2

## 基线

e6b5e48
