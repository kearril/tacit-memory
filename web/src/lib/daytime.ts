/** Daytime runs from 06:00 to 18:00 in the browser's own time zone; the rest is night. */
export function isDaytime(at: Date): boolean {
  const hour = at.getHours();
  return hour >= 6 && hour < 18;
}
