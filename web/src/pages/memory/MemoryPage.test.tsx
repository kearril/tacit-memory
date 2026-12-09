import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import type { components } from "../../api/schema";
import { copy } from "../../copy";
import { fakeMemory } from "./fake-memory";
import { MemoryPage } from "./MemoryPage";

const text = copy.memory;

// jsdom lays nothing out: no IntersectionObserver and no scrolling. The reader's sentinel is reported as seen by hand.
let seen: (() => void) | null = null;
const scrolledTo: string[] = [];

beforeEach(() => {
  seen = null;
  scrolledTo.length = 0;
  vi.stubGlobal(
    "IntersectionObserver",
    class {
      constructor(private readonly report: (entries: { isIntersecting: boolean }[]) => void) {}
      observe() {
        seen = () => this.report([{ isIntersecting: true }]);
      }
      disconnect() {
        seen = null;
      }
    },
  );
  Element.prototype.scrollIntoView = function (this: Element) {
    scrolledTo.push(this.id);
  };
  // Only the clock is fixed, so the stale check has a today; timers stay real for the user events.
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date("2026-12-09T12:00:00"));
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

function open(path: string) {
  const queries = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter([{ path: "/memory/*", element: <MemoryPage /> }], { initialEntries: [path] });
  render(
    <QueryClientProvider client={queries}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return router;
}

test("the memory page opens on the persona, and an unknown part leads back to it", async () => {
  fakeMemory();
  const router = open("/memory");
  expect(await screen.findByText(text.persona.lead)).toBeTruthy();
  expect(router.state.location.pathname).toBe("/memory/persona");

  await router.navigate("/memory/nothing-here");
  await waitFor(() => expect(router.state.location.pathname).toBe("/memory/persona"));
});

test("each tab has its own address", async () => {
  fakeMemory();
  const router = open("/memory/persona");
  await screen.findByText(text.persona.lead);
  const tabs = screen.getByRole("navigation", { name: text.sections });
  for (const [name, path] of [
    [text.tabs.workstreams, "/memory/workstreams"],
    [text.tabs.pages, "/memory/pages"],
    [text.tabs.raw, "/memory/raw"],
    [text.tabs.persona, "/memory/persona"],
  ] as const) {
    await userEvent.click(within(tabs).getByRole("link", { name }));
    expect(router.state.location.pathname).toBe(path);
  }
});

test("a page or workstream that does not exist says so", async () => {
  fakeMemory();
  const router = open("/memory/pages/nope");
  expect(await screen.findByText(text.pages.notFound("nope"))).toBeTruthy();
  await router.navigate("/memory/workstreams/nope");
  expect(await screen.findByText(text.workstreams.notFound("nope"))).toBeTruthy();
});

test("the persona shows its four standing parts by their own names, with the scope a rule holds in", async () => {
  fakeMemory();
  open("/memory/persona");
  await screen.findByText(text.persona.lead);
  const headings = screen.getAllByRole("heading").map((heading) => heading.textContent);
  const order = ["Must", "Defaults", "About me", "Capabilities"].map((name) =>
    headings.findIndex((heading) => heading?.includes(name)),
  );
  expect(order.every((at) => at >= 0)).toBe(true);
  expect([...order].sort((a, b) => a - b)).toEqual(order.toSorted((a, b) => a - b));

  const scope = screen.getByLabelText(text.persona.onlyOn);
  expect(scope.textContent).toContain("workstation");
  expect(scope.textContent).toContain(`claude${text.persona.or}omp`);
  expect(screen.getByText("Keep output short.")).toBeTruthy();
});

test("a domain's rules stay folded until opened", async () => {
  fakeMemory();
  open("/memory/persona");
  const domain = await screen.findByRole("button", { name: /network-proxy/ });
  expect(domain.getAttribute("aria-expanded")).toBe("false");
  await userEvent.click(domain);
  expect(domain.getAttribute("aria-expanded")).toBe("true");
  expect(screen.getByText("Check the exit address after every change.")).toBeTruthy();
});

test("without a persona file the page says how to make one", async () => {
  const memory = fakeMemory();
  memory.persona = null;
  open("/memory/persona");
  expect(await screen.findByText(text.persona.missing)).toBeTruthy();
});

test("workstreams are grouped by status, and the finished ones stay folded", async () => {
  fakeMemory();
  open("/memory/workstreams");
  const list = await screen.findByRole("navigation", { name: text.tabs.workstreams });
  const folded = (name: RegExp) => within(list).getByRole("link", { name }).closest("[inert]") !== null;
  await within(list).findByRole("link", { name: /tacit/ });
  expect([folded(/tacit/), folded(/arena/), folded(/blog/)]).toEqual([false, false, true]);

  await userEvent.click(within(list).getByRole("button", { name: new RegExp(text.workstreams.statuses.done ?? "") }));
  expect(folded(/blog/)).toBe(false);
});

test("a workstream shows its sections and its log newest first", async () => {
  fakeMemory();
  open("/memory/workstreams/tacit");
  expect(await screen.findByText("Building the memory page.")).toBeTruthy();
  expect(screen.getByRole("heading", { name: "Experiments" })).toBeTruthy();
  const log = screen.getByRole("heading", { name: text.workstreams.log }).closest("section");
  const entries = within(log as HTMLElement)
    .getAllByRole("listitem")
    .map((item) => item.textContent);
  expect(entries[0]).toContain("Settings page done.");
  expect(entries[1]).toContain("Started.");
});

test("changing a workstream's status sends it to the service and says it is done", async () => {
  const memory = fakeMemory();
  open("/memory/workstreams/tacit");
  await screen.findByText("Building the memory page.");
  await userEvent.click(screen.getByRole("button", { name: text.workstreams.status }));
  const paused = text.workstreams.statuses.paused ?? "";
  await userEvent.click(screen.getByRole("menuitem", { name: text.workstreams.setStatus(paused) }));

  expect(await screen.findByText(text.workstreams.statusChanged(paused))).toBeTruthy();
  expect(memory.sentTo("PUT", "/api/workstreams/tacit/status").map((sent) => sent.body)).toEqual([
    { status: "paused" },
  ]);
});

function listed() {
  const list = screen.getByRole("navigation", { name: text.tabs.pages });
  return within(list)
    .queryAllByRole("link")
    .map((link) => link.getAttribute("href"));
}

test("pages are listed newest verified first, without the overturned ones unless asked", async () => {
  fakeMemory();
  open("/memory/pages");
  await screen.findByText(text.pages.count(3, 3));
  expect(listed()).toEqual(["/memory/pages/cache", "/memory/pages/pwsh", "/memory/pages/crlf"]);

  await userEvent.click(screen.getByRole("switch", { name: text.pages.showDeprecated }));
  await waitFor(() => expect(listed()).toContain("/memory/pages/redis"));
});

test("pages filter by type, by tag and by words in the title", async () => {
  fakeMemory();
  open("/memory/pages");
  await screen.findByText(text.pages.count(3, 3));

  // A row that leaves is animated out, so it stays a moment after the filter changes.
  await userEvent.click(screen.getByRole("radio", { name: text.pages.types.lesson }));
  await waitFor(() => expect(listed()).toEqual(["/memory/pages/crlf"]));
  await userEvent.click(screen.getByRole("radio", { name: text.pages.allTypes }));

  await userEvent.click(
    within(screen.getByRole("group", { name: text.pages.tagFilter })).getByRole("button", { name: "windows" }),
  );
  await waitFor(() => expect(listed()).toEqual(["/memory/pages/pwsh", "/memory/pages/crlf"]));

  await userEvent.type(screen.getByRole("searchbox", { name: text.filter }), "powershell");
  await waitFor(() => expect(listed()).toEqual(["/memory/pages/pwsh"]));
});

test("a page unconfirmed for more than 180 days asks whether it still holds, and confirming it is sent", async () => {
  const memory = fakeMemory();
  const router = open("/memory/pages/pwsh");
  await screen.findByRole("heading", { name: "Use PowerShell 7" });
  expect(screen.queryByRole("button", { name: text.pages.stillHolds })).toBeNull();

  await router.navigate("/memory/pages/crlf");
  await screen.findByRole("heading", { name: "CRLF breaks hashes" });
  expect(screen.getByText(text.pages.staleWhy(181))).toBeTruthy();
  await userEvent.click(screen.getByRole("button", { name: text.pages.stillHolds }));

  expect(await screen.findByText(text.pages.confirmed)).toBeTruthy();
  expect(memory.sentTo("POST", "/api/pages/crlf/corroborate")).toHaveLength(1);
});

test("an overturned page is struck and points to the page that replaced it", async () => {
  fakeMemory();
  open("/memory/pages/redis");
  await screen.findByRole("heading", { name: "Cache uses Redis" });
  expect(screen.getByText(text.pages.deprecated)).toBeTruthy();
  expect(screen.getByRole("link", { name: "Cache uses Valkey" }).getAttribute("href")).toBe("/memory/pages/cache");
});

test("a page's links lead to other pages and to its sources", async () => {
  fakeMemory();
  open("/memory/pages/cache");
  await screen.findByRole("heading", { name: "Cache uses Valkey" });
  const body = screen.getByRole("article");
  const named = within(body).getAllByRole("link", { name: "Cache uses Redis" });
  expect(named.map((link) => link.getAttribute("href"))).toEqual(named.map(() => "/memory/pages/redis"));
  expect(
    within(body)
      .getByRole("link", { name: /raw:box\/claude\/2026-11\/s1/ })
      .getAttribute("href"),
  ).toBe("/memory/raw/box/claude/2026-11/s1?line=40&to=52");
});

test("a page's history is read only when opened, and shows what each commit changed", async () => {
  const memory = fakeMemory();
  const cache = memory.pages.get("cache");
  if (cache) {
    cache.history =
      "commit abc1234\nDate: 2026-12-08\n\n    page: update cache\n\n@@ -1 +1 @@\n-Use Redis.\n+Use Valkey.\n";
  }
  open("/memory/pages/cache");
  await screen.findByRole("heading", { name: "Cache uses Valkey" });
  expect(memory.sentTo("GET", "/api/pages/cache/history")).toHaveLength(0);

  await userEvent.click(screen.getByRole("button", { name: text.pages.history }));
  const revision = await screen.findByRole("button", { name: new RegExp(text.pages.subjects.update ?? "") });
  expect(revision.textContent).toContain("2026-12-08");
  expect(revision.textContent).toContain("+1 −1");
  await userEvent.click(revision);
  expect(screen.getByText("Use Valkey.", { selector: "li *, li" })).toBeTruthy();
});

test("conversations are counted by month, and a month opens to its sessions by day", async () => {
  fakeMemory();
  const router = open("/memory/raw");
  expect(await screen.findByText(text.raw.lead(4))).toBeTruthy();
  const december = screen.getByRole("button", { name: text.raw.openMonth(text.raw.month(2026, 12)) });
  expect(december.textContent).toContain(text.raw.sessions(3));

  await userEvent.click(december);
  expect(router.state.location.search).toBe("?month=2026-12");
  const sessions = await screen.findAllByRole("link", { name: /Fix the build|Add a page|没有用户发言/ });
  expect(sessions.map((link) => link.getAttribute("href"))).toEqual([
    "/memory/raw/box/omp/2026-12/b",
    "/memory/raw/box/claude/2026-12/a",
    "/memory/raw/laptop/claude/2026-12/c",
  ]);

  await userEvent.click(screen.getByRole("radio", { name: "laptop" }));
  expect(screen.getByRole("button", { name: text.raw.openMonth(text.raw.month(2026, 12)) }).textContent).toContain(
    text.raw.sessions(1),
  );
});

test("the reader opens a long conversation at the line asked for and reads on as it scrolls", async () => {
  const memory = fakeMemory();
  open("/memory/raw/box/claude/2026-11/s1?line=1500");
  expect(await screen.findByRole("heading", { name: "Why is the build failing?" })).toBeTruthy();
  await waitFor(() => expect(scrolledTo).toEqual(["line-1500"]));
  const asked = () => memory.sentTo("GET", "/api/raw/lines").map((sent) => sent.query.get("from"));
  expect(asked()).toContain("1494");
  expect(asked()).not.toContain("1594");

  seen?.();
  await waitFor(() => expect(asked()).toContain("1594"));
  expect(screen.getByRole("button", { name: text.reader.earlier })).toBeTruthy();
});

test("a failed read stops the reader reading on by itself, and it reads on when asked", async () => {
  const memory = fakeMemory();
  let failing = true;
  memory.on.set("GET /api/raw/lines", (_, query) =>
    failing && query.get("from") === "101"
      ? { status: 503, body: { error: "Unavailable", message: "restarting" } }
      : undefined,
  );
  open("/memory/raw/box/claude/2026-11/s1");
  await screen.findByRole("heading", { name: "Why is the build failing?" });
  const asked = () => memory.sentTo("GET", "/api/raw/lines").filter((sent) => sent.query.get("from") === "101").length;

  seen?.();
  expect(await screen.findByText(copy.memory.loadFailed("restarting"))).toBeTruthy();
  expect(asked()).toBe(1);
  expect(seen).toBeNull();

  failing = false;
  await userEvent.click(screen.getByRole("button", { name: text.reader.more }));
  await waitFor(() => expect(asked()).toBe(2));
});

test("a link to other lines of the same conversation scrolls there", async () => {
  fakeMemory();
  const router = open("/memory/raw/box/claude/2026-11/s1?line=1500");
  await waitFor(() => expect(scrolledTo).toEqual(["line-1500"]));
  await router.navigate("/memory/raw/box/claude/2026-11/s1?line=40");
  await waitFor(() => expect(scrolledTo).toEqual(["line-1500", "line-40"]));
});

test("a conversation that is not there says so", async () => {
  fakeMemory();
  open("/memory/raw/box/claude/2026-11/gone");
  expect(await screen.findByText(text.reader.notFound)).toBeTruthy();
});

type Hit = components["schemas"]["SearchHit"];

function hit(label: string, probability: number, fields: Partial<Hit> = {}): Hit {
  return {
    label,
    source: `pages/${label}.md`,
    layer: "page",
    lineFrom: null,
    lineTo: null,
    text: `## Decision\n${label} text.`,
    title: label,
    type: "decision",
    verified: "2026-12-01",
    deprecated: false,
    replacedBy: [],
    links: [],
    probability,
    ...fields,
  };
}

test("search shows it is looking, then the results by confidence, drawn rather than numbered", async () => {
  const memory = fakeMemory();
  let release = () => {};
  memory.held.set("/api/search", new Promise((resolve) => (release = () => resolve())));
  memory.search = () => ({ items: [hit("low", 0.05), hit("high", 0.7)], notes: [], text: "" });
  open("/memory/search?q=cache");

  expect(await screen.findByText(text.search.searching)).toBeTruthy();
  release();
  const results = await screen.findAllByRole("img", { name: /把握/ });
  expect(results.map((bar) => bar.getAttribute("aria-label"))).toEqual([
    `${text.search.confidence}：${text.search.confidenceLevel(0.7)}`,
    `${text.search.confidence}：${text.search.confidenceLevel(0.05)}`,
  ]);
  expect(screen.queryByText("0.7")).toBeNull();
  expect(screen.queryByText(/70%/)).toBeNull();
});

test("search says plainly when nothing was found, and what the service's notes mean", async () => {
  const memory = fakeMemory();
  memory.search = () => ({ items: [], notes: ["Note: full-text only (embedding model unavailable)."], text: "" });
  open("/memory/search?q=weather");
  expect(await screen.findByText(text.search.none)).toBeTruthy();
  expect(screen.getByText(text.search.notes["Note: full-text only (embedding model unavailable)."] ?? "")).toBeTruthy();
});

test("the search scope is part of the address and is sent with the query", async () => {
  const memory = fakeMemory();
  const router = open("/memory/search?q=cache");
  await screen.findByText(text.search.none);
  await userEvent.click(screen.getByRole("radio", { name: text.search.scopes.raw }));
  await waitFor(() => expect(router.state.location.search).toContain("scope=raw"));
  await waitFor(() =>
    expect(memory.sentTo("POST", "/api/search").map((sent) => (sent.body as { scope: string }).scope)).toEqual([
      "all",
      "raw",
    ]),
  );
});

test("a failed search says why", async () => {
  const memory = fakeMemory();
  memory.search = () => ({ status: 503, body: { error: "ModelsNotConfigured", message: "models are not configured" } });
  open("/memory/search?q=cache");
  expect(await screen.findByText(text.search.failed("models are not configured"))).toBeTruthy();
});
