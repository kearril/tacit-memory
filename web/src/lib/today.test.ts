import { describe, expect, it } from "vitest";
import {
  type ActivityDay,
  buildChapters,
  dateKey,
  dateOf,
  dayMarks,
  daysBetween,
  type DaySession,
  headingKind,
  isNewer,
  periodOf,
  problemOf,
  relativeAge,
  shadeOf,
  shiftKey,
  summarize,
  type TacitStatus,
} from "./today";

// Local times, so the tests hold in any time zone they run in.
const at = (hour: number, minute = 0, day = 7) => new Date(2026, 11, day, hour, minute).toISOString();

function session(ended: string, machine = "workstation", client = "claude", title = "Hello."): DaySession {
  return { id: `${machine}/${client}/2026-12/${ended}`, machine, client, started: ended, ended, title };
}

const empty: ActivityDay = {
  date: "2026-12-07",
  sessions: [],
  writes: [],
  candidates: [],
  earlierCandidates: [],
};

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

describe("relativeAge", () => {
  it("classifies today, yesterday, days ago and older dates", () => {
    expect(relativeAge(at(9, 0, 7), "2026-12-07").kind).toBe("today");
    expect(relativeAge(at(22, 0, 6), "2026-12-07").kind).toBe("yesterday");
    expect(relativeAge(at(10, 0, 4), "2026-12-07")).toMatchObject({ kind: "daysAgo", days: 3 });
    expect(relativeAge(at(10, 0, 1), "2026-12-10")).toMatchObject({ kind: "date", days: 9 });
  });
});

describe("headingKind", () => {
  it("leads with sessions, then writes, then waiting rules, then quiet", () => {
    expect(headingKind(3, 2, 1)).toBe("sessions");
    expect(headingKind(0, 4, 1)).toBe("writes");
    expect(headingKind(0, 0, 2)).toBe("waiting");
    expect(headingKind(0, 0, 0)).toBe("quiet");
  });
});

describe("dayMarks", () => {
  it("projects sessions, writes and today's candidates onto the 24-hour horizon in order", () => {
    const day: ActivityDay = {
      ...empty,
      sessions: [session(at(0, 0))],
      writes: [{ at: at(12, 0), kind: "page-new", target: "web-v2", title: "Web rebuild", excerpt: "New layout." }],
    };
    const marks = dayMarks(day, [
      {
        number: 1,
        section: "Must",
        domain: null,
        trigger: null,
        tags: null,
        text: "Rehearse on staging.",
        added: at(23, 59),
      },
    ]);

    expect(marks.map((mark) => mark.kind)).toEqual(["chat", "note", "ask"]);
    expect(marks[0]?.position).toBeGreaterThanOrEqual(1);
    expect(marks[1]?.position).toBeCloseTo(50, 0);
    expect(marks[2]?.position).toBeLessThanOrEqual(99);
  });
});

describe("buildChapters", () => {
  const busyDay: ActivityDay = {
    ...empty,
    sessions: [
      session(at(1, 55), "workstation", "claude", "First late-night chat"),
      session(at(2, 18), "workstation", "omp", "Second late-night chat"),
      session(at(14, 10), "dev-box", "claude", "Afternoon debug"),
    ],
    writes: [
      {
        at: at(1, 58),
        kind: "ws-set",
        target: "my-app",
        title: null,
        excerpt: "Updated architecture state.",
      },
      {
        at: at(2, 21),
        kind: "ws-log",
        target: "my-app",
        title: null,
        excerpt: "Finished migration dry run.",
      },
      {
        at: at(2, 5),
        kind: "rule-add",
        target: null,
        title: null,
        excerpt: "Keep commit messages concise.",
      },
      {
        at: at(14, 30),
        kind: "page-new",
        target: "db-pool",
        title: "DB pool",
        excerpt: "Cap pool size at 20.",
      },
    ],
  };

  it("clusters events separated by more than 45 minutes into newest-first chapters", () => {
    const chapters = buildChapters(busyDay);

    expect(chapters).toHaveLength(2);
    expect(chapters[0]?.period).toBe("afternoon");
    expect(chapters[0]?.writeCount).toBe(1);
    expect(chapters[0]?.sessionCount).toBe(1);
    expect(chapters[1]?.period).toBe("night");
    expect(chapters[1]?.writeCount).toBe(3);
    expect(chapters[1]?.sessionCount).toBe(2);
  });

  it("folds same-target writes within a chapter and picks the highest-priority excerpt", () => {
    const night = buildChapters(busyDay)[1];

    expect(night?.notes).toHaveLength(2);
    const workstreamCard = night?.notes.find((card) => card.category === "workstream");
    expect(workstreamCard?.writes).toHaveLength(2);
    expect(workstreamCard?.kinds).toEqual(["ws-log", "ws-set"]);
    expect(workstreamCard?.excerpt).toBe("Finished migration dry run.");
    const ruleCard = night?.notes.find((card) => card.category === "rule");
    expect(ruleCard?.excerpt).toBe("Keep commit messages concise.");
  });

  it("groups chapter sessions by machine and counts clients", () => {
    const night = buildChapters(busyDay)[1];
    const machine = night?.chats[0];

    expect(machine?.machine).toBe("workstation");
    expect(machine?.sessions.map((item) => item.title)).toEqual(["Second late-night chat", "First late-night chat"]);
    expect(machine?.clients).toHaveLength(2);
  });

  it("filters by period or kind cleanly", () => {
    expect(buildChapters(busyDay, { period: "afternoon" }).map((chapter) => chapter.period)).toEqual(["afternoon"]);
    const notesOnly = buildChapters(busyDay, { filter: "note" });
    expect(notesOnly.every((chapter) => chapter.sessionCount === 0 && chapter.writeCount > 0)).toBe(true);
    expect(buildChapters(busyDay, { filter: "ask" })).toEqual([]);
  });
});

describe("summarize", () => {
  it("counts writes and names each workstream that moved once", () => {
    const summary = summarize(
      {
        ...empty,
        sessions: [session(at(9)), session(at(10))],
        writes: [
          { at: at(10), kind: "ws-log", target: "my-app", title: null, excerpt: "Shipped patch." },
          { at: at(11), kind: "ws-status", target: "my-app", title: null, excerpt: "paused" },
          { at: at(12), kind: "page-new", target: "db-upgrade", title: "DB upgrade", excerpt: "Plan." },
          { at: at(13), kind: "rule-add", target: null, title: null, excerpt: "Prefer small diffs." },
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
