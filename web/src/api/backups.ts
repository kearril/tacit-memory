import { useQuery } from "@tanstack/react-query";
import { api, call } from "./client";
import type { Affects } from "./effects";
import { MEMORY_QUERY_KEY } from "./memory";
import { STATUS_QUERY_KEY } from "./status";
import type { components, paths } from "./schema";

export type BackupList = components["schemas"]["BackupList"];
export type BackupTarget = components["schemas"]["BackupTarget"];
type BackupResult = components["schemas"]["BackupResult"];
type ReindexResult = components["schemas"]["ReindexResult"];

export const BACKUPS_QUERY_KEY = ["backups"] as const;

export function useBackups() {
  return useQuery({
    queryKey: BACKUPS_QUERY_KEY,
    queryFn: () => call(api.GET("/api/backups")),
    refetchOnWindowFocus: true,
  });
}

export function runBackup(target: BackupTarget): Promise<BackupResult> {
  return call(api.POST("/api/backup", { body: { target } }));
}

export const BACKUP_AFFECTS: Affects = [BACKUPS_QUERY_KEY, STATUS_QUERY_KEY];

export function runReindex(): Promise<ReindexResult> {
  return call(api.POST("/api/reindex"));
}

export const REINDEX_AFFECTS: Affects = [MEMORY_QUERY_KEY, STATUS_QUERY_KEY];

// The restore endpoint answers with the preview or the result as the body's `preview` asks, which the document can only
// give as a choice of both; each function below takes the one its own body asks for.
type RestoreAnswer = paths["/api/restore"]["post"]["responses"][200]["content"]["application/json"];
export type RestorePreview = components["schemas"]["RestorePreview"];
export type RestoreResult = Extract<RestoreAnswer, { safetyBackup: string }>;

export type RestoreSource = { readonly path: string } | { readonly remote: true };

export function previewRestore(source: RestoreSource, config: boolean): Promise<RestorePreview> {
  return call(api.POST("/api/restore", { body: { ...source, config, preview: true } })) as Promise<RestorePreview>;
}

export function runRestore(path: string, config: boolean): Promise<RestoreResult> {
  return call(api.POST("/api/restore", { body: { path, config, preview: false } })) as Promise<RestoreResult>;
}

// Applies even when a restore fails, since partial file changes may already be on disk.
export const RESTORE_AFFECTS: Affects = "everything";
