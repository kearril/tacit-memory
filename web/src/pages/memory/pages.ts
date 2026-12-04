import type { PageListItem, RecognizedSection } from "../../api/memory";
import type { PageFilter } from "../../lib/routes";

export const TOPICS = "_topics";

export function sectionLabel(
  section: { readonly name: string; readonly recognized: RecognizedSection | null },
  labels: Readonly<Record<RecognizedSection, string>>,
): string {
  return section.recognized === null ? section.name : labels[section.recognized];
}

export function filterPages(pages: readonly PageListItem[], filter: PageFilter): readonly PageListItem[] {
  const q = filter.q.trim().toLowerCase();
  return pages.filter(
    (page) =>
      (filter.workstream === "" || page.workstream === filter.workstream) &&
      (filter.type === "" || page.type === filter.type) &&
      (q === "" || [page.title, ...page.aliases].some((name) => name.toLowerCase().includes(q))),
  );
}

export type PageSort = "workstream" | "changed" | "uses";

export function sortPages(pages: readonly PageListItem[], sort: PageSort): PageListItem[] {
  if (sort === "changed") {
    return pages.toSorted((a, b) => (b.changed ?? "").localeCompare(a.changed ?? ""));
  }
  if (sort === "uses") {
    return pages.toSorted((a, b) => b.uses - a.uses);
  }
  return pages.toSorted((a, b) =>
    a.workstream === b.workstream
      ? 0
      : a.workstream === TOPICS
        ? 1
        : b.workstream === TOPICS
          ? -1
          : a.workstream.localeCompare(b.workstream),
  );
}
