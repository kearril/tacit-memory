import type { components } from "../api/schema";

// The home page's reading of a day: everything here is in the browser's own time zone and holds no words, so the
// copy module can say it in any language.

export type ActivityDay = components["schemas"]["ActivityDay"];
export type DaySession = components["schemas"]["DaySession"];
export type DayWrite = components["schemas"]["DayWrite"];
export type DayCandidate = components["schemas"]["DayCandidate"];
export type TacitStatus = components["schemas"]["TacitStatus"];

/** Gap between consecutive events that begins a new working chapter on the day spread. */
export const CHAPTER_GAP_MS = 45 * 60_000;

export const PERIODS: readonly Period[] = ["night", "morning", "afternoon", "evening"];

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

export type Filter = "all" | "note" | "ask";

/** Two candidates are the same while their text and the moment they were added agree; numbers shift. */
export function candidateKey(candidate: DayCandidate): string {
  return `${candidate.added}\u0000${candidate.text}`;
}

export type RelativeAge =
  | { readonly kind: "today"; readonly date: Date }
  | { readonly kind: "yesterday"; readonly date: Date }
  | { readonly kind: "daysAgo"; readonly days: number; readonly date: Date }
  | { readonly kind: "date"; readonly days: number; readonly date: Date };

/** How many local calendar days before `referenceKey` a candidate was added. */
export function relativeAge(added: string, referenceKey: string): RelativeAge {
  const date = new Date(added);
  const days = daysBetween(dateKey(date), referenceKey);
  if (days <= 0) {
    return { kind: "today", date };
  }
  if (days === 1) {
    return { kind: "yesterday", date };
  }
  if (days <= 6) {
    return { kind: "daysAgo", days, date };
  }
  return { kind: "date", days, date };
}

export type HeadingKind = "sessions" | "writes" | "waiting" | "quiet";

/** Picks the day's leading headline so a day with writes or waiting rules never announces "0 conversations". */
export function headingKind(sessions: number, writes: number, waiting: number): HeadingKind {
  if (sessions > 0) {
    return "sessions";
  }
  if (writes > 0) {
    return "writes";
  }
  if (waiting > 0) {
    return "waiting";
  }
  return "quiet";
}

export interface DayMark {
  readonly id: string;
  readonly kind: "chat" | "note" | "ask";
  readonly at: Date;
  readonly period: Period;
  /** Horizontal percentage across the 24-hour local day, inset slightly so edge marks stay inside the track. */
  readonly position: number;
  readonly label: string;
}

function dayPosition(at: Date): number {
  const minutes = at.getHours() * 60 + at.getMinutes() + at.getSeconds() / 60;
  const pct = (minutes / (24 * 60)) * 100;
  return Math.min(98.6, Math.max(1.4, pct));
}

/** Projects the day's own events onto the 24-hour daylight horizon, chronologically ascending. */
export function dayMarks(day: ActivityDay, todayCandidates: readonly DayCandidate[]): DayMark[] {
  const marks: DayMark[] = [];
  for (const session of day.sessions) {
    const at = new Date(session.started);
    marks.push({
      id: `chat:${session.id}`,
      kind: "chat",
      at,
      period: periodOf(at),
      position: dayPosition(at),
      label: session.first,
    });
  }
  day.writes.forEach((write, index) => {
    const at = new Date(write.at);
    marks.push({
      id: `note:${write.at}:${write.kind}:${write.target ?? ""}:${index}`,
      kind: "note",
      at,
      period: periodOf(at),
      position: dayPosition(at),
      label: write.title ?? write.target ?? write.excerpt ?? write.kind,
    });
  });
  for (const candidate of todayCandidates) {
    const at = new Date(candidate.added);
    marks.push({
      id: `ask:${candidateKey(candidate)}`,
      kind: "ask",
      at,
      period: periodOf(at),
      position: dayPosition(at),
      label: candidate.text,
    });
  }
  return marks.sort((a, b) => a.at.getTime() - b.at.getTime());
}

export type NoteCategory = "workstream" | "page" | "rule" | "other";

/** One or more writes to the same target folded together inside a working chapter. */
export interface NoteCard {
  readonly id: string;
  readonly category: NoteCategory;
  readonly target: string | null;
  readonly title: string | null;
  /** Folded writes, newest first. */
  readonly writes: readonly DayWrite[];
  /** Distinct op kinds among the folded writes, newest first. */
  readonly kinds: readonly string[];
  readonly latest: Date;
  readonly excerpt: string | null;
}

export interface MachineChats {
  readonly machine: string;
  /** Sessions on this machine in this chapter, newest first. */
  readonly sessions: readonly DaySession[];
  /** Client breakdown, most frequent first. */
  readonly clients: readonly ClientCount[];
}

/** A natural working chapter: events separated by at most `CHAPTER_GAP_MS`. */
export interface Chapter {
  readonly id: string;
  readonly start: Date;
  readonly end: Date;
  readonly period: Period;
  readonly notes: readonly NoteCard[];
  readonly chats: readonly MachineChats[];
  readonly writeCount: number;
  readonly sessionCount: number;
}

const EXCERPT_PRIORITY: Record<string, number> = {
  "ws-log": 5,
  "rule-add": 5,
  "page-new": 4,
  "page-supersede": 4,
  "page-update": 4,
  "ws-set": 3,
  "ws-status": 2,
};

function categoryOf(kind: string): NoteCategory {
  if (kind.startsWith("ws-")) {
    return "workstream";
  }
  if (kind.startsWith("page-")) {
    return "page";
  }
  if (kind === "rule-add") {
    return "rule";
  }
  return "other";
}

function foldNotes(writes: readonly DayWrite[]): NoteCard[] {
  const sorted = [...writes].sort((a, b) => Date.parse(b.at) - Date.parse(a.at));
  const grouped = new Map<string, DayWrite[]>();
  sorted.forEach((write, index) => {
    const category = categoryOf(write.kind);
    const key =
      (category === "workstream" || category === "page") && write.target !== null
        ? `${category}:${write.target}`
        : `${category}:${write.at}:${index}`;
    const bucket = grouped.get(key);
    if (bucket) {
      bucket.push(write);
    } else {
      grouped.set(key, [write]);
    }
  });

  const cards: NoteCard[] = [];
  for (const [key, members] of grouped) {
    const first = members[0];
    if (!first) {
      continue;
    }
    const category = categoryOf(first.kind);
    const kinds = [...new Set(members.map((item) => item.kind))];
    const title = members.find((item) => item.title !== null)?.title ?? null;
    const bestExcerpt =
      [...members]
        .filter((item): item is DayWrite & { readonly excerpt: string } => Boolean(item.excerpt))
        .sort((a, b) => {
          const priority = (EXCERPT_PRIORITY[b.kind] ?? 1) - (EXCERPT_PRIORITY[a.kind] ?? 1);
          return priority !== 0 ? priority : Date.parse(b.at) - Date.parse(a.at);
        })[0]?.excerpt ?? null;
    cards.push({
      id: `${key}:${first.at}`,
      category,
      target: first.target,
      title,
      writes: members,
      kinds,
      latest: new Date(first.at),
      excerpt: bestExcerpt,
    });
  }
  return cards.sort((a, b) => b.latest.getTime() - a.latest.getTime());
}

function groupByMachine(sessions: readonly DaySession[]): MachineChats[] {
  const byMachine = new Map<string, DaySession[]>();
  for (const session of sessions) {
    const bucket = byMachine.get(session.machine);
    if (bucket) {
      bucket.push(session);
    } else {
      byMachine.set(session.machine, [session]);
    }
  }
  return [...byMachine.entries()]
    .map(([machine, list]) => {
      const sorted = [...list].sort((a, b) => Date.parse(b.started) - Date.parse(a.started));
      const counts = new Map<string, number>();
      for (const session of sorted) {
        counts.set(session.client, (counts.get(session.client) ?? 0) + 1);
      }
      return {
        machine,
        sessions: sorted,
        clients: [...counts].map(([client, count]) => ({ client, count })).sort((a, b) => b.count - a.count),
      };
    })
    .sort((a, b) => Date.parse(b.sessions[0]?.started ?? "") - Date.parse(a.sessions[0]?.started ?? ""));
}

type ChapterItem =
  | { readonly kind: "note"; readonly at: Date; readonly write: DayWrite }
  | { readonly kind: "chat"; readonly at: Date; readonly session: DaySession };

/**
 * Clusters the day's writes and sessions into natural working chapters (newest first), folding consecutive writes to
 * the same workstream or page within each chapter into a single card.
 */
export function buildChapters(
  day: ActivityDay,
  {
    filter = "all",
    period = null,
    gapMs = CHAPTER_GAP_MS,
  }: { readonly filter?: Filter; readonly period?: Period | null; readonly gapMs?: number } = {},
): Chapter[] {
  if (filter === "ask") {
    return [];
  }
  const items: ChapterItem[] = [];
  for (const write of day.writes) {
    const at = new Date(write.at);
    if (period === null || periodOf(at) === period) {
      items.push({ kind: "note", at, write });
    }
  }
  if (filter === "all") {
    for (const session of day.sessions) {
      const at = new Date(session.started);
      if (period === null || periodOf(at) === period) {
        items.push({ kind: "chat", at, session });
      }
    }
  }
  const first = items[0];
  if (!first) {
    return [];
  }
  items.sort((a, b) => a.at.getTime() - b.at.getTime());

  const buckets: ChapterItem[][] = [];
  for (const current of items) {
    const lastBucket = buckets[buckets.length - 1];
    const prev = lastBucket?.[lastBucket.length - 1];
    if (!lastBucket || !prev || current.at.getTime() - prev.at.getTime() > gapMs) {
      buckets.push([current]);
    } else {
      lastBucket.push(current);
    }
  }

  return buckets
    .flatMap((bucket) => {
      const firstItem = bucket[0];
      const lastItem = bucket[bucket.length - 1];
      if (!firstItem || !lastItem) {
        return [];
      }
      const start = firstItem.at;
      const end = lastItem.at;
      const writes = bucket.flatMap((item) => (item.kind === "note" ? [item.write] : []));
      const sessions = bucket.flatMap((item) => (item.kind === "chat" ? [item.session] : []));
      return [
        {
          id: `${start.toISOString()}-${end.toISOString()}`,
          start,
          end,
          period: periodOf(end),
          notes: foldNotes(writes),
          chats: groupByMachine(sessions),
          writeCount: writes.length,
          sessionCount: sessions.length,
        },
      ];
    })
    .sort((a, b) => b.end.getTime() - a.end.getTime());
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
    if (status[role] === null) {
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
