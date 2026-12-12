import { useQuery } from "@tanstack/react-query";
import { api, call } from "../../api/client";
import { browserZone, shiftKey } from "../../lib/today";

/** Days the heatmap covers, as many as the API answers in one request. */
export const HISTORY_DAYS = 18 * 7;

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

export function useActiveWorkstreams() {
  return useQuery({
    queryKey: ["workstreams", "active"],
    queryFn: async () => {
      const reply = await call(api.GET("/api/workstreams"));
      return { workstreams: reply.workstreams.filter((workstream) => workstream.status === "active") };
    },
  });
}
