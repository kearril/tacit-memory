import type { ActivityReport } from "../api/memory";
import type { components } from "../api/schema";

export type { ActivityReport };
type WorkstreamCount = components["schemas"]["WorkstreamCount"];

export interface HeatDay {
  readonly date: string;
  readonly total: number;
  readonly workstreams: readonly WorkstreamCount[];
  readonly unlabeled: number;
  readonly consolidated: boolean;
}

export type HeatLevel = 0 | 1 | 2 | 3 | 4;

export const HEAT_LEVEL_CLASS: Readonly<Record<HeatLevel, string>> = {
  0: "bg-heat-0",
  1: "bg-heat-1",
  2: "bg-heat-2",
  3: "bg-heat-3",
  4: "bg-heat-4",
};

const MS_PER_DAY = 86_400_000;

function dayNumber(date: string): number {
  const [year, month, day] = date.split("-").map(Number);
  return Date.UTC(year, month - 1, day) / MS_PER_DAY;
}

function dateOf(number: number): string {
  return new Date(number * MS_PER_DAY).toISOString().slice(0, 10);
}

export function fillWindow(report: ActivityReport): HeatDay[] {
  const listed = new Map(report.days.map((day) => [day.day, day]));
  const consolidated = new Set(report.consolidationDays);
  const days: HeatDay[] = [];
  for (let number = dayNumber(report.from); number <= dayNumber(report.to); number++) {
    const date = dateOf(number);
    const day = listed.get(date);
    const workstreams = day?.workstreams ?? [];
    const unlabeled = day?.unlabeled ?? 0;
    days.push({
      date,
      total: workstreams.reduce((sum, item) => sum + item.count, unlabeled),
      workstreams,
      unlabeled,
      consolidated: consolidated.has(date),
    });
  }
  return days;
}

export function calendarColumns(days: readonly HeatDay[]): (HeatDay | null)[][] {
  const columns: (HeatDay | null)[][] = [];
  for (let start = 0; start < days.length; start += 7) {
    const week: (HeatDay | null)[] = days.slice(start, start + 7);
    while (week.length < 7) {
      week.push(null);
    }
    columns.push(week);
  }
  return columns;
}

// Label column 0 only when its Monday falls in the first week of its month, avoiding a cramped partial-month label.
export function monthLabels(columns: readonly (readonly (HeatDay | null)[])[]): { column: number; date: string }[] {
  const labels: { column: number; date: string }[] = [];
  columns.forEach((week, column) => {
    const monday = week[0];
    if (monday === null) {
      return;
    }
    const month = monday.date.slice(0, 7);
    const previous = column === 0 ? null : columns[column - 1][0]?.date.slice(0, 7);
    if (column === 0 ? Number(monday.date.slice(8)) <= 7 : month !== previous) {
      labels.push({ column, date: monday.date });
    }
  });
  return labels;
}

export function dayLevel(total: number): HeatLevel {
  if (total <= 0) return 0;
  if (total <= 2) return 1;
  if (total <= 4) return 2;
  if (total <= 7) return 3;
  return 4;
}

interface HeatStats {
  readonly total: number;
  readonly activeDays: number;
  readonly longestStreak: number;
  readonly topWorkstream: WorkstreamCount | null;
}

export function statsOf(days: readonly HeatDay[]): HeatStats {
  let total = 0;
  let activeDays = 0;
  let streak = 0;
  let longestStreak = 0;
  const byWorkstream = new Map<string, number>();
  for (const day of days) {
    total += day.total;
    if (day.total > 0) {
      activeDays++;
      streak++;
      longestStreak = Math.max(longestStreak, streak);
    } else {
      streak = 0;
    }
    for (const item of day.workstreams) {
      byWorkstream.set(item.workstream, (byWorkstream.get(item.workstream) ?? 0) + item.count);
    }
  }

  let topWorkstream: WorkstreamCount | null = null;
  for (const [workstream, count] of [...byWorkstream].sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))) {
    if (topWorkstream === null || count > topWorkstream.count) {
      topWorkstream = { workstream, count };
    }
  }
  return { total, activeDays, longestStreak, topWorkstream };
}
