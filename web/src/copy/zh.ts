const fullDate = new Intl.DateTimeFormat("zh-CN", { dateStyle: "full" });
const clock = new Intl.DateTimeFormat("zh-CN", { hour: "2-digit", minute: "2-digit", hourCycle: "h23" });
const monthDay = (date: Date) => `${date.getMonth() + 1} 月 ${date.getDate()} 日`;

// Every word the interface shows, in Chinese. Another language is one more file of this shape: copy/index.ts picks
// which one the interface uses, and no component holds words of its own. Sentences with a number or a date are
// functions, so each language can order and inflect them its own way.
export const zh = {
  brand: "TacitMemory",
  documentTitle: (page: string) => `${page} · TacitMemory`,

  skipToContent: "跳到正文",

  nav: {
    label: "主导航",
    today: "今天",
    memory: "记忆",
    settings: "设置",
  },

  search: {
    label: "问问你的记忆",
    placeholder: "问问你的记忆",
    open: "搜索",
    shortcutHint: "按 / 键开始搜索",
  },

  today: {
    title: "今天",
    dayTitle: (date: Date) => monthDay(date),
    dateLine: (date: Date) => fullDate.format(date),
    heading: (sessions: number) => `今天，你和 agent 聊了 ${sessions} 次`,
    pastHeading: (sessions: number) => `这天，你和 agent 聊了 ${sessions} 次`,
    quietHeading: "这天很安静",
    quietTodayHeading: "今天还很安静",
    quiet: "这天没有聊天，休息也很好。",
    backToToday: "回到今天",
    loading: "正在翻到这一页……",
    loadFailed: (message: string) => `这一页没能打开：${message}`,
    retry: "再试一次",

    summary: {
      wrote: "记下了",
      things: (count: number) => `${count} 件事`,
      moved: (names: string) => `主线 ${names} 往前走了一步。`,
      waitingLead: "还有",
      rules: (count: number) => `${count} 条规则`,
      waitingTail: "在等你点头。",
      allReviewed: "待确认的规则都处理完了。",
      earlier: (count: number) => `另外还有 ${count} 条更早的规则在等你。`,
      nothingWritten: "没有记下新东西。",
      showAll: "看全部",
      period: "，",
      join: "、",
    },

    kinds: { ask: "想让你确认", reviewed: "你确认过了", note: "记下了", chat: "对话" },
    periods: { night: "凌晨", morning: "上午", afternoon: "下午", evening: "晚上" },
    clock: (at: Date) => clock.format(at),

    chatTitle: (machine: string, count: number) => `在 ${machine} 上聊了 ${count} 次`,
    clientCount: (client: string, count: number) => `${client} ${count} 次`,

    writes: {
      "page-new": (target: string) => `新页面 ${target}`,
      "page-update": (target: string) => `更新了页面 ${target}`,
      "page-supersede": (target: string) => `新页面 ${target} 替代了旧页面`,
      "ws-set": (target: string) => `改写了主线 ${target}`,
      "ws-log": (target: string) => `主线 ${target} 记了一笔`,
      "ws-status": (target: string) => `更新了主线 ${target} 的状态`,
      "rule-add": () => "你当场同意，直接写进了画像",
    } as Record<string, ((target: string) => string) | undefined>,
    writeTitle: {
      "rule-add": "一条新的画像规则",
    } as Record<string, string | undefined>,
    otherWrite: (kind: string) => `一次写入（${kind}）`,

    ask: {
      suggest: "建议放进",
      inDomain: (domain: string) => `${domain} 领域，`,
      onlyFor: (tags: string) => `只在 ${tags} 上生效，`,
      keep: "记住它",
      drop: "不用了",
      kept: "已记住，放进了",
      keptTail: "。所有 agent 下次开会话时都会看到。",
      dropped: "没有记，这条建议已经划掉了。",
      moved: "规则列表刚刚变了，为了不点错，这次没有执行。已经重新读取，请再看一眼。",
      failed: (message: string) => `没能完成：${message}`,
    },

    endOfDay: "今天就到这里",
    dayGoesOn: "今天还在继续",

    history: {
      heading: "近 18 周的对话",
      days: "往日",
      yesterday: "昨天",
      sessions: (count: number) => (count === 0 ? "" : String(count)),
      sessionsLabel: (day: string, count: number) => (count === 0 ? `${day}，没有对话` : `${day}，${count} 次对话`),
    },
  },

  status: {
    healthy: "一切安好",
    details: "看看详情",
    repoNames: { memory: "记忆库", raw: "对话库" } as Record<string, string | undefined>,
    repoPaused: (repo: string) => `${repo}同步暂停了`,
    repoOffline: (repo: string) => `${repo}连不上远端`,
    repoPausedWhy: "自动同步暂停了，本机的新写入照常保存。按服务给出的原因处理好之后，运行下面的命令恢复：",
    repoOfflineWhy: "最近几次推送或拉取都没连上远端仓库，改动先存在本机。网络恢复后，运行下面的命令补上：",
    modelMissing: (role: string) => `${role}还没配置`,
    modelMissingWhy: "在 config.yaml 里填上它的地址和模型名，然后重启服务。",
    modelRoles: { embedding: "嵌入模型", decision: "决策模型" },
    syncCommand: "tacit sync",
    serviceSaid: (message: string) => `服务说：${message}`,
    logs: "看运行日志",
    modelsConfigured: "两个模型都已配置",
    repoSynced: (repo: string) => `${repo}已同步`,
    repoLocal: (repo: string) => `${repo}只在本机`,
    ahead: (repo: string, count: number) => `${repo} ${count} 个提交待推送`,
    clients: (count: number) => `${count} 个客户端已接入`,
    version: (version: string) => `版本 ${version}`,
    newVersion: (version: string) => `有新版本 ${version}`,
  },

  active: {
    heading: "正在进行",
    none: "眼下没有进行中的主线。",
  },

  clients: {
    heading: "连着的客户端",
    names: { claude: "Claude Code", omp: "omp", agy: "Antigravity", antigravity: "Antigravity" } as Record<
      string,
      string | undefined
    >,
    lastSeen: (machine: string, when: string) => `${machine}，${when}`,
    never: "还没有对话",
    none: "还没有接入客户端。",
    justNow: "刚刚",
    minutesAgo: (minutes: number) => `${minutes} 分钟前`,
    hoursAgo: (hours: number) => `${hours} 小时前`,
    yesterday: "昨天",
    on: (date: Date) => monthDay(date),
  },

  memory: {
    title: "记忆",
    heading: "记忆",
    placeholder: "画像、主线、细节页和原始对话会住在这里。",
  },

  settings: {
    title: "设置",
    heading: "设置",
    placeholder: "设置、运行日志和关于，之后放在这里。",
  },

  notFound: {
    title: "页面不存在",
    heading: "这一页不在本子里",
    body: "地址可能写错了，或者这一页已经被撕掉了。",
    back: "回到今天",
  },

  kit: {
    title: "手绘组件",
    heading: "手绘组件",
    intro: "全站共用的一支笔：同一种笔触、同一套颜色。这一页只在开发时出现。",
    card: "纸片卡片",
    cardBody: "抖动的手绘边框，顶上贴一条和纸胶带。",
    warnCard: "提醒卡片",
    warnBody: "出问题时用琥珀色的纸片。",
    tags: "标签",
    marks: "记号",
    kept: "记住了",
    dropped: "划掉了",
    buttons: "按钮",
    primary: "记住它",
    secondary: "不用了",
    icons: "图标",
    empty: "空状态",
    emptyBody: "这天没有聊天，休息也很好。",
    handwriting: "今天就到这里",
    redraw: "再画一次",
  },
};

export type Copy = typeof zh;
