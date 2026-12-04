import type { ServiceLogDay, ServiceLogEntry } from "../../api/logs";
import { applyFilters } from "./filter";
import { type LogFilters } from "../../lib/routes";

export const FOLLOW_INTERVAL = 2000;
const BOTTOM_TOLERANCE = 48;

export interface HeldLog {
  readonly entries: readonly ServiceLogEntry[];
  readonly next: number;
}

export function appendPage(held: HeldLog, page: ServiceLogDay): HeldLog {
  if (page.entries.length === 0 && page.next === held.next) {
    return held;
  }
  return { entries: [...held.entries, ...page.entries], next: page.next };
}

export function dayTurned(page: ServiceLogDay): string | undefined {
  return page.today > page.date ? page.today : undefined;
}

export function isAtBottom(view: {
  readonly scrollTop: number;
  readonly clientHeight: number;
  readonly scrollHeight: number;
}): boolean {
  return view.scrollHeight - view.scrollTop - view.clientHeight <= BOTTOM_TOLERANCE;
}

export function unseenOf(fresh: readonly ServiceLogEntry[], filters: LogFilters): number {
  return applyFilters(fresh, filters).length;
}
