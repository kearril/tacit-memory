import type { ServiceLogDays } from "../../api/logs";

export function dateOptions(days: Pick<ServiceLogDays, "today" | "dates">): readonly string[] {
  return [days.today, ...days.dates.filter((date) => date !== days.today)];
}

// Parse wall-clock time directly from the ISO text so a browser in another time zone shows the service's clock.
export function clockOf(time: string | null): string | undefined {
  const match = time === null ? null : /T(\d{2}:\d{2}:\d{2})(?:\.(\d+))?/.exec(time);
  if (match === null) {
    return undefined;
  }
  return `${match[1]}.${(match[2] ?? "").padEnd(3, "0").slice(0, 3)}`;
}
