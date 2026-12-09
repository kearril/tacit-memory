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

/** The project's home on the web, linked from the settings page. */
export const PROJECT_URL = "https://github.com/kearril/tacit-memory";
