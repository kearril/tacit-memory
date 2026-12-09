// Where the service serves the interface. Shared with vite.config.ts (base) and the router (basename) so all three
// agree; this file imports nothing so the Vite config can read it.
export const UI_BASE = "/ui";

/** The interface's pages, as router paths under UI_BASE. */
export const paths = {
  today: "/",
  memory: "/memory",
  settings: "/settings",
  kit: "/kit",
} as const;

/** The home page showing another day than today. */
export function dayPath(date: string): string {
  return `/day/${date}`;
}

/** The memory page's parts, each under paths.memory. */
export const memoryPaths = {
  persona: `${paths.memory}/persona`,
  workstreams: `${paths.memory}/workstreams`,
  pages: `${paths.memory}/pages`,
  raw: `${paths.memory}/raw`,
  search: `${paths.memory}/search`,
} as const;

export function workstreamPath(name: string): string {
  return `${memoryPaths.workstreams}/${encodeURIComponent(name)}`;
}

export function pagePath(slug: string): string {
  return `${memoryPaths.pages}/${encodeURIComponent(slug)}`;
}

/** A transcript, by its id in raw/ (`<machine>/<client>/<month>/<session>`), opened at the lines `from` to `to`. */
export function rawPath(id: string, from: number | null = null, to: number | null = null): string {
  const lines = from === null ? "" : `?line=${from}${to !== null && to !== from ? `&to=${to}` : ""}`;
  return `${memoryPaths.raw}/${id.split("/").map(encodeURIComponent).join("/")}${lines}`;
}

export function searchPath(query: string, scope: string | null = null): string {
  const params = new URLSearchParams({ q: query });
  if (scope !== null) {
    params.set("scope", scope);
  }
  return `${memoryPaths.search}?${params}`;
}

/** The project's home on the web, linked from the settings page. */
export const PROJECT_URL = "https://github.com/kearril/tacit-memory";
