import type { BriefPage, BriefPageGroup, PageType } from "../../api/memory";
import { type ActivityReport, calendarColumns, fillWindow, type HeatLevel } from "../../lib/heatmap";

export const MINI_WEEKS = 26;

interface WorkstreamWeek {
  readonly monday: string;
  readonly count: number;
}

export function workstreamWeeks(report: ActivityReport, workstream: string): WorkstreamWeek[] {
  return calendarColumns(fillWindow(report))
    .slice(-MINI_WEEKS)
    .map((week) => ({
      monday: week[0]?.date ?? "",
      count: week.reduce(
        (sum, day) => sum + (day?.workstreams.find((item) => item.workstream === workstream)?.count ?? 0),
        0,
      ),
    }));
}

export function weekLevel(count: number): HeatLevel {
  if (count <= 0) return 0;
  if (count <= 3) return 1;
  if (count <= 7) return 2;
  if (count <= 14) return 3;
  return 4;
}

export type DirectorySort = "type" | "changed" | "uses";

interface DirectoryRow {
  readonly type: PageType | null;
  readonly page: BriefPage;
}

export function directoryRows(groups: readonly BriefPageGroup[], sort: DirectorySort): DirectoryRow[] {
  const rows = groups.flatMap((group) => group.pages.map((page) => ({ type: group.type, page })));
  if (sort === "changed") {
    return rows.toSorted((a, b) => (b.page.changed ?? "").localeCompare(a.page.changed ?? ""));
  }
  if (sort === "uses") {
    return rows.toSorted((a, b) => b.page.uses - a.page.uses);
  }
  return rows;
}

const LIST_MARKER = /^\s*(?:[-*+]|\d+\.)\s+/u;

export function openItemText(line: string): string {
  return line.replace(LIST_MARKER, "");
}
