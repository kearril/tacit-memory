import type { ActivityDayView, ActivityMonthView, ActivitySummaryView } from "../../api/memory";

export type TimelineEntry =
  | { readonly kind: "day"; readonly date: string; readonly activities: ActivityDayView["activities"] }
  | { readonly kind: "summary"; readonly summary: ActivitySummaryView };

export function timelineOf(view: ActivityMonthView, workstream: string | null): TimelineEntry[] {
  const days = view.days
    .map((day) => ({
      kind: "day" as const,
      date: day.date,
      activities:
        workstream === null ? day.activities : day.activities.filter((item) => item.workstream === workstream),
    }))
    .filter((day) => day.activities.length > 0);
  const months = view.summaries.filter((summary) => summary.kind !== "week");
  const weeks = view.summaries.filter((summary) => summary.kind === "week");

  // Laid out oldest first, each week after its last day, then reversed so each week summary heads its week.
  const oldestFirst: TimelineEntry[] = [];
  let next = 0;
  for (const day of days) {
    while (next < weeks.length && weeks[next].last < day.date) {
      oldestFirst.push({ kind: "summary", summary: weeks[next++] });
    }
    oldestFirst.push(day);
  }
  for (; next < weeks.length; next++) {
    oldestFirst.push({ kind: "summary", summary: weeks[next] });
  }
  return [...months.map((summary): TimelineEntry => ({ kind: "summary", summary })), ...oldestFirst.reverse()];
}

interface CalendarDay {
  readonly date: string;
  readonly count: number;
}

function dateOf(year: number, month: number, day: number): string {
  return `${String(year).padStart(4, "0")}-${String(month).padStart(2, "0")}-${String(day).padStart(2, "0")}`;
}

export function monthDays(month: string, counts: ReadonlyMap<string, number>): CalendarDay[] {
  const [year, number] = month.split("-").map(Number) as [number, number];
  const length = new Date(Date.UTC(year, number, 0)).getUTCDate();
  return Array.from({ length }, (_, index) => {
    const date = dateOf(year, number, index + 1);
    return { date, count: counts.get(date) ?? 0 };
  });
}

export function shiftMonth(month: string, delta: number): string {
  const [year, number] = month.split("-").map(Number) as [number, number];
  const shifted = new Date(Date.UTC(year, number - 1 + delta, 1));
  return dateOf(shifted.getUTCFullYear(), shifted.getUTCMonth() + 1, 1).slice(0, 7);
}
