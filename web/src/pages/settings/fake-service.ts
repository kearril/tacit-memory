import { vi } from "vitest";
import type { components } from "../../api/schema";
import { testDocument } from "./test-document";

// The service as the settings page's tests see it: fetch stubbed at the network boundary, answering from state each
// test sets, and keeping every request it was sent.

type TacitStatus = components["schemas"]["TacitStatus"];
type ServiceLogDay = components["schemas"]["ServiceLogDay"];

function testStatus(overrides: Partial<TacitStatus> = {}): TacitStatus {
  return {
    version: "2.0.0",
    files: { home: "/home/me/.tacit", config: "/home/me/.tacit/config.yaml", logs: "/home/me/.tacit/logs" },
    machine: "workstation",
    description: null,
    repos: [],
    candidates: 0,
    embedding: { url: "http://127.0.0.1:9000/v1/embeddings", model: "bge-m3", key: "configFile" },
    decision: null,
    transcripts: 0,
    clients: [
      { name: "claude", contextFile: "/home/me/.claude/CLAUDE.md", injected: true, captured: true },
      { name: "codex", contextFile: "/home/me/.codex/AGENTS.md", injected: false, captured: false },
    ],
    listener: null,
    restartNeeded: false,
    restartProblem: null,
    ...overrides,
  };
}

export interface Sent {
  readonly method: string;
  readonly path: string;
  readonly body: unknown;
}

type Answer = { readonly status: number; readonly body: unknown };

type Route = (body: unknown, url: URL) => Answer | undefined;

export interface FakeService {
  settings: components["schemas"]["SettingsDocument"];
  status: TacitStatus;
  logs: { readonly today: string; readonly days: readonly ServiceLogDay[] };
  latest: string;
  readonly sent: Sent[];
  /** Answers one call its own way, ahead of the usual answer, until replaced. */
  readonly on: Map<string, Route>;
  sentTo(method: string, path: string): readonly Sent[];
}

const json = (status: number, body: unknown): Answer => ({ status, body });

export function fakeService(): FakeService {
  const service: FakeService = {
    settings: testDocument(),
    status: testStatus(),
    logs: { today: "2026-12-09", days: [] },
    latest: "2.0.0",
    sent: [],
    on: new Map(),
    sentTo: (method, path) => service.sent.filter((item) => item.method === method && item.path === path),
  };

  const usual = (method: string, url: URL, body: unknown): Answer => {
    const path = url.pathname;
    switch (`${method} ${path}`) {
      case "GET /api/settings":
        return json(200, service.settings);
      case "PUT /api/settings":
        service.status = { ...service.status, restartNeeded: true };
        return json(200, { hash: "hash-2", restartNeeded: true });
      case "GET /api/status":
        return json(200, service.status);
      case "POST /api/restart":
        return json(202, { message: "Restarting with the saved settings." });
      case "GET /api/update-check":
        return json(200, {
          latestVersion: service.latest,
          releaseUrl: "https://example.test/release",
          checkedAt: "2026-12-09T08:00:00Z",
        });
      case "GET /api/logs":
        return json(200, { today: service.logs.today, dates: service.logs.days.map((day) => day.date) });
      case "POST /api/probe":
        return json(200, {
          results: [
            {
              role: (body as { role: string }).role,
              outcome: "succeeded",
              failure: null,
              statusCode: 200,
              responseBody: null,
              elapsedMilliseconds: 42,
            },
          ],
        });
    }
    const day = /^\/api\/logs\/(.+)$/.exec(path);
    if (method === "GET" && day) {
      const found = service.logs.days.find((item) => item.date === day[1]);
      return found ? json(200, found) : json(404, { error: "LogDateNotFound", message: "No log for that day." });
    }
    return json(404, { error: "RequestInvalid", message: `No fake for ${method} ${path}.` });
  };

  vi.stubGlobal("fetch", async (request: Request) => {
    const url = new URL(request.url);
    const text = await request.text();
    const body: unknown = text === "" ? null : JSON.parse(text);
    service.sent.push({ method: request.method, path: url.pathname, body });
    const answer = service.on.get(`${request.method} ${url.pathname}`)?.(body, url) ?? usual(request.method, url, body);
    return new Response(JSON.stringify(answer.body), {
      status: answer.status,
      headers: { "Content-Type": "application/json" },
    });
  });
  return service;
}
