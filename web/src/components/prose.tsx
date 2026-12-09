import type { Link as LinkNode, Parent, PhrasingContent, Root, RootContent } from "mdast";
import type { ComponentProps } from "react";
import Markdown, { type Components } from "react-markdown";
import { Link } from "react-router";
import remarkGfm from "remark-gfm";
import { copy } from "../copy";
import { pagePath, rawPath } from "../lib/routes";

// Memory written in markdown, set in the notebook's hand: [[wikilinks]] lead to pages and raw: sources to the
// conversation they came from. Only text outside code is linked, as the service's own index reads it.

// [[slug]] or [[slug|label]], read as the service reads them, so a link it counts as dead shows as dead here too; or raw:<machine>/<client>/<month>/<session> with an optional #L<from>-<to>. Matched in
// one pass, so a link never lands inside another.
const REFERENCE =
  /\[\[([^[\]|\n]+)(?:\|([^[\]\n]*))?\]\]|raw:([A-Za-z0-9_][\w.-]*(?:\/[A-Za-z0-9_][\w.-]*){3})(?:#L(\d+)(?:-(\d+))?)?/g;

function linksOf(value: string): PhrasingContent[] {
  const out: PhrasingContent[] = [];
  let last = 0;
  for (const match of value.matchAll(REFERENCE)) {
    const at = match.index;
    if (at > last) {
      out.push({ type: "text", value: value.slice(last, at) });
    }
    if (match[1] !== undefined) {
      const target = match[1].trim();
      out.push(target === "" ? { type: "text", value: match[0] } : wikilink(target, match[2]?.trim() || null));
    } else {
      const from = match[4] === undefined ? null : Number(match[4]);
      const to = match[5] === undefined ? from : Number(match[5]);
      out.push({
        type: "link",
        url: rawPath(match[3] ?? "", from, to),
        data: { hProperties: { dataRef: "raw" } },
        children: [{ type: "text", value: match[0] }],
      });
    }
    last = at + match[0].length;
  }
  if (last < value.length) {
    out.push({ type: "text", value: value.slice(last) });
  }
  return out;
}

// Without a label of its own, the link is named later, by the page's title once the list of pages is known.
function wikilink(slug: string, label: string | null): LinkNode {
  return {
    type: "link",
    url: pagePath(slug),
    data: { hProperties: { dataRef: "page", dataSlug: slug, dataNamed: label !== null } },
    children: [{ type: "text", value: label ?? slug }],
  };
}

function remarkReferences() {
  const visit = (node: Parent) => {
    // Links are left alone: a [[name]] already inside one is the author's own text.
    if (node.type === "link" || node.type === "linkReference") {
      return;
    }
    const next: RootContent[] = [];
    for (const child of node.children) {
      if (child.type === "text") {
        // Text sits only where phrasing content does, so links may stand in for it.
        next.push(...linksOf(child.value));
      } else {
        if ("children" in child) {
          visit(child);
        }
        next.push(child);
      }
    }
    node.children = next;
  };
  return (tree: Root) => visit(tree);
}

const linkLook =
  "text-forest underline decoration-forest-mist/70 decoration-1 underline-offset-3 transition-colors hover:decoration-forest motion-reduce:transition-none";

function components(pages: ReadonlyMap<string, string> | undefined): Components {
  return {
    a({ href = "", children, node, ...rest }) {
      const ref = node?.properties.dataRef;
      if (ref === "page") {
        const slug = String(node?.properties.dataSlug ?? "");
        const title = pages?.get(slug);
        if (pages !== undefined && title === undefined) {
          return (
            <span
              className="cursor-help text-ink-muted line-through decoration-rust-line"
              title={copy.memory.prose.missingPage(slug)}
            >
              {children}
            </span>
          );
        }
        return (
          <Link to={href} className={`${linkLook} font-medium`}>
            {node?.properties.dataNamed === true || title === undefined ? children : title}
          </Link>
        );
      }
      if (ref === "raw") {
        return (
          <Link
            to={href}
            title={copy.memory.prose.openSource}
            className="rounded-sketch-soft border-pen border-pencil-soft bg-sheet px-1.5 font-mono text-[12.5px] [overflow-wrap:anywhere] text-ink-soft no-underline hover:border-forest-mist hover:text-forest"
          >
            {children}
          </Link>
        );
      }
      return (
        <a href={href} target="_blank" rel="noreferrer" className={linkLook} {...rest}>
          {children}
        </a>
      );
    },
  };
}

/**
 * Markdown from memory. `pages` is every page there is, by slug, with its title: a wikilink without a label of its
 * own is named by the title, and one to a missing page shows as a dead end rather than a link that leads nowhere.
 * Leave it out while the list is not read yet.
 */
export function Prose({
  text,
  pages,
  className = "",
}: {
  readonly text: string;
  readonly pages?: ReadonlyMap<string, string>;
} & Pick<ComponentProps<"div">, "className">) {
  return (
    <div className={`pen-prose ${className}`}>
      <Markdown remarkPlugins={[remarkGfm, remarkReferences]} components={components(pages)}>
        {text}
      </Markdown>
    </div>
  );
}
