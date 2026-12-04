import type { ServiceLogLevel } from "../api/logs";
import type { PageType } from "../api/memory";
import type { PromptName } from "../api/prompts";

type RouteParams = Readonly<Record<string, string | undefined>>;

export function isCalendarDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/u.test(value)) {
    return false;
  }
  const date = new Date(`${value}T00:00:00Z`);
  return !Number.isNaN(date.getTime()) && date.toISOString().startsWith(value);
}

export const LOGIN_PATH = "/login";
export const DASHBOARD_PATH = "/dashboard";
export const BACKUPS_ANCHOR = "backups";

export function dashboardPathOf(anchor?: typeof BACKUPS_ANCHOR): string {
  return anchor === undefined ? DASHBOARD_PATH : `${DASHBOARD_PATH}#${anchor}`;
}

export const SETTINGS_PATH = "/settings";

export const SECTIONS = [
  "machine",
  "models",
  "bindings",
  "judgment",
  "consolidation",
  "backup",
  "sync",
  "access",
  "advanced",
] as const;

export type SectionId = (typeof SECTIONS)[number];

export function sectionIdOf(section: SectionId): string {
  return `settings-${section}`;
}

export function settingsPathOf(section?: SectionId): string {
  return section === undefined ? SETTINGS_PATH : `${SETTINGS_PATH}#${sectionIdOf(section)}`;
}

export const PROMPTS_PATH = "/prompts";
export const PROMPT_NAMES = ["instructions", "rules", "resident", "skill"] as const satisfies readonly PromptName[];
export const DEFAULT_PROMPT: PromptName = "instructions";
export const PROMPT_ROUTE = `${PROMPTS_PATH}/:name`;

export function promptPathOf(name: PromptName): string {
  return `${PROMPTS_PATH}/${name}`;
}

export function promptNameOf(params: RouteParams): PromptName | undefined {
  return PROMPT_NAMES.find((name) => name === params.name);
}

export const LOGS_PATH = "/logs";
export const LOG_ROUTE = `${LOGS_PATH}/:date`;

export function logDateOf(params: RouteParams): string | undefined {
  return params.date !== undefined && isCalendarDate(params.date) ? params.date : undefined;
}

export function logPathOf(date: string, today: string): string {
  return date === today ? LOGS_PATH : `${LOGS_PATH}/${date}`;
}

export const LEVELS = ["information", "warning", "error"] as const satisfies readonly ServiceLogLevel[];
export const ALL_LEVELS: ReadonlySet<ServiceLogLevel> = new Set(LEVELS);

export interface LogFilters {
  readonly levels: ReadonlySet<ServiceLogLevel>;
  readonly query: string;
}

export function filtersOf(search: URLSearchParams): LogFilters {
  const named = (search.get("level") ?? "").split(",");
  const levels = LEVELS.filter((level) => named.includes(level));
  return { levels: levels.length === 0 ? ALL_LEVELS : new Set(levels), query: search.get("q") ?? "" };
}

export function searchOf(filters: LogFilters): string {
  const search = new URLSearchParams();
  if (filters.levels.size < LEVELS.length) {
    search.set("level", LEVELS.filter((level) => filters.levels.has(level)).join(","));
  }
  if (filters.query !== "") {
    search.set("q", filters.query);
  }
  const text = search.toString();
  return text === "" ? "" : `?${text}`;
}

export function logsPathOf(filters: LogFilters): string {
  return `${LOGS_PATH}${searchOf(filters)}`;
}

export const MEMORY_VIEWS = ["persona", "workstreams", "pages", "activity", "search"] as const;
type MemoryView = (typeof MEMORY_VIEWS)[number];

export const MEMORY_PATH = "/memory";

export function memoryPathOf(view: MemoryView): string {
  return `${MEMORY_PATH}/${view}`;
}

export const CANDIDATES_ANCHOR = "candidates";

const SCOPE_PARAM = "scope";

export function scopeParamOf(params: URLSearchParams): string | null {
  return params.get(SCOPE_PARAM);
}

export function scopeParams(key: string | null): Record<string, string> {
  return key === null ? {} : { [SCOPE_PARAM]: key };
}

export function personaPathOf(anchor?: typeof CANDIDATES_ANCHOR): string {
  const path = memoryPathOf("persona");
  return anchor === undefined ? path : `${path}#${anchor}`;
}

export const WORKSTREAM_ROUTE = `${memoryPathOf("workstreams")}/:name`;

export function workstreamPathOf(name: string): string {
  return `${memoryPathOf("workstreams")}/${encodeURIComponent(name)}`;
}

export function workstreamNameOf(params: RouteParams): string | null {
  return params.name ?? null;
}

export const PAGE_TYPES = ["incident", "decision", "entity", "work"] as const satisfies readonly PageType[];

export interface PageFilter {
  readonly workstream: string;
  readonly type: PageType | "";
  readonly q: string;
}

export function pageFilterOf(params: URLSearchParams): PageFilter {
  const type = params.get("type") ?? "";
  return {
    workstream: params.get("workstream") ?? "",
    type: PAGE_TYPES.find((candidate) => candidate === type) ?? "",
    q: params.get("q") ?? "",
  };
}

export function pageFilterParams(filter: PageFilter): URLSearchParams {
  const params = new URLSearchParams();
  for (const key of ["workstream", "type", "q"] as const) {
    if (filter[key] !== "") {
      params.set(key, filter[key]);
    }
  }
  return params;
}

export function pagesPathOf(filter: Partial<PageFilter> = {}): string {
  const params = pageFilterParams({ workstream: "", type: "", q: "", ...filter }).toString();
  return params === "" ? memoryPathOf("pages") : `${memoryPathOf("pages")}?${params}`;
}

export function sectionAnchor(name: string): string {
  return `section-${name}`;
}

export function sectionHash(name: string): string {
  return `#${encodeURIComponent(sectionAnchor(name))}`;
}

export const PAGE_ROUTE = `${memoryPathOf("pages")}/:workstream/:slug`;

export function pagePathOf(id: string, section?: string): string {
  const path = `${memoryPathOf("pages")}/${id.split("/").map(encodeURIComponent).join("/")}`;
  return section === undefined ? path : `${path}${sectionHash(section)}`;
}

export function pageOf(params: RouteParams): {
  readonly id: string;
  readonly workstream: string;
  readonly slug: string;
} {
  const { workstream = "", slug = "" } = params;
  return { id: `${workstream}/${slug}`, workstream, slug };
}

export interface ActivityQuery {
  readonly month: string;
  readonly day: string | null;
  readonly workstream: string | null;
}

const MONTH = /^\d{4}-(0[1-9]|1[0-2])$/u;

export function activityQueryOf(search: URLSearchParams, current: string): ActivityQuery {
  const day = search.get("day");
  const validDay = day !== null && isCalendarDate(day) ? day : null;
  const month = search.get("month");
  return {
    month: month !== null && MONTH.test(month) ? month : (validDay?.slice(0, 7) ?? current),
    day: validDay,
    workstream: search.get("workstream") || null,
  };
}

export function activityParams(query: Partial<ActivityQuery>): URLSearchParams {
  const params = new URLSearchParams();
  if (query.month !== undefined) params.set("month", query.month);
  if (query.day != null) params.set("day", query.day);
  if (query.workstream != null) params.set("workstream", query.workstream);
  return params;
}

export function activityPathOf(query: Partial<ActivityQuery>): string {
  const params = activityParams(query).toString();
  return params === "" ? memoryPathOf("activity") : `${memoryPathOf("activity")}?${params}`;
}

export function dayAnchor(date: string): string {
  return `day-${date}`;
}

export interface SearchFields {
  readonly query: string;
  readonly workstream: string;
  readonly from: string;
  readonly to: string;
  readonly kind: "" | "pages" | "activities";
  readonly minRerankScore: string;
  readonly topK: string;
  readonly candidates: string;
}

export const EMPTY_SEARCH: SearchFields = {
  query: "",
  workstream: "",
  from: "",
  to: "",
  kind: "",
  minRerankScore: "",
  topK: "",
  candidates: "",
};

const SEARCH_PARAMS: Readonly<Record<keyof SearchFields, string>> = {
  query: "q",
  workstream: "workstream",
  from: "from",
  to: "to",
  kind: "kind",
  minRerankScore: "min",
  topK: "topK",
  candidates: "candidates",
};

const COUNT = /^[1-9]\d*$/;
const SCORE = /^\d+(\.\d+)?$/;

export function searchFieldsOf(params: URLSearchParams): SearchFields {
  const read = (key: keyof SearchFields, valid: (value: string) => boolean = () => true) => {
    const value = params.get(SEARCH_PARAMS[key])?.trim() ?? "";
    return valid(value) ? value : "";
  };
  const kind = read("kind");
  return {
    // Keep the query untrimmed: recall embeds it verbatim, so whitespace changes the vector.
    query: params.get(SEARCH_PARAMS.query) ?? "",
    workstream: read("workstream"),
    from: read("from", isCalendarDate),
    to: read("to", isCalendarDate),
    kind: kind === "pages" || kind === "activities" ? kind : "",
    minRerankScore: read("minRerankScore", (value) => SCORE.test(value)),
    topK: read("topK", (value) => COUNT.test(value)),
    candidates: read("candidates", (value) => COUNT.test(value)),
  };
}

export function searchParamsOf(fields: SearchFields): URLSearchParams {
  const params = new URLSearchParams();
  for (const key of Object.keys(SEARCH_PARAMS) as (keyof SearchFields)[]) {
    const value = fields[key];
    if (value.trim() !== "") {
      params.set(SEARCH_PARAMS[key], key === "query" ? value : value.trim());
    }
  }
  return params;
}

type ParsedRoute =
  | { readonly kind: "login" }
  | { readonly kind: "dashboard" }
  | { readonly kind: "settings" }
  | { readonly kind: "prompts"; readonly name: PromptName | undefined }
  | { readonly kind: "logs"; readonly date: string | undefined }
  | { readonly kind: "memory"; readonly view: MemoryView | undefined; readonly target?: string }
  | { readonly kind: "unknown" };

export function routeOf(pathname: string): ParsedRoute {
  if (pathname === LOGIN_PATH) {
    return { kind: "login" };
  }
  if (pathname === DASHBOARD_PATH) {
    return { kind: "dashboard" };
  }
  if (pathname === SETTINGS_PATH) {
    return { kind: "settings" };
  }
  if (pathname === PROMPTS_PATH || pathname.startsWith(`${PROMPTS_PATH}/`)) {
    return { kind: "prompts", name: promptNameOf({ name: pathname.slice(PROMPTS_PATH.length + 1) }) };
  }
  if (pathname === LOGS_PATH || pathname.startsWith(`${LOGS_PATH}/`)) {
    return { kind: "logs", date: logDateOf({ date: pathname.slice(LOGS_PATH.length + 1) }) };
  }
  if (pathname === MEMORY_PATH || pathname.startsWith(`${MEMORY_PATH}/`)) {
    const segments = pathname.slice(MEMORY_PATH.length).split("/").filter(Boolean);
    const view = MEMORY_VIEWS.find((candidate) => candidate === segments[0]);
    if (view === "workstreams" && segments[1] !== undefined) {
      return { kind: "memory", view, target: decodeSegment(segments[1]) };
    }
    if (view === "pages" && segments[1] !== undefined && segments[2] !== undefined) {
      return { kind: "memory", view, target: `${decodeSegment(segments[1])}/${decodeSegment(segments[2])}` };
    }
    return { kind: "memory", view };
  }
  return { kind: "unknown" };
}

function decodeSegment(segment: string): string {
  try {
    return decodeURIComponent(segment);
  } catch {
    return segment;
  }
}
