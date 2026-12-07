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
    heading: "今天",
    placeholder: "今天的时间线还在画，很快就来。",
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
