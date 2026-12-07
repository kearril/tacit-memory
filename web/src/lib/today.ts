import type { components } from "../api/schema";

// The home page's reading of a day: everything here is in the browser's own time zone and holds no words, so the
// copy module can say it in any language.

export type ActivityDay = components["schemas"]["ActivityDay"];
export type DaySession = components["schemas"]["DaySession"];
export type DayWrite = components["schemas"]["DayWrite"];
export type DayCandidate = components["schemas"]["DayCandidate"];
export type TacitStatus = components["schemas"]["TacitStatus"];

/** The browser's time zone, as the API takes it (an IANA name such as Asia/Shanghai). */
export function browserZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone;
}

/** A day as YYYY-MM-DD, in local time. */
export function dateKey(at: Date): string {
  const month = String(at.getMonth() + 1).padStart(2, "0");
  const day = String(at.getDate()).padStart(2, "0");
  return `${at.getFullYear()}-${month}-${day}`;
}

/** Local midnight of a YYYY-MM-DD key, or null when the key is not a real date. */
export function dateOf(key: string): Date | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(key);
  if (!match) {
    return null;
  }
  const at = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
  return dateKey(at) === key ? at : null;
}

/** Local midnight of a key already known to be a date. */
export function dayOf(key: string): Date {
  const at = dateOf(key);
  if (!at) {
    throw new Error(`${key} is not a date.`);
  }
  return at;
}

/** The key of the day `days` after (or, negative, before) the given one. */
export function shiftKey(key: string, days: number): string {
  const at = dayOf(key);
  at.setDate(at.getDate() + days);
  return dateKey(at);
}

/** Whole days from one key to another: 1 when `to` is the day after `from`. */
export function daysBetween(from: string, to: string): number {
  const start = dateOf(from);
  const end = dateOf(to);
  if (!start || !end) {
    throw new Error(`${from} or ${to} is not a date.`);
  }
  // Rounded, so a day an hour short or long across a clock change still counts as one.
  return Math.round((end.getTime() - start.getTime()) / 86_400_000);
}

export type Period = "night" | "morning" | "afternoon" | "evening";

/** The part of the day a moment falls in: 0–6, 6–12, 12–18, 18–24. */
export function periodOf(at: Date): Period {
  const hour = at.getHours();
  return hour < 6 ? "night" : hour < 12 ? "morning" : hour < 18 ? "afternoon" : "evening";
}

export interface ClientCount {
  readonly client: string;
  readonly count: number;
}

/** The sessions of one part of the day on one machine, newest first. */
export interface ChatGroup {
  readonly period: Period;
  readonly machine: string;
  readonly latest: Date;
  readonly sessions: readonly DaySession[];
  readonly clients: readonly ClientCount[];
}

export function groupChats(sessions: readonly DaySession[]): ChatGroup[] {
  const groups = new Map<string, DaySession[]>();
  for (const session of sessions) {
    const key = `${periodOf(new Date(session.started))}\u0000${session.machine}`;
    groups.set(key, [...(groups.get(key) ?? []), session]);
  }
  return [...groups.values()].map((members) => {
    const sorted = [...members].sort((a, b) => Date.parse(b.started) - Date.parse(a.started));
    const counts = new Map<string, number>();
    for (const session of sorted) {
      counts.set(session.client, (counts.get(session.client) ?? 0) + 1);
    }
    const first = sorted[0]!;
    return {
      period: periodOf(new Date(first.started)),
      machine: first.machine,
      latest: new Date(first.started),
      sessions: sorted,
      clients: [...counts].map(([client, count]) => ({ client, count })).sort((a, b) => b.count - a.count),
    };
  });
}

export type Entry =
  | { readonly kind: "ask"; readonly at: Date; readonly candidate: DayCandidate }
  | { readonly kind: "note"; readonly at: Date; readonly write: DayWrite }
  | { readonly kind: "chat"; readonly at: Date; readonly group: ChatGroup };

export type Filter = "all" | "note" | "ask";

/** Two candidates are the same while their text and the moment they were added agree; numbers shift. */
export function candidateKey(candidate: DayCandidate): string {
  return `${candidate.added}\u0000${candidate.text}`;
}

/** The day's events, newest first; a filter keeps only what was written down, or only what waits for you. */
export function timeline(day: ActivityDay, candidates: readonly DayCandidate[], filter: Filter = "all"): Entry[] {
  const entries: Entry[] = [
    ...candidates.map((candidate) => ({ kind: "ask" as const, at: new Date(candidate.added), candidate })),
    ...day.writes.map((write) => ({ kind: "note" as const, at: new Date(write.at), write })),
    ...groupChats(day.sessions).map((group) => ({ kind: "chat" as const, at: group.latest, group })),
  ];
  return entries
    .filter((entry) => filter === "all" || entry.kind === filter)
    .sort((a, b) => b.at.getTime() - a.at.getTime());
}

const WORKSTREAM_WRITES = new Set(["ws-set", "ws-log", "ws-status"]);

/** What the summary under the heading counts: things written down, workstreams that moved, rules still waiting. */
export interface Summary {
  readonly sessions: number;
  readonly writes: number;
  readonly workstreams: readonly string[];
  readonly waiting: number;
}

export function summarize(day: ActivityDay, waiting: number): Summary {
  const workstreams = day.writes.flatMap((write) =>
    WORKSTREAM_WRITES.has(write.kind) && write.target !== null ? [write.target] : [],
  );
  return { sessions: day.sessions.length, writes: day.writes.length, workstreams: [...new Set(workstreams)], waiting };
}

/** The one thing wrong with the service that the status card leads with, or null when all is well. */
export type Problem =
  | {
      readonly kind: "repo";
      readonly repo: string;
      readonly state: "paused" | "offline";
      readonly message: string | null;
    }
  | { readonly kind: "model"; readonly role: "embedding" | "decision" };

/** Repositories first, as they stop memory from travelling; a model is only checked for being configured, never called. */
export function problemOf(status: TacitStatus): Problem | null {
  for (const repo of status.repos) {
    if (repo.state === "paused" || repo.state === "offline") {
      return { kind: "repo", repo: repo.repo, state: repo.state, message: repo.message };
    }
  }
  for (const role of ["embedding", "decision"] as const) {
    if (status[role].url.trim() === "" || status[role].model.trim() === "") {
      return { kind: "model", role };
    }
  }
  return null;
}

/** Whether a released version is newer than the one running; a pre-release is older than its own release. */
export function isNewer(latest: string, current: string): boolean {
  const parse = (version: string) => {
    const [core = "", pre] = version.replace(/^v/, "").split("-", 2);
    return { parts: core.split(".").map((part) => Number.parseInt(part, 10) || 0), pre: pre !== undefined };
  };
  const a = parse(latest);
  const b = parse(current);
  for (let i = 0; i < 3; i++) {
    const difference = (a.parts[i] ?? 0) - (b.parts[i] ?? 0);
    if (difference !== 0) {
      return difference > 0;
    }
  }
  return b.pre && !a.pre;
}

/** How dark a day's square is: 0 for none, then 1–4 as conversations add up. */
export function shadeOf(sessions: number): 0 | 1 | 2 | 3 | 4 {
  return sessions === 0 ? 0 : sessions <= 2 ? 1 : sessions <= 5 ? 2 : sessions <= 9 ? 3 : 4;
}
