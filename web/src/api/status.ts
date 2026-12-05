import { useQuery } from "@tanstack/react-query";
import { api, call } from "./client";
import type { components } from "./schema";

export type StatusReport = components["schemas"]["StatusReport"];
export type BindingProblem = components["schemas"]["BindingProblem"];

export const STATUS_QUERY_KEY = ["status"] as const;

const STATUS_POLL_MILLISECONDS = 30_000;

export function useStatus() {
  return useQuery({
    queryKey: STATUS_QUERY_KEY,
    queryFn: () => call(api.GET("/api/status")),
    refetchInterval: STATUS_POLL_MILLISECONDS,
    refetchOnWindowFocus: true,
  });
}
