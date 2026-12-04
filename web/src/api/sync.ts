import { api, call } from "./client";
import type { Affects } from "./effects";
import { MEMORY_QUERY_KEY } from "./memory";
import { STATUS_QUERY_KEY } from "./status";
import type { components } from "./schema";

export type SyncResult = components["schemas"]["SyncResult"];
export type SyncRecord = components["schemas"]["SyncRecord"];
export type SyncOutcome = components["schemas"]["SyncOutcome"];

export function runSync(): Promise<SyncResult> {
  return call(api.POST("/api/sync"));
}

export const SYNC_AFFECTS: Affects = [MEMORY_QUERY_KEY, STATUS_QUERY_KEY];

export const CHOOSES_SIDE: Readonly<Record<SyncOutcome, boolean>> = {
  synced: false,
  failed: false,
  handEdits: false,
  conflict: false,
  unrelated: true,
  restorePaused: true,
};

export const SIDE_COMMANDS = { local: "tacit sync --use-local", remote: "tacit sync --use-remote" } as const;
