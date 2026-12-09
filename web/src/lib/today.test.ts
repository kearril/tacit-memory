import { describe, expect, it } from "vitest";
import {
  type ActivityDay,
  dateKey,
  dateOf,
  daysBetween,
  type DaySession,
  groupChats,
  isNewer,
  periodOf,
  problemOf,
  shadeOf,
  shiftKey,
  summarize,
  type TacitStatus,
  timeline,
} from "./today";

// Local times, so the tests hold in any time zone they run in.
const at = (hour: number, minute = 0) => new Date(2026, 11, 7, hour, minute).toISOString();

function session(started: string, machine = "workstation", client = "claude"): DaySession {
  return { id: `${machine}/${client}/2026-12/${started}`, machine, client, started, first: "Hello." };
}

const empty: ActivityDay = { date: "2026-12-07", sessions: [], writes: [], candidates: [] };

describe("dates", () => {
  it("keys a moment by its local day", () => {
    expect(dateKey(new Date(2026, 0, 5, 23, 59))).toBe("2026-01-05");
  });

  it("refuses keys that are not real dates", () => {
    expect(dateOf("2026-02-30")).toBeNull();
    expect(dateOf("yesterday")).toBeNull();
    expect(dateOf("2026-12-07")?.getDate()).toBe(7);
  });

  it("moves across months and counts days between keys", () => {
    expect(shiftKey("2026-12-01", -1)).toBe("2026-11-30");
    expect(daysBetween("2026-11-30", "2026-12-07")).toBe(7);
  });
});

describe("periodOf", () => {
  it("splits the day at 6, 12 and 18", () => {
    expect([0, 5, 6, 11, 12, 17, 18, 23].map((hour) => periodOf(new Date(2026, 11, 7, hour)))).toEqual([
      "night",
      "night",
      "morning",
      "morning",
      "afternoon",
      "afternoon",
      "evening",
      "evening",
    ]);
  });
});

describe("groupChats", () => {
  it("merges sessions by part of the day and machine, counting each client", () => {
    const groups = groupChats([
      session(at(19, 30), "workstation", "omp"),
      session(at(21, 12)),
      session(at(20, 5)),
      session(at(20, 0), "dev-box"),
      session(at(9, 15)),
    ]);

    expect(groups.map((group) => [group.period, group.machine, group.sessions.length])).toEqual([
      ["evening", "workstation", 3],
      ["evening", "dev-box", 1],
      ["morning", "workstation", 1],
    ]);
    expect(groups[0]!.clients).toEqual([
      { client: "claude", count: 2 },
      { client: "omp", count: 1 },
    ]);
    expect(groups[0]!.sessions[0]!.started).toBe(at(21, 12));
  });
});

describe("timeline", () => {
  const day: ActivityDay = {
    ...empty,
    sessions: [session(at(9, 15))],
    writes: [{ at: at(18, 5), kind: "page-new", target: "web-v2", title: "Web rebuild" }],
  };
  const candidates = [
    {
      number: 1,
      section: "Must",
      domain: null,
      trigger: null,
      tags: null,
      text: "Rehearse on staging.",
      added: at(21, 40),
    },
  ];

  it("lists every kind of event newest first", () => {
    expect(timeline(day, candidates).map((entry) => entry.kind)).toEqual(["ask", "note", "chat"]);
  });

  it("keeps only one kind under a filter", () => {
    expect(timeline(day, candidates, "note").map((entry) => entry.kind)).toEqual(["note"]);
    expect(timeline(day, candidates, "ask").map((entry) => entry.kind)).toEqual(["ask"]);
  });
});

describe("summarize", () => {
  it("counts writes and names each workstream that moved once", () => {
    const summary = summarize(
      {
        ...empty,
        sessions: [session(at(9)), session(at(10))],
        writes: [
          { at: at(10), kind: "ws-log", target: "my-app", title: null },
          { at: at(11), kind: "ws-status", target: "my-app", title: null },
          { at: at(12), kind: "page-new", target: "db-upgrade", title: null },
          { at: at(13), kind: "rule-add", target: null, title: null },
        ],
      },
      2,
    );

    expect(summary).toEqual({ sessions: 2, writes: 4, workstreams: ["my-app"], waiting: 2 });
  });
});

describe("problemOf", () => {
  const healthy: TacitStatus = {
    files: { home: "/home/me/.tacit", config: "/home/me/.tacit/config.yaml", logs: "/home/me/.tacit/logs" },
    version: "2.0.0",
    machine: "workstation",
    description: null,
    repos: [
      { repo: "memory", path: "/m", state: "synced", ahead: 3, message: null, pulled: false },
      { repo: "raw", path: "/r", state: "local", ahead: 0, message: null, pulled: false },
    ],
    candidates: 0,
    embedding: { url: "http://127.0.0.1:9/v1", model: "stub", key: null },
    decision: { url: "http://127.0.0.1:9/v1", model: "stub", key: null },
    transcripts: 0,
    clients: [],
    listener: null,
    restartNeeded: false,
    restartProblem: null,
  };

  it("finds nothing wrong when commits merely wait to be pushed", () => {
    expect(problemOf(healthy)).toBeNull();
  });

  it("leads with a repository that stopped syncing", () => {
    const status = {
      ...healthy,
      repos: [healthy.repos[0]!, { ...healthy.repos[1]!, state: "paused" as const, message: "Pull conflicted." }],
    };

    expect(problemOf(status)).toEqual({ kind: "repo", repo: "raw", state: "paused", message: "Pull conflicted." });
  });

  it("names a model that is not configured", () => {
    expect(problemOf({ ...healthy, decision: null })).toEqual({
      kind: "model",
      role: "decision",
    });
  });
});

describe("isNewer", () => {
  it("compares release numbers part by part", () => {
    expect(isNewer("2.1.0", "2.0.9")).toBe(true);
    expect(isNewer("2.0.0", "2.0.0")).toBe(false);
    expect(isNewer("1.9.9", "2.0.0")).toBe(false);
  });

  it("counts a release as newer than its own pre-release", () => {
    expect(isNewer("1.1.1", "1.1.1-alpha.0.20")).toBe(true);
    expect(isNewer("1.1.0", "1.1.1-alpha.0.20")).toBe(false);
  });
});

describe("shadeOf", () => {
  it("darkens as conversations add up", () => {
    expect([0, 1, 3, 7, 12].map(shadeOf)).toEqual([0, 1, 2, 3, 4]);
  });
});
