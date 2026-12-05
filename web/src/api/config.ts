import { useQuery } from "@tanstack/react-query";
import { api, call } from "./client";
import type { Affects } from "./effects";
import { SESSION_QUERY_KEY } from "./session";
import { STATUS_QUERY_KEY } from "./status";
import type { components } from "./schema";

export type ConfigView = components["schemas"]["ConfigView"];
export type ConfigFile = components["schemas"]["ConfigFile"];
export type ConfigKey = components["schemas"]["ConfigKey"];
export type ConfigKeyPath = components["schemas"]["ConfigKeyPath"];
export type ConfigProblem = components["schemas"]["ConfigProblem"];
type ConfigSaved = components["schemas"]["ConfigSaved"];
export type RestartChange = components["schemas"]["RestartChange"];

export const CONFIG_QUERY_KEY = ["config"] as const;

export function useConfig() {
  return useQuery({
    queryKey: CONFIG_QUERY_KEY,
    queryFn: () => call(api.GET("/api/config")),
    // Avoid overwriting in-progress form edits when the tab regains focus.
    refetchOnWindowFocus: false,
  });
}

export function saveConfig(
  hash: string,
  config: ConfigFile,
  secrets: Readonly<Record<string, string | null>>,
): Promise<ConfigSaved> {
  return call(api.PUT("/api/config", { body: { hash, config, secrets } }));
}

export const SAVE_CONFIG_AFFECTS: Affects = [CONFIG_QUERY_KEY, STATUS_QUERY_KEY, SESSION_QUERY_KEY];
