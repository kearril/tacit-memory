import { describe, expect, it } from "vitest";
import {
  listItems,
  markedWords,
  parseHistory,
  parseLog,
  parsePersona,
  parseTranscriptLine,
  parseWorkstream,
  plainExcerpt,
  splitFrontMatter,
  splitSections,
} from "./memory";

describe("splitFrontMatter", () => {
  it("reads the header's fields and leaves the body after it", () => {
    const { fields, body } = splitFrontMatter('---\nstatus: active\nsummary: "Ship v2"\n---\n\n## State\nGoing.\n');
    expect(Object.fromEntries(fields)).toEqual({ status: "active", summary: "Ship v2" });
    expect(body).toBe("\n## State\nGoing.\n");
  });

  it("takes a file without a header as all body", () => {
    expect(splitFrontMatter("## Must\n- a\n")).toEqual({ fields: new Map(), body: "## Must\n- a\n" });
  });
});

describe("splitSections", () => {
  it("does not split at a heading inside fenced code", () => {
    const sections = splitSections("## A\n```md\n## not a heading\n```\n## B\nb");
    expect(sections.map((section) => section.heading)).toEqual(["A", "B"]);
    expect(sections[0]?.body).toContain("## not a heading");
  });
});

describe("listItems", () => {
  it("keeps an item's indented lines with it, and text outside a list as an item of its own", () => {
    expect(listItems("- one\n  more of one\n- two\n\nA loose line.")).toEqual([
      "one\nmore of one",
      "two",
      "A loose line.",
    ]);
  });
});

describe("parsePersona", () => {
  const persona = `# Persona

## Defaults
- {workstation,claude|omp} Keep output short.

## Must
- Never push to main.

## Notes
- Something of my own.

## Domain: network-proxy
Trigger: When editing proxy rules.

### Must
- {home-server} Never expose loopback proxies.

## Domain: empty
`;

  it("puts the four standing parts first in their usual order, then the file's own", () => {
    expect(parsePersona(persona).parts.map((part) => part.name)).toEqual(["Must", "Defaults", "Notes"]);
  });

  it("splits a rule's scope into AND clauses of OR choices", () => {
    const defaults = parsePersona(persona).parts.find((part) => part.name === "Defaults");
    expect(defaults?.rules).toEqual([{ scope: [["workstation"], ["claude", "omp"]], text: "Keep output short." }]);
  });

  it("reads each domain with its trigger and its parts", () => {
    expect(parsePersona(persona).domains).toEqual([
      {
        name: "network-proxy",
        trigger: "When editing proxy rules.",
        parts: [{ name: "Must", rules: [{ scope: [["home-server"]], text: "Never expose loopback proxies." }] }],
      },
      { name: "empty", trigger: null, parts: [] },
    ]);
  });

  it("does not take braces that are not a scope prefix for one", () => {
    const rules = parsePersona('## Defaults\n- {"a": 1} is JSON.\n').parts[0]?.rules;
    expect(rules).toEqual([{ scope: null, text: '{"a": 1} is JSON.' }]);
  });
});

describe("parseLog", () => {
  it("reads date and machine from tacit's own lines, newest first, and keeps other lines whole", () => {
    expect(parseLog("- 2026-12-01 (box): Started.\n- 2026-12-02 (laptop): Went on.\n- Wrote by hand.")).toEqual([
      { date: null, machine: null, text: "Wrote by hand." },
      { date: "2026-12-02", machine: "laptop", text: "Went on." },
      { date: "2026-12-01", machine: "box", text: "Started." },
    ]);
  });
});

describe("parseWorkstream", () => {
  it("separates the log from the other sections", () => {
    const ws = parseWorkstream(
      "---\nstatus: paused\n---\n\n## State\nWaiting.\n\n## Experiments\nNone yet.\n\n## Log\n- 2026-12-01 (box): Paused.\n",
    );
    expect(ws.status).toBe("paused");
    expect(ws.summary).toBeNull();
    expect(ws.sections.map((section) => section.heading)).toEqual(["State", "Experiments"]);
    expect(ws.log).toHaveLength(1);
  });
});

describe("parseHistory", () => {
  it("reads each commit's day, subject and the lines it added and removed", () => {
    const history = [
      "commit a1b2c3d",
      "Date: 2026-12-09",
      "",
      "    page: update cache",
      "",
      "diff --git a/pages/cache.md b/pages/cache.md",
      "index 111..222 100644",
      "--- a/pages/cache.md",
      "+++ b/pages/cache.md",
      "@@ -1,3 +1,3 @@",
      " ## Decision",
      "-Use Redis.",
      "+Use Valkey.",
      "commit 9f8e7d6",
      "Date: 2026-12-01",
      "",
      "    page: new cache",
      "",
    ].join("\n");
    expect(parseHistory(history)).toEqual([
      {
        hash: "a1b2c3d",
        date: "2026-12-09",
        subject: "page: update cache",
        lines: [
          { kind: "context", text: "## Decision" },
          { kind: "removed", text: "Use Redis." },
          { kind: "added", text: "Use Valkey." },
        ],
      },
      { hash: "9f8e7d6", date: "2026-12-01", subject: "page: new cache", lines: [] },
    ]);
  });
});

describe("parseTranscriptLine", () => {
  it("reads turns and tool calls, and nothing from a line it cannot read", () => {
    expect(parseTranscriptLine('{"ts":"2026-12-01T08:00:00Z","role":"user","text":"Hi"}', 3)).toEqual({
      line: 3,
      role: "user",
      at: "2026-12-01T08:00:00Z",
      text: "Hi",
    });
    expect(parseTranscriptLine('{"role":"tool","summary":"bash: ls"}', 4)).toEqual({
      line: 4,
      role: "tool",
      at: null,
      summary: "bash: ls",
    });
    expect(parseTranscriptLine("not json", 5)).toBeNull();
    expect(parseTranscriptLine('{"role":"system","text":"x"}', 6)).toBeNull();
  });
});

describe("plainExcerpt", () => {
  it("drops markdown marks and headings, and names links by their label", () => {
    expect(
      plainExcerpt(
        "## Decision\n- Use `Valkey`, see [[cache-old|the old page]].\n\n| a | b |\n| --- | --- |\n| 1 | 2 |",
      ),
    ).toBe("Use Valkey, see the old page. a · b 1 · 2");
  });
});

describe("markedWords", () => {
  it("marks a Chinese phrase whole and by each pair of characters, longest first", () => {
    expect(markedWords("检索精排 bge")).toEqual(["检索精排", "bge", "检索", "索精", "精排"]);
  });
});
