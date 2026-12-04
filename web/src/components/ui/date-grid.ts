// All date arithmetic stays in UTC so fixed 86_400_000 ms day stepping is DST-safe.
const MS_PER_DAY = 86_400_000;

function timeOf(date: string): number {
  const [year, month, day] = date.split("-").map(Number) as [number, number, number];
  return Date.UTC(year, month - 1, day);
}

function dateOfTime(time: number): string {
  return new Date(time).toISOString().slice(0, 10);
}

export function isDate(value: string): boolean {
  return /^\d{4}-\d{2}-\d{2}$/.test(value) && dateOfTime(timeOf(value)) === value;
}

export function addDays(date: string, days: number): string {
  return dateOfTime(timeOf(date) + days * MS_PER_DAY);
}

export function addMonths(date: string, months: number): string {
  const [year, month, day] = date.split("-").map(Number) as [number, number, number];
  const first = new Date(Date.UTC(year, month - 1 + months, 1));
  const length = new Date(Date.UTC(first.getUTCFullYear(), first.getUTCMonth() + 1, 0)).getUTCDate();
  return dateOfTime(Date.UTC(first.getUTCFullYear(), first.getUTCMonth(), Math.min(day, length)));
}

export function monthOf(date: string): string {
  return date.slice(0, 7);
}

export function monthWeeks(date: string): string[][] {
  const first = `${monthOf(date)}-01`;
  const start = addDays(first, -((new Date(timeOf(first)).getUTCDay() + 6) % 7));
  const last = addDays(addMonths(first, 1), -1);
  const weeks: string[][] = [];
  for (let monday = start; monday <= last; monday = addDays(monday, 7)) {
    weeks.push(Array.from({ length: 7 }, (_, index) => addDays(monday, index)));
  }
  return weeks;
}

export function today(): string {
  const now = new Date();
  return dateOfTime(Date.UTC(now.getFullYear(), now.getMonth(), now.getDate()));
}
