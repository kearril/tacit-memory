import type { SyntaxNode } from "@lezer/common";
import { GFM, parser } from "@lezer/markdown";
import type { SourceCommentView, SourceView } from "../../api/memory";

export type MdBlock =
  | { readonly type: "paragraph"; readonly inlines: readonly MdInline[] }
  | { readonly type: "heading"; readonly level: number; readonly inlines: readonly MdInline[] }
  | {
      readonly type: "list";
      readonly ordered: boolean;
      readonly start: number | null;
      readonly items: readonly MdListItem[];
    }
  | { readonly type: "quote"; readonly blocks: readonly MdBlock[] }
  | { readonly type: "code"; readonly info: string; readonly text: string }
  | { readonly type: "source"; readonly source: SourceView }
  | { readonly type: "html"; readonly text: string }
  | { readonly type: "rule" }
  | {
      readonly type: "table";
      readonly header: readonly (readonly MdInline[])[];
      readonly rows: readonly (readonly (readonly MdInline[])[])[];
    };

interface MdListItem {
  readonly task: boolean | null;
  readonly blocks: readonly MdBlock[];
}

export type MdInline =
  | { readonly type: "text"; readonly text: string }
  | { readonly type: "strong" | "em" | "strike"; readonly children: readonly MdInline[] }
  | { readonly type: "code"; readonly text: string }
  | { readonly type: "link"; readonly href: string | null; readonly children: readonly MdInline[] }
  | { readonly type: "break" }
  | { readonly type: "source"; readonly source: SourceView };

const markdown = parser.configure(GFM);

const MARKS = new Set([
  "HeaderMark",
  "EmphasisMark",
  "CodeMark",
  "LinkMark",
  "QuoteMark",
  "ListMark",
  "StrikethroughMark",
  "TableDelimiter",
  "TaskMarker",
  "CodeInfo",
  "LinkTitle",
  "LinkLabel",
  "URL",
]);

// Allow only safe link targets; other schemes (e.g. javascript:) render as plain text.
const SAFE_HREF = /^(?:https?:|mailto:|#|\/)/iu;

const CJK = /[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}\u{3000}-\u{303f}\u{ff00}-\u{ffef}]/u;

interface Doc {
  readonly text: string;
  readonly sources: ReadonlyMap<string, SourceView>;
}

export function parseMarkdown(text: string, sources: readonly SourceCommentView[]): readonly MdBlock[] {
  const doc: Doc = { text, sources: new Map(sources.map((found) => [found.comment, found.source])) };
  return blocksOf(markdown.parse(text).topNode, doc);
}

function sourceOf(raw: string, doc: Doc): SourceView | null {
  return doc.sources.get(raw.trim()) ?? null;
}

function blocksOf(parent: SyntaxNode, doc: Doc): MdBlock[] {
  const blocks: MdBlock[] = [];
  for (let node = parent.firstChild; node !== null; node = node.nextSibling) {
    const block = blockOf(node, doc);
    if (block !== null) {
      blocks.push(block);
    }
  }
  return blocks;
}

function blockOf(node: SyntaxNode, doc: Doc): MdBlock | null {
  const raw = doc.text.slice(node.from, node.to);
  const heading = /^(?:ATXHeading|SetextHeading)(\d)$/u.exec(node.name);
  if (heading !== null) {
    return { type: "heading", level: Number(heading[1]), inlines: inlinesOf(node, doc) };
  }
  switch (node.name) {
    case "Paragraph":
      return { type: "paragraph", inlines: inlinesOf(node, doc) };
    case "BulletList":
    case "OrderedList":
      return listOf(node, doc);
    case "Blockquote":
      return { type: "quote", blocks: blocksOf(node, doc) };
    case "FencedCode": {
      const info = node.getChild("CodeInfo");
      const code = node.getChild("CodeText");
      return {
        type: "code",
        info: info === null ? "" : doc.text.slice(info.from, info.to),
        text: code === null ? "" : doc.text.slice(code.from, code.to),
      };
    }
    case "CodeBlock":
      return { type: "code", info: "", text: raw.replace(/^ {4}/gmu, "") };
    case "CommentBlock": {
      const source = sourceOf(raw, doc);
      return source === null ? null : { type: "source", source };
    }
    case "HTMLBlock":
    case "ProcessingInstructionBlock":
      return { type: "html", text: raw };
    case "HorizontalRule":
      return { type: "rule" };
    case "Table":
      return tableOf(node, doc);
    default:
      return null;
  }
}

function listOf(node: SyntaxNode, doc: Doc): MdBlock {
  const items: MdListItem[] = [];
  let start: number | null = null;
  for (let item = node.firstChild; item !== null; item = item.nextSibling) {
    if (item.name !== "ListItem") {
      continue;
    }
    const mark = item.getChild("ListMark");
    if (node.name === "OrderedList" && start === null && mark !== null) {
      start = Number.parseInt(doc.text.slice(mark.from, mark.to), 10);
    }
    const task = item.getChild("Task");
    if (task !== null) {
      const marker = task.getChild("TaskMarker");
      const ticked = marker !== null && /x/iu.test(doc.text.slice(marker.from, marker.to));
      items.push({
        task: ticked,
        blocks: [{ type: "paragraph", inlines: inlinesOf(task, doc) }, ...blocksOf(item, doc)],
      });
    } else {
      items.push({ task: null, blocks: blocksOf(item, doc) });
    }
  }
  return { type: "list", ordered: node.name === "OrderedList", start, items };
}

function tableOf(node: SyntaxNode, doc: Doc): MdBlock {
  const cellsOf = (row: SyntaxNode) => row.getChildren("TableCell").map((cell) => inlinesOf(cell, doc));
  const header = node.getChild("TableHeader");
  return {
    type: "table",
    header: header === null ? [] : cellsOf(header),
    rows: node.getChildren("TableRow").map(cellsOf),
  };
}

function inlinesOf(parent: SyntaxNode, doc: Doc): MdInline[] {
  const inlines: MdInline[] = [];
  let at = parent.from;
  const pushText = (value: string) => {
    if (value === "") {
      return;
    }
    const last = inlines.at(-1);
    if (last?.type === "text") {
      inlines[inlines.length - 1] = { type: "text", text: last.text + value };
    } else {
      inlines.push({ type: "text", text: value });
    }
  };

  for (let node = parent.firstChild; node !== null; node = node.nextSibling) {
    pushText(doc.text.slice(at, node.from));
    at = node.to;
    const raw = doc.text.slice(node.from, node.to);
    if (MARKS.has(node.name) || node.name === "Task") {
      continue;
    }
    switch (node.name) {
      case "StrongEmphasis":
        inlines.push({ type: "strong", children: inlinesOf(node, doc) });
        break;
      case "Emphasis":
        inlines.push({ type: "em", children: inlinesOf(node, doc) });
        break;
      case "Strikethrough":
        inlines.push({ type: "strike", children: inlinesOf(node, doc) });
        break;
      case "InlineCode":
        inlines.push({ type: "code", text: raw.replace(/^`+|`+$/gu, "").trim() });
        break;
      case "Link": {
        const url = node.getChild("URL");
        const href = url === null ? null : doc.text.slice(url.from, url.to);
        inlines.push({
          type: "link",
          href: href !== null && SAFE_HREF.test(href) ? href : null,
          children: inlinesOf(node, doc),
        });
        break;
      }
      case "Autolink": {
        const href = raw.replace(/^<|>$/gu, "");
        inlines.push({
          type: "link",
          href: SAFE_HREF.test(href) ? href : null,
          children: [{ type: "text", text: href }],
        });
        break;
      }
      case "URL":
        break;
      case "HardBreak":
        inlines.push({ type: "break" });
        break;
      case "Escape":
        pushText(raw.slice(1));
        break;
      case "Comment": {
        const source = sourceOf(raw, doc);
        if (source !== null) {
          inlines.push({ type: "source", source });
        }
        break;
      }
      default:
        pushText(raw);
    }
  }
  pushText(doc.text.slice(at, parent.to));
  return joinLines(trimEnds(inlines));
}

function trimEnds(inlines: MdInline[]): MdInline[] {
  const first = inlines[0];
  if (first?.type === "text") {
    inlines[0] = { type: "text", text: first.text.trimStart() };
  }
  const last = inlines.at(-1);
  if (last?.type === "text") {
    inlines[inlines.length - 1] = { type: "text", text: last.text.trimEnd() };
  }
  return inlines.filter((inline) => inline.type !== "text" || inline.text !== "");
}

// Collapse soft line breaks without inserting a space between adjacent CJK characters.
function joinLines(inlines: MdInline[]): MdInline[] {
  return inlines.map((inline) =>
    inline.type !== "text"
      ? inline
      : {
          type: "text",
          text: inline.text.replace(/(.?)[ \t]*\n[ \t]*(.?)/gu, (_, before: string, after: string) =>
            before !== "" && after !== "" && CJK.test(before) && CJK.test(after)
              ? before + after
              : `${before} ${after}`,
          ),
        },
  );
}
