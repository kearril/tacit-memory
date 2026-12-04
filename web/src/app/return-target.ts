import { DASHBOARD_PATH, LOGIN_PATH } from "../lib/routes";

// Shared with vite.config.ts (base) and the router (basename) so all three agree.
export const UI_BASE = "/ui";

interface RouterLocation {
  readonly pathname: string;
  readonly search: string;
  readonly hash: string;
}

// Reject protocol-relative paths (`//`), backslashes, and control characters to prevent open redirects.
export function safeReturnTarget(value: unknown): string | null {
  if (typeof value !== "string" || !value.startsWith(`${UI_BASE}/`) || value.startsWith(`${UI_BASE}//`)) {
    return null;
  }
  for (const character of value) {
    const code = character.codePointAt(0) ?? 0;
    if (character === "\\" || code < 0x20 || code === 0x7f) {
      return null;
    }
  }
  return value;
}

export function routerPathOf(target: string): string {
  const path = target.slice(UI_BASE.length);
  return path.length === 0 ? "/" : path;
}

export function targetOf(location: RouterLocation): string {
  return `${UI_BASE}${location.pathname}${location.search}${location.hash}`;
}

export function destinationAfterLogin(state: unknown): string {
  const from = typeof state === "object" && state !== null && "from" in state ? state.from : undefined;
  const target = safeReturnTarget(from);
  if (target === null) {
    return DASHBOARD_PATH;
  }
  const path = routerPathOf(target);
  return path === LOGIN_PATH || path.startsWith(`${LOGIN_PATH}?`) || path.startsWith(`${LOGIN_PATH}#`)
    ? DASHBOARD_PATH
    : path;
}
