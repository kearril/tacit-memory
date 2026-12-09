import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { api, ApiError, call } from "../../api/client";
import type { components } from "../../api/schema";
import type { SettingsChanges } from "./draft";

type ModelDraft = components["schemas"]["ModelDraft"];
export type ProbeResult = components["schemas"]["ProbeResult"];
export type LogEntry = components["schemas"]["ServiceLogEntry"];

/** The settings as config.yaml holds them. Read again only when asked: a page with unsaved changes keeps what it read. */
export function useSettings() {
  return useQuery({
    queryKey: ["settings"],
    queryFn: () => call(api.GET("/api/settings")),
    refetchOnWindowFocus: false,
    // A config.yaml that does not load stays that way until someone fixes it; asking again at once does not help.
    retry: (failures, error) => !(error instanceof ApiError && error.status < 500) && failures < 3,
  });
}

/** Saves changes against the version of config.yaml they were made on. */
export function useSaveSettings() {
  const queries = useQueryClient();
  return useMutation({
    mutationFn: ({ hash, changes }: { hash: string; changes: SettingsChanges }) =>
      call(api.PUT("/api/settings", { body: { hash, changes } })),
    onSuccess: () =>
      Promise.all([
        queries.invalidateQueries({ queryKey: ["settings"] }),
        queries.invalidateQueries({ queryKey: ["status"] }),
      ]),
  });
}

/** Whether a save failed because config.yaml changed since the page read it (409). */
export function isChangedElsewhere(error: unknown): boolean {
  return error instanceof ApiError && error.error === "ConfigChanged";
}

/** Tries one model as the form has it, before it is saved. */
export function useProbe() {
  return useMutation({
    mutationFn: async (draft: ModelDraft) => {
      const reply = await call(api.POST("/api/probe", { body: draft }));
      const result = reply.results[0];
      if (!result) {
        throw new Error("The service tried no model.");
      }
      return result;
    },
  });
}

export interface LogDay {
  readonly date: string;
  readonly entries: readonly LogEntry[];
}

export interface Warnings {
  readonly today: string;
  /** The days with warnings or errors, newest first, each with its newest entry first. */
  readonly days: readonly LogDay[];
}

/** The warnings and errors of the days the service keeps logs for; the rest of the log is for `tacit` on the machine. */
export function useWarnings() {
  return useQuery({
    queryKey: ["service-warnings"],
    queryFn: async (): Promise<Warnings> => {
      const { today, dates } = await call(api.GET("/api/logs"));
      const days = await Promise.all(
        dates.map(async (date) => {
          const day = await call(api.GET("/api/logs/{date}", { params: { path: { date } } }));
          return { date, entries: day.entries.filter((entry) => entry.level !== "information").reverse() };
        }),
      );
      return { today, days: days.filter((day) => day.entries.length > 0) };
    },
    refetchOnWindowFocus: false,
  });
}

export type RestartState =
  { readonly kind: "idle" | "done" } | { readonly kind: "restarting" | "late"; readonly since: number };

/** How long a restart may take before the page says the service has not come back. */
const RESTART_LIMIT_MS = 60_000;
const RESTART_POLL_MS = 600;
/** How long the word that a restart went through stays up. */
const RESTART_DONE_MS = 4000;

/**
 * Restarts the service and watches it come back: done when the status no longer waits for a restart, failed when it
 * names a problem (the service drops any older one when a restart is asked for), late when neither has happened in
 * time. A late restart is still watched, and may be asked for again. While the service is down the status cannot be
 * read; those failures are part of the wait.
 */
export function useRestart() {
  const queries = useQueryClient();
  const [state, setState] = useState<RestartState>({ kind: "idle" });
  const since = state.kind === "restarting" || state.kind === "late" ? state.since : null;

  useEffect(() => {
    if (state.kind !== "done") {
      return;
    }
    const timer = setTimeout(() => setState({ kind: "idle" }), RESTART_DONE_MS);
    return () => clearTimeout(timer);
  }, [state.kind]);

  useEffect(() => {
    if (since === null) {
      return;
    }
    let stopped = false;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const check = async () => {
      try {
        const status = await call(api.GET("/api/status"));
        if (!status.restartNeeded || status.restartProblem !== null) {
          queries.setQueryData(["status"], status);
          await queries.invalidateQueries();
          if (!stopped) {
            setState({ kind: status.restartProblem === null ? "done" : "idle" });
          }
          return;
        }
      } catch {
        // Down for the restart.
      }
      if (stopped) {
        return;
      }
      if (Date.now() - since > RESTART_LIMIT_MS) {
        setState((now) => (now.kind === "restarting" ? { ...now, kind: "late" } : now));
      }
      timer = setTimeout(() => void check(), RESTART_POLL_MS);
    };
    timer = setTimeout(() => void check(), RESTART_POLL_MS);
    return () => {
      stopped = true;
      clearTimeout(timer);
    };
  }, [since, queries]);

  const ask = useMutation({
    mutationFn: () => call(api.POST("/api/restart")),
    onSuccess: () => setState({ kind: "restarting", since: Date.now() }),
  });

  return {
    state,
    busy: ask.isPending || state.kind === "restarting",
    restart: () => ask.mutate(),
    error: ask.error,
  };
}
