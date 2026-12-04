import { skipToken, useQuery } from "@tanstack/react-query";
import { api, call } from "./client";
import type { components } from "./schema";

export type ServiceLogDays = components["schemas"]["ServiceLogDays"];
export type ServiceLogDay = components["schemas"]["ServiceLogDay"];
export type ServiceLogEntry = components["schemas"]["ServiceLogEntry"];
export type ServiceLogLevel = components["schemas"]["ServiceLogLevel"];

export const LOGS_QUERY_KEY = ["logs"] as const;

export function getLogDay(date: string, after = 0): Promise<ServiceLogDay> {
  return call(
    api.GET("/api/logs/{date}", { params: { path: { date }, query: after === 0 ? {} : { after: String(after) } } }),
  );
}

export function useLogDays() {
  return useQuery({
    queryKey: [...LOGS_QUERY_KEY, "days"],
    queryFn: () => call(api.GET("/api/logs")),
    refetchOnWindowFocus: true,
  });
}

// Read once and kept: live following appends incrementally via `after`, so refetching on focus would drop followed lines.
export function useLogDay(date: string | undefined) {
  return useQuery({
    queryKey: [...LOGS_QUERY_KEY, "day", date],
    queryFn: date !== undefined ? () => getLogDay(date) : skipToken,
    retry: false,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
  });
}
