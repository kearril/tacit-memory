import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, call } from "../../api/client";
import { browserZone, type DayCandidate, shiftKey } from "../../lib/today";

/** Days the heatmap covers, as many as the API answers in one request. */
export const HISTORY_DAYS = 18 * 7;

export function useStatus() {
  return useQuery({ queryKey: ["status"], queryFn: () => call(api.GET("/api/status")) });
}

export function useDay(date: string) {
  return useQuery({
    queryKey: ["activity", date],
    queryFn: () =>
      call(api.GET("/api/activity/{date}", { params: { path: { date }, query: { zone: browserZone() } } })),
  });
}

export function useHistory(today: string) {
  return useQuery({
    queryKey: ["activity-days", today],
    queryFn: () =>
      call(
        api.GET("/api/activity/days", {
          params: { query: { from: shiftKey(today, 1 - HISTORY_DAYS), to: today, zone: browserZone() } },
        }),
      ),
  });
}

/** Every candidate still waiting, whichever day it was added on. */
export function useWaiting() {
  return useQuery({ queryKey: ["candidates"], queryFn: () => call(api.GET("/api/candidates")) });
}

export function useActiveWorkstreams() {
  return useQuery({
    queryKey: ["workstreams", "active"],
    queryFn: () => call(api.GET("/api/workstreams", { params: { query: { status: "active" } } })),
  });
}

/** The latest release, from the service's cached check; a failed check simply shows nothing. */
export function useLatestRelease() {
  return useQuery({ queryKey: ["update-check"], queryFn: () => call(api.GET("/api/update-check")), retry: false });
}

export type Verdict = "keep" | "drop";

/**
 * Approves or rejects one candidate, naming the text it showed: if the list moved since it was read, the service
 * refuses rather than acting on another rule.
 */
export function useReview(date: string) {
  const queries = useQueryClient();
  return useMutation({
    mutationFn: ({ candidate, verdict }: { candidate: DayCandidate; verdict: Verdict }) =>
      call(
        api.POST(verdict === "keep" ? "/api/candidates/approve" : "/api/candidates/reject", {
          body: { numbers: [candidate.number], expected: [candidate.text] },
        }),
      ),
    // Returned, so the mutation stays pending until the day is read again: a second review then sends fresh numbers.
    onSettled: () =>
      Promise.all([
        queries.invalidateQueries({ queryKey: ["activity", date] }),
        queries.invalidateQueries({ queryKey: ["status"] }),
        queries.invalidateQueries({ queryKey: ["candidates"] }),
      ]),
  });
}

/** Whether a review failed because the list changed under it (412), rather than for another reason. */
export function isMovedList(error: unknown): boolean {
  return error instanceof ApiError && error.status === 412;
}
