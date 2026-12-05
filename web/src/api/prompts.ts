import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { api, call } from "./client";
import type { Affects } from "./effects";
import { STATUS_QUERY_KEY } from "./status";
import type { components } from "./schema";

export type PromptList = components["schemas"]["PromptList"];
export type PromptDocument = components["schemas"]["PromptDocumentView"];
export type PromptName = components["schemas"]["PromptName"];
export type PromptSaved = components["schemas"]["PromptSaved"];
export type PromptMeasure = components["schemas"]["PromptMeasure"];
export type ResidentPart = components["schemas"]["ResidentPart"];

export const PROMPTS_QUERY_KEY = ["prompts"] as const;

export function usePrompts() {
  return useQuery({
    queryKey: PROMPTS_QUERY_KEY,
    queryFn: () => call(api.GET("/api/prompts")),
    // Avoid overwriting in-progress editor text when the tab regains focus.
    refetchOnWindowFocus: false,
  });
}

export function savePrompt(name: PromptName, hash: string | null, text: string): Promise<PromptSaved> {
  return call(api.PUT("/api/prompts/{name}", { params: { path: { name } }, body: { hash, text } }));
}

export function restorePromptDefault(name: PromptName): Promise<PromptSaved> {
  return call(api.DELETE("/api/prompts/{name}", { params: { path: { name } } }));
}

export const SAVE_PROMPT_AFFECTS: Affects = [PROMPTS_QUERY_KEY, STATUS_QUERY_KEY];

export function usePromptCheck(name: PromptName, text: string, enabled: boolean) {
  return useQuery({
    queryKey: [...PROMPTS_QUERY_KEY, name, "check", text],
    queryFn: () => call(api.POST("/api/prompts/{name}/check", { params: { path: { name } }, body: { text } })),
    enabled,
    retry: false,
    refetchOnWindowFocus: false,
    // Keep the previous measure visible while the next check is in flight to avoid flicker while typing.
    placeholderData: keepPreviousData,
  });
}
