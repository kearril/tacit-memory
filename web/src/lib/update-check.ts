import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, call } from "../api/client";
import type { components } from "../api/schema";
import type { Dictionary } from "../i18n/messages";

export const REPOSITORY_URL = "https://github.com/kearril/tacit-memory";
export const RELEASES_URL = `${REPOSITORY_URL}/releases`;

const UPDATE_CHECK_INTERVAL_MS = 5 * 60 * 60 * 1000;

const UPDATE_CHECK_QUERY_KEY = ["update-check"] as const;

interface ParsedSemver {
  readonly major: number;
  readonly minor: number;
  readonly patch: number;
  readonly prerelease: readonly string[];
}

type LatestRelease = components["schemas"]["LatestRelease"];

interface AvailableUpdate {
  readonly version: string;
  readonly url: string;
}

const SEMVER_PATTERN = /^v?(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+.*)?$/;

export function parseSemver(raw: string): ParsedSemver | null {
  const match = SEMVER_PATTERN.exec(raw.trim());
  if (match === null) {
    return null;
  }
  const major = Number(match[1]);
  const minor = Number(match[2]);
  const patch = Number(match[3]);
  const prerelease = match[4] === undefined ? [] : match[4].split(".");
  if (prerelease.some((part) => part.length === 0)) {
    return null;
  }
  return { major, minor, patch, prerelease };
}

export function compareSemver(a: ParsedSemver, b: ParsedSemver): number {
  if (a.major !== b.major) return a.major - b.major;
  if (a.minor !== b.minor) return a.minor - b.minor;
  if (a.patch !== b.patch) return a.patch - b.patch;

  const aPre = a.prerelease;
  const bPre = b.prerelease;
  if (aPre.length === 0 && bPre.length === 0) return 0;
  if (aPre.length === 0) return 1;
  if (bPre.length === 0) return -1;

  const limit = Math.min(aPre.length, bPre.length);
  for (let i = 0; i < limit; i++) {
    const left = aPre[i];
    const right = bPre[i];
    if (left === right) continue;
    const leftNumeric = /^\d+$/.test(left);
    const rightNumeric = /^\d+$/.test(right);
    if (leftNumeric && rightNumeric) {
      return Number(left) - Number(right);
    }
    if (leftNumeric) return -1;
    if (rightNumeric) return 1;
    return left < right ? -1 : 1;
  }
  return aPre.length - bPre.length;
}

export function isNewerStableVersion(currentVersion: string, latestVersion: string): boolean {
  const current = parseSemver(currentVersion);
  const latest = parseSemver(latestVersion);
  if (current === null || latest === null) {
    return false;
  }
  // Dev placeholder builds (0.0.0) never prompt for updates.
  if (current.major === 0 && current.minor === 0 && current.patch === 0) {
    return false;
  }
  if (latest.prerelease.length > 0) {
    return false;
  }
  return compareSemver(latest, current) > 0;
}

export function updateFailureText(text: Dictionary["dashboard"]["service"], error: unknown): string {
  switch (error instanceof ApiError ? error.error : null) {
    case "UpdateCheckUnreachable":
      return text.checkUpdateUnreachable;
    case "UpdateCheckRefused":
      return text.checkUpdateRefused;
    case "UpdateCheckUnrecognized":
      return text.checkUpdateUnrecognized;
    default:
      return text.checkUpdateFailed;
  }
}

function resolveAvailable(
  currentVersion: string | null | undefined,
  release: LatestRelease | undefined,
): AvailableUpdate | null {
  if (!currentVersion || release === undefined) {
    return null;
  }
  if (!isNewerStableVersion(currentVersion, release.latestVersion)) {
    return null;
  }
  return { version: release.latestVersion, url: release.releaseUrl };
}

// The service keeps the latest release for every browser and asks GitHub at most once per interval; a refresh asks now.
export function useUpdateCheck(currentVersion: string | null | undefined) {
  const queryClient = useQueryClient();

  const query = useQuery({
    queryKey: UPDATE_CHECK_QUERY_KEY,
    queryFn: ({ signal }) => call(api.GET("/api/update-check", { signal })),
    staleTime: UPDATE_CHECK_INTERVAL_MS,
    refetchInterval: UPDATE_CHECK_INTERVAL_MS,
    refetchOnWindowFocus: false,
    retry: false,
  });

  const manual = useMutation({
    mutationFn: async () => {
      const release = await call(api.GET("/api/update-check", { params: { query: { refresh: true } } }));
      queryClient.setQueryData(UPDATE_CHECK_QUERY_KEY, release);
      return resolveAvailable(currentVersion, release);
    },
  });

  return {
    available: resolveAvailable(currentVersion, query.data),
    checking: manual.isPending,
    checkNow: manual.mutateAsync,
  };
}
