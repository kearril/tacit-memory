import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, call } from "../../api/client";
import type { components } from "../../api/schema";
import type { WorkstreamStatus } from "../../lib/memory";

export type PageItem = components["schemas"]["PageItem"];
export type WorkstreamItem = components["schemas"]["WorkstreamItem"];
export type RawItem = components["schemas"]["RawItem"];
export type SearchHit = components["schemas"]["SearchHit"];
export type SearchScope = components["schemas"]["SearchScope"];

export function usePersona() {
  return useQuery({ queryKey: ["persona"], queryFn: () => call(api.GET("/api/persona")) });
}

export function useWorkstreams() {
  return useQuery({ queryKey: ["workstreams", "all"], queryFn: () => call(api.GET("/api/workstreams")) });
}

export function useWorkstream(name: string) {
  return useQuery({
    queryKey: ["workstream", name],
    queryFn: () => call(api.GET("/api/workstreams/{name}", { params: { path: { name } } })),
  });
}

export function useSetStatus(name: string) {
  const queries = useQueryClient();
  return useMutation({
    mutationFn: (status: WorkstreamStatus) =>
      call(api.PUT("/api/workstreams/{name}/status", { params: { path: { name } }, body: { status } })),
    onSettled: () =>
      Promise.all([
        queries.invalidateQueries({ queryKey: ["workstreams"] }),
        queries.invalidateQueries({ queryKey: ["workstream", name] }),
      ]),
  });
}

/** Every page, deprecated ones too: the list filters them itself, and links need to know every page there is. */
export function usePages() {
  return useQuery({
    queryKey: ["pages"],
    queryFn: () => call(api.GET("/api/pages", { params: { query: { deprecated: true } } })),
  });
}

/** Each page's title by its slug, for links between pages. */
export function titlesOf(pages: readonly PageItem[]): ReadonlyMap<string, string> {
  return new Map(pages.map((page) => [page.slug, page.title]));
}

export function usePage(slug: string) {
  return useQuery({
    queryKey: ["page", slug],
    queryFn: () => call(api.GET("/api/pages/{slug}", { params: { path: { slug } } })),
  });
}

/** A page's commits with their patches; a page that was never committed has none rather than failing. */
export function usePageHistory(slug: string, enabled: boolean) {
  return useQuery({
    queryKey: ["page-history", slug],
    enabled,
    queryFn: async () => {
      try {
        return (await call(api.GET("/api/pages/{slug}/history", { params: { path: { slug }, query: { limit: 20 } } })))
          .text;
      } catch (error) {
        if (error instanceof ApiError && error.status === 404) {
          return "";
        }
        throw error;
      }
    },
  });
}

/** Confirms a page still holds: the service sets its verified day to today. */
export function useCorroborate(slug: string) {
  const queries = useQueryClient();
  return useMutation({
    mutationFn: () =>
      call(api.POST("/api/pages/{slug}/corroborate", { params: { path: { slug } }, body: { sources: [] } })),
    onSettled: () =>
      Promise.all([
        queries.invalidateQueries({ queryKey: ["pages"] }),
        queries.invalidateQueries({ queryKey: ["page", slug] }),
        queries.invalidateQueries({ queryKey: ["page-history", slug] }),
      ]),
  });
}

// The list reads every transcript on the service, so it is not read again each time the window regains focus.
const RAW_FRESH = 5 * 60_000;

export function useRawSessions() {
  return useQuery({ queryKey: ["raw"], queryFn: () => call(api.GET("/api/raw")), staleTime: RAW_FRESH });
}

/**
 * One session as the list has it; null when there is none. Taken from the list when it has been read, as it has when
 * the session was opened from it; otherwise queried by machine and client without month filtering so sessions resumed
 * in a later month are still found.
 */
export function useRawSession(id: string) {
  const queries = useQueryClient();
  const [machine, client] = id.split("/");
  return useQuery({
    initialData: () =>
      queries.getQueryData<{ sessions: readonly RawItem[] }>(["raw"])?.sessions.find((session) => session.id === id),
    initialDataUpdatedAt: () => queries.getQueryState(["raw"])?.dataUpdatedAt,
    queryKey: ["raw-session", id],
    queryFn: async () => {
      const { sessions } = await call(api.GET("/api/raw", { params: { query: { machine, client } } }));
      return sessions.find((session) => session.id === id) ?? null;
    },
    staleTime: RAW_FRESH,
  });
}

/** How many lines one read of a transcript takes. */
const RAW_CHUNK = 100;

interface LineWindow {
  readonly from: number;
  readonly limit: number;
}

/**
 * A transcript read a chunk at a time, starting at `start`; later chunks follow on as the reader scrolls, and the
 * ones before `start` can be read too, ending exactly where the first one began.
 */
export function useTranscript(id: string, start: number) {
  const opening: LineWindow = { from: start, limit: RAW_CHUNK };
  return useInfiniteQuery({
    queryKey: ["raw-lines", id, start],
    // Read lines do not change; reading them again on focus would read each chunk's whole file once more.
    staleTime: Infinity,
    initialPageParam: opening,
    queryFn: ({ pageParam }) =>
      call(api.GET("/api/raw/lines", { params: { query: { id, from: pageParam.from, limit: pageParam.limit } } })),
    getNextPageParam: (last): LineWindow | undefined =>
      last.to < last.total ? { from: last.to + 1, limit: RAW_CHUNK } : undefined,
    getPreviousPageParam: (first): LineWindow | undefined =>
      first.from > 1
        ? { from: Math.max(1, first.from - RAW_CHUNK), limit: first.from - Math.max(1, first.from - RAW_CHUNK) }
        : undefined,
  });
}

export function useSearch(query: string, scope: SearchScope) {
  return useQuery({
    queryKey: ["search", query, scope],
    enabled: query.trim() !== "",
    // One search calls the models; asking again only on purpose, not when the window regains focus.
    staleTime: Infinity,
    retry: false,
    queryFn: () => call(api.POST("/api/search", { body: { query, scope } })),
  });
}
