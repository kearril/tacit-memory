import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import type { components } from "../../api/schema";
import { copy } from "../../copy";
import { getPaperScene, type PaperEvent, resetPaperScene, subscribePaperWorld } from "../../lib/paper-world";
import { TodayPage } from "./TodayPage";

type ActivityDay = components["schemas"]["ActivityDay"];
type TacitStatus = components["schemas"]["TacitStatus"];

const text = copy.today;
const localIso = (day: number, hour: number, minute = 0) => new Date(2026, 11, day, hour, minute).toISOString();

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
}

const healthyStatus: TacitStatus = {
  files: { home: "/home/me/.tacit", config: "/home/me/.tacit/config.yaml", logs: "/home/me/.tacit/logs" },
  version: "2.0.0",
  machine: "workstation",
  description: null,
  repos: [
    { repo: "memory", path: "/m", state: "synced", ahead: 0, message: null, pulled: false },
    { repo: "raw", path: "/r", state: "synced", ahead: 0, message: null, pulled: false },
  ],
  embedding: { url: "http://127.0.0.1:9/v1", model: "stub", key: null },
  decision: { url: "http://127.0.0.1:9/v1", model: "stub", key: null },
  transcripts: 0,
  clients: [],
  listener: null,
  restartNeeded: false,
  restartProblem: null,
};

function stubTodayApi(
  day: ActivityDay,
  {
    status = healthyStatus,
    workstreams = [],
  }: {
    readonly status?: TacitStatus;
    readonly workstreams?: readonly { readonly name: string; readonly status: string; readonly summary: string }[];
  } = {},
) {
  vi.stubGlobal(
    "fetch",
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(input instanceof Request ? input.url : String(input), "http://localhost");
      if (url.pathname === `/api/activity/${day.date}`) {
        return json(day);
      }
      if (url.pathname === "/api/activity/days") {
        return json({ from: "2026-08-01", to: "2026-12-10", days: [], clients: [] });
      }
      if (url.pathname === "/api/status") {
        return json(status);
      }
      if (url.pathname === "/api/workstreams") {
        return json({ workstreams });
      }
      if (url.pathname === "/api/release") {
        return json({ latestVersion: null, releaseUrl: null });
      }
      return json({ error: "not_found", message: url.pathname }, 404);
    }),
  );
}

function open(path = "/") {
  const queries = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter(
    [
      { path: "/", element: <TodayPage /> },
      { path: "/day/:date", element: <TodayPage /> },
    ],
    { initialEntries: [path] },
  );
  render(
    <QueryClientProvider client={queries}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return router;
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 11, 10, 14, 0));
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

test("quiet day with no sessions or writes shows the quiet empty state", async () => {
  stubTodayApi({ date: "2026-12-10", sessions: [], writes: [] });
  open("/");

  expect(await screen.findByRole("heading", { level: 1, name: text.quietTodayHeading })).toBeTruthy();
  expect(screen.getByText(text.quiet)).toBeTruthy();
});

test("a day with writes and zero sessions leads with writes, folds same-target writes and renders historical rule-add entries", async () => {
  stubTodayApi({
    date: "2026-12-10",
    sessions: [],
    writes: [
      {
        at: localIso(10, 2, 10),
        kind: "ws-set",
        target: "my-app",
        title: null,
        excerpt: "Updated staging notes.",
      },
      {
        at: localIso(10, 2, 21),
        kind: "ws-log",
        target: "my-app",
        title: null,
        excerpt: "Verified release checklist.",
      },
      {
        at: localIso(10, 2, 25),
        kind: "ws-set",
        target: "billing",
        title: null,
        excerpt: null,
      },
      {
        at: localIso(10, 2, 26),
        kind: "ws-status",
        target: "billing",
        title: null,
        excerpt: "paused",
      },
      {
        at: localIso(10, 2, 30),
        kind: "rule-add",
        target: null,
        title: null,
        excerpt: "Prefer focused unit tests.",
      },
    ],
  });
  open("/");

  expect(await screen.findByRole("heading", { level: 1, name: text.headingWrites(5) })).toBeTruthy();
  expect(screen.queryByText(/聊了 0 次/)).toBeNull();
  expect(screen.getByText("Verified release checklist.")).toBeTruthy();
  expect(screen.getByText(/记了一笔 · 改写了正文/)).toBeTruthy();
  expect(screen.getByText(/变更了状态 · 改写了正文/)).toBeTruthy();
  expect(screen.getByText("Prefer focused unit tests.")).toBeTruthy();
  expect(screen.queryByText("2 笔")).toBeNull();
  expect(screen.getByText(text.chapter.statusChanged("已暂停"))).toBeTruthy();
});

test("daylight ribbon filters chapters by period, cooperates with summary filters, and chat strip previews two sessions", async () => {
  stubTodayApi({
    date: "2026-12-10",
    sessions: [
      {
        id: "workstation/claude/2026-12/s1",
        machine: "workstation",
        client: "claude",
        started: localIso(10, 9, 10),
        ended: localIso(10, 9, 10),
        title: "Morning chat one",
      },
      {
        id: "workstation/claude/2026-12/s2",
        machine: "workstation",
        client: "claude",
        started: localIso(10, 9, 20),
        ended: localIso(10, 9, 20),
        title: "Morning chat two",
      },
      {
        id: "workstation/omp/2026-12/s3",
        machine: "workstation",
        client: "omp",
        started: localIso(10, 9, 30),
        ended: localIso(10, 9, 30),
        title: "Morning chat three",
      },
    ],
    writes: [
      {
        at: localIso(10, 15, 15),
        kind: "page-new",
        target: "db-pool",
        title: "DB pool",
        excerpt: "Cap pool size at 20.",
      },
    ],
  });
  open("/");

  expect(await screen.findByRole("heading", { level: 1, name: text.heading(3) })).toBeTruthy();
  // Latest two morning sessions are shown by default; the oldest one is tucked behind the expand toggle.
  expect(screen.getByText("Morning chat three")).toBeTruthy();
  expect(screen.getByText("Morning chat two")).toBeTruthy();
  const expand = screen.getByRole("button", { name: text.chapter.moreSessions(1) });
  expect(expand.getAttribute("aria-expanded")).toBe("false");
  await userEvent.click(expand);
  expect(expand.getAttribute("aria-expanded")).toBe("true");
  expect(screen.getByText("Morning chat one")).toBeTruthy();

  // Clicking "上午" on the ribbon hides the afternoon note card.
  const ribbon = screen.getByRole("region", { name: text.ribbon.label });
  const morningButton = within(ribbon).getByRole("button", { name: text.ribbon.periodLabel(text.periods.morning, 3) });
  await userEvent.click(morningButton);
  expect(morningButton.getAttribute("aria-pressed")).toBe("true");
  await waitFor(() => expect(screen.queryByText("DB pool")).toBeNull());

  // Clearing the period filter and picking "1 件事" focuses the note card and hides chats.
  await userEvent.click(morningButton);
  await userEvent.click(screen.getByRole("button", { name: text.summary.things(1) }));
  expect(await screen.findByText("DB pool")).toBeTruthy();
  await waitFor(() => expect(screen.queryByText("Morning chat three")).toBeNull());
});

test("places today's closing mood line below the daylight ribbon and above chapters, and keeps healthy sidebar cards differentiated", async () => {
  stubTodayApi({
    date: "2026-12-10",
    sessions: [
      {
        id: "workstation/claude/2026-12/s1",
        machine: "workstation",
        client: "claude",
        started: localIso(10, 9, 10),
        ended: localIso(10, 9, 10),
        title: "Morning check-in",
      },
    ],
    writes: [
      {
        at: localIso(10, 9, 15),
        kind: "ws-log",
        target: "my-app",
        title: null,
        excerpt: "Shipped layout pass.",
      },
    ],
  });
  open("/");

  const ribbon = await screen.findByRole("region", { name: text.ribbon.label });
  const mood = screen.getByText(new RegExp(`${text.dayGoesOn}|${text.endOfDay}`));
  const chapter = screen.getByText("Shipped layout pass.");

  expect(Boolean(ribbon.compareDocumentPosition(mood) & Node.DOCUMENT_POSITION_FOLLOWING)).toBe(true);
  expect(Boolean(mood.compareDocumentPosition(chapter) & Node.DOCUMENT_POSITION_FOLLOWING)).toBe(true);

  const healthyHeading = screen.getByRole("heading", { level: 2, name: copy.status.healthy });
  expect(healthyHeading.closest(".pen-card")).toBeNull();

  const activeHeading = screen.getByRole("heading", { level: 2, name: copy.active.heading });
  expect(activeHeading.closest(".pen-card")).not.toBeNull();

  const clientsHeading = screen.getByRole("heading", { level: 2, name: copy.clients.heading });
  expect(clientsHeading.closest(".pen-card")).toBeNull();
});

test("wraps sidebar status in a pinned warning card when a problem needs attention", async () => {
  stubTodayApi(
    {
      date: "2026-12-10",
      sessions: [],
      writes: [],
    },
    {
      status: {
        ...healthyStatus,
        embedding: null,
      },
    },
  );
  open("/");

  const warnHeading = await screen.findByRole("heading", {
    level: 2,
    name: copy.status.modelMissing(copy.status.modelRoles.embedding),
  });
  const card = warnHeading.closest(".pen-card");
  expect(card?.getAttribute("data-tone")).toBe("warn");
});

test("shows only active workstreams in the sidebar card", async () => {
  stubTodayApi(
    { date: "2026-12-10", sessions: [], writes: [] },
    {
      workstreams: [
        { name: "alpha-active", status: "active", summary: "Running now" },
        { name: "beta-paused", status: "paused", summary: "On hold" },
        { name: "gamma-done", status: "done", summary: "Finished" },
      ],
    },
  );
  open("/");

  expect(await screen.findByText("alpha-active")).toBeTruthy();
  expect(screen.queryByText("beta-paused")).toBeNull();
  expect(screen.queryByText("gamma-done")).toBeNull();
});

test("links daylight slot and historical patina to Today interactions", async () => {
  resetPaperScene();
  stubTodayApi({
    date: "2026-12-10",
    sessions: [],
    writes: [
      {
        at: localIso(10, 10, 15),
        kind: "ws-log",
        target: "my-app",
        title: null,
        excerpt: "Morning check-in.",
      },
    ],
  });

  const events: PaperEvent[] = [];
  const off = subscribePaperWorld((event) => events.push(event));
  try {
    const router = open("/");
    const morning = await screen.findByRole("button", { name: new RegExp(text.periods.morning) });
    await userEvent.click(morning);
    expect(getPaperScene().daySlotOverride).toBe(1);

    await userEvent.click(morning);
    expect(getPaperScene().daySlotOverride).toBeNull();

    // Clicking plain body text must not trigger ink drops.
    await userEvent.click(screen.getByText("Morning check-in."));
    expect(events.filter((event) => event.type === "ink")).toHaveLength(0);

    // Navigating to an earlier day raises paper age and triggers a developing sweep; returning to today clears age.
    await router.navigate("/day/2026-12-03");
    await waitFor(() => expect(getPaperScene().age).toBeGreaterThan(0));
    expect(events.some((event) => event.type === "scene" && event.sweep === true)).toBe(true);

    const sweepsBeforeReturn = events.filter((event) => event.type === "scene" && event.sweep === true).length;
    await router.navigate("/");
    await waitFor(() => expect(getPaperScene().age).toBe(0));
    expect(events.filter((event) => event.type === "scene" && event.sweep === true)).toHaveLength(sweepsBeforeReturn);
  } finally {
    off();
    resetPaperScene();
  }
});
