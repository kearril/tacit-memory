import { skipToken, useQuery } from "@tanstack/react-query";
import { api, call } from "./client";
import type { components } from "./schema";

export type ActivityReport = components["schemas"]["ActivityReport"];
export type RecallTraceRequest = components["schemas"]["RecallTraceRequest"];
export type RecallTraceReport = components["schemas"]["RecallTraceReport"];
export type TraceUnit = components["schemas"]["TraceUnit"];
export type TraceResult = components["schemas"]["TraceResult"];
export type UnitFate = components["schemas"]["UnitFate"];
export type GraphOrigin = components["schemas"]["GraphOrigin"];
export type RelatedPage = components["schemas"]["RelatedPage"];
export type FullTextMethod = components["schemas"]["FullTextMethod"];
export type PersonaReport = components["schemas"]["PersonaReport"];
export type PersonaSection = components["schemas"]["PersonaSection"];
export type PersonaSectionView = components["schemas"]["PersonaSectionView"];
export type PersonaEntryView = components["schemas"]["PersonaEntryView"];
export type CandidateView = components["schemas"]["CandidateView"];
export type CandidateOccurrenceView = components["schemas"]["CandidateOccurrenceView"];
export type MemoryFileInfo = components["schemas"]["MemoryFileInfo"];
export type FileProblem = components["schemas"]["FileProblem"];
export type PageListItem = components["schemas"]["PageListItem"];
export type PageType = components["schemas"]["PageType"];
export type PageView = components["schemas"]["PageView"];
export type PageSectionView = components["schemas"]["PageSectionView"];
export type RecognizedSection = components["schemas"]["RecognizedSection"];
export type SourceView = components["schemas"]["SourceView"];
export type SourceCommentView = components["schemas"]["SourceCommentView"];
export type WorkstreamList = components["schemas"]["WorkstreamList"];
export type WorkstreamListItem = components["schemas"]["WorkstreamListItem"];
export type WorkstreamBriefView = components["schemas"]["WorkstreamBriefView"];
export type BriefPageGroup = components["schemas"]["BriefPageGroup"];
export type BriefPage = components["schemas"]["BriefPage"];
export type ActivityMonthView = components["schemas"]["ActivityMonthView"];
export type ActivityDayView = components["schemas"]["ActivityDayView"];
export type ActivityItemView = components["schemas"]["ActivityItemView"];
export type ActivitySummaryView = components["schemas"]["ActivitySummaryView"];

export const MEMORY_QUERY_KEY = ["memory"] as const;

export const ACTIVITY_QUERY_KEY = [...MEMORY_QUERY_KEY, "activity-report"] as const;

export function useActivity() {
  return useQuery({
    queryKey: ACTIVITY_QUERY_KEY,
    queryFn: () => call(api.GET("/api/activity")),
    refetchOnWindowFocus: true,
  });
}

export const RECALL_TRACE_QUERY_KEY = [...MEMORY_QUERY_KEY, "recall-trace"] as const;

// A trace is an explicit snapshot; keep it frozen until the user reruns the search.
export function useRecallTrace(request: RecallTraceRequest | null) {
  return useQuery({
    queryKey: [...RECALL_TRACE_QUERY_KEY, request],
    queryFn: request !== null ? () => call(api.POST("/api/recall/trace", { body: request })) : skipToken,
    retry: false,
    refetchOnWindowFocus: false,
    staleTime: Infinity,
  });
}

export const PERSONA_QUERY_KEY = ["memory", "persona"] as const;

export function usePersona() {
  return useQuery({
    queryKey: PERSONA_QUERY_KEY,
    queryFn: () => call(api.GET("/api/memory/persona")),
    refetchOnWindowFocus: true,
  });
}

export const PAGES_QUERY_KEY = ["memory", "pages"] as const;

export function usePages() {
  return useQuery({
    queryKey: PAGES_QUERY_KEY,
    queryFn: () => call(api.GET("/api/memory/pages")),
    refetchOnWindowFocus: true,
  });
}

export function usePage(id: string) {
  return useQuery({
    queryKey: [...PAGES_QUERY_KEY, id],
    queryFn: () => {
      const [workstream, slug] = id.split("/");
      return call(
        api.GET("/api/memory/pages/{workstream}/{slug}", {
          params: { path: { workstream: workstream ?? "", slug: slug ?? "" } },
        }),
      );
    },
    refetchOnWindowFocus: true,
    retry: false,
  });
}

export const WORKSTREAMS_QUERY_KEY = ["memory", "workstreams"] as const;

export function useWorkstreams() {
  return useQuery({
    queryKey: WORKSTREAMS_QUERY_KEY,
    queryFn: () => call(api.GET("/api/memory/workstreams")),
    refetchOnWindowFocus: true,
  });
}

export function useWorkstreamBrief(name: string | null) {
  return useQuery({
    queryKey: [...WORKSTREAMS_QUERY_KEY, name],
    queryFn:
      name !== null ? () => call(api.GET("/api/memory/workstreams/{name}", { params: { path: { name } } })) : skipToken,
    refetchOnWindowFocus: true,
    retry: false,
  });
}

export const ACTIVITY_MONTHS_QUERY_KEY = ["memory", "activity"] as const;

export function useActivityMonths() {
  return useQuery({
    queryKey: ACTIVITY_MONTHS_QUERY_KEY,
    queryFn: () => call(api.GET("/api/memory/activity")),
    refetchOnWindowFocus: true,
  });
}

export function useActivityMonth(month: string) {
  return useQuery({
    queryKey: [...ACTIVITY_MONTHS_QUERY_KEY, month],
    queryFn: () => call(api.GET("/api/memory/activity/{month}", { params: { path: { month } } })),
    refetchOnWindowFocus: true,
    retry: false,
  });
}
