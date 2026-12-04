import { api, call } from "./client";
import type { Affects } from "./effects";
import { STATUS_QUERY_KEY } from "./status";
import type { components } from "./schema";

type ProbeReport = components["schemas"]["ProbeReport"];
export type ProbeResult = components["schemas"]["ProbeResult"];

export function runProbe(): Promise<ProbeReport> {
  return call(api.POST("/api/probe"));
}

export const PROBE_AFFECTS: Affects = [STATUS_QUERY_KEY];
