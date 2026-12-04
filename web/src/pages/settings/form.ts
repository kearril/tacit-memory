import type { ConfigFile, ConfigKeyPath, ConfigProblem, ConfigView } from "../../api/config";
import type { SectionId } from "../../lib/routes";

type FieldKind = "integer" | "number" | "text" | "choice" | "toggle";

export const ON = "on";

interface Field {
  readonly path: string;
  readonly section: SectionId;
  readonly kind: FieldKind;
  readonly group?: string;
  readonly within?: string;
}

export type Value = number | string | null;

export const MODELS = ["embedding", "reranker", "decision"] as const;
export const RETRIEVAL = ["retrieval.candidates", "retrieval.topK", "retrieval.minRerankScore"] as const;
export const CONSOLIDATION = [
  "remindAfterDays",
  "remindCandidates",
  "budgetSeconds",
  "maxConcurrency",
  "hintEntryLength",
  "hintResidentLength",
] as const;
export const CONSOLIDATION_PATHS = CONSOLIDATION.map((key) => `consolidation.${key}`);
export const JUDGMENTS = ["samePreference", "samePage", "sameTopic", "ruleConflict"] as const;
export const JUDGMENT_GROUPS = JUDGMENTS.map((judgment) => `decision.${judgment}`);

interface Presentation {
  readonly section: SectionId;
  readonly kind?: Exclude<FieldKind, "toggle">;
  readonly group?: string;
  readonly within?: string;
  readonly restorable?: false;
  readonly defaultDisplay?: string;
}

const model = (model: (typeof MODELS)[number]) => `models.${model}`;

// Exhaustive over ConfigKeyPath so adding a backend key forces an entry here.
const PRESENTATION: Readonly<Record<ConfigKeyPath, Presentation>> = {
  "server.port": { section: "advanced", kind: "integer" },
  "server.host": { section: "access", kind: "text", restorable: false },
  "memory.path": { section: "advanced" },
  language: { section: "advanced" },
  "machine.name": { section: "machine", kind: "text" },
  "machine.description": { section: "machine", kind: "text", restorable: false },
  "limits.brief": { section: "advanced", kind: "integer" },
  "limits.page.minAliases": { section: "advanced", kind: "integer" },
  "models.embedding.provider": { section: "models", kind: "choice", within: model("embedding") },
  "models.embedding.url": { section: "models", kind: "text", within: model("embedding") },
  "models.embedding.model": { section: "models", kind: "text", within: model("embedding") },
  "models.embedding.apiKey": { section: "models" },
  "models.reranker.provider": { section: "models", kind: "choice", within: model("reranker") },
  "models.reranker.url": { section: "models", kind: "text", within: model("reranker") },
  "models.reranker.model": { section: "models", kind: "text", within: model("reranker") },
  "models.reranker.apiKey": { section: "models" },
  "models.decision.provider": { section: "models", kind: "choice", within: model("decision") },
  "models.decision.url": { section: "models", kind: "text", within: model("decision") },
  "models.decision.model": { section: "models", kind: "text", within: model("decision") },
  "models.decision.apiKey": { section: "models" },
  "retrieval.candidates": { section: "judgment", kind: "integer" },
  "retrieval.topK": { section: "judgment", kind: "integer" },
  "retrieval.minRerankScore": { section: "judgment", kind: "number" },
  "decision.samePreference.certain": { section: "judgment", kind: "number", group: "decision.samePreference" },
  "decision.samePreference.unlikely": { section: "judgment", kind: "number", group: "decision.samePreference" },
  "decision.samePage.certain": { section: "judgment", kind: "number", group: "decision.samePage" },
  "decision.samePage.unlikely": { section: "judgment", kind: "number", group: "decision.samePage" },
  "decision.sameTopic.certain": { section: "judgment", kind: "number", group: "decision.sameTopic" },
  "decision.sameTopic.unlikely": { section: "judgment", kind: "number", group: "decision.sameTopic" },
  "decision.ruleConflict.certain": { section: "judgment", kind: "number", group: "decision.ruleConflict" },
  "decision.ruleConflict.unlikely": { section: "judgment", kind: "number", group: "decision.ruleConflict" },
  "consolidation.remindAfterDays": { section: "consolidation", kind: "integer" },
  "consolidation.remindCandidates": { section: "consolidation", kind: "integer" },
  "consolidation.budgetSeconds": { section: "consolidation", kind: "integer" },
  "consolidation.maxConcurrency": { section: "consolidation", kind: "integer" },
  "consolidation.hintEntryLength": { section: "consolidation", kind: "integer" },
  "consolidation.hintResidentLength": { section: "consolidation", kind: "integer" },
  "backup.keep": { section: "backup", kind: "integer" },
  "backup.webdav.url": { section: "backup", kind: "text", restorable: false },
  "backup.webdav.username": { section: "backup", kind: "text", restorable: false },
  "backup.webdav.password": { section: "backup" },
  "backup.webdav.file": { section: "backup", kind: "text", defaultDisplay: "tacit-backup.zip" },
  "sync.remote": { section: "sync", kind: "text", restorable: false },
  "sync.pullMinutes": { section: "sync", kind: "integer" },
};

const PRESENTATION_BY_PATH: ReadonlyMap<string, Presentation> = new Map(Object.entries(PRESENTATION));

export const FIELDS: readonly Field[] = (() => {
  const seenToggles = new Set<string>();
  return Object.entries(PRESENTATION).flatMap(([path, shown]): Field[] => {
    if (shown.kind === undefined) {
      return [];
    }
    const field: Field = { ...shown, path, kind: shown.kind };
    if (shown.within !== undefined && !seenToggles.has(shown.within)) {
      seenToggles.add(shown.within);
      return [{ path: shown.within, section: shown.section, kind: "toggle" }, field];
    }
    return [field];
  });
})();

function secretsOf(view: ConfigView): ConfigKeyPath[] {
  return view.keys.filter((key) => key.secret).map((key) => key.path);
}

function readOnlyOf(view: ConfigView): ConfigKeyPath[] {
  return view.keys.filter((key) => key.readOnly).map((key) => key.path);
}

type SecretEdits = Readonly<Record<string, string | null>>;

export type Drafts = Readonly<Record<string, string>>;

export function draftsOf(view: ConfigView): Drafts {
  return Object.fromEntries([
    ...FIELDS.map((field) => [
      field.path,
      field.kind === "toggle"
        ? present(view.file, field.path)
          ? ON
          : ""
        : textOf(effective(view, "file", field.path)),
    ]),
    ...view.secrets.map((secret) => [secret.path, secret.value ?? ""]),
  ]);
}

export function edit(drafts: Drafts, path: string, text: string): Drafts {
  return { ...drafts, [path]: text };
}

export function restoreDefault(view: ConfigView, drafts: Drafts, path: string): Drafts {
  const restored = { ...drafts };
  for (const field of fieldsAt(path)) {
    restored[field.path] = textOf(valueAt(view.defaults, field.path));
  }
  return restored;
}

export function restoreDefaults(view: ConfigView, drafts: Drafts, paths: readonly string[]): Drafts {
  return paths.reduce((current, path) => restoreDefault(view, current, path), drafts);
}

export function defaultDisplayOf(view: ConfigView, path: string): string | null {
  const fields = fieldsAt(path);
  if (fields.length === 0) {
    return null;
  }
  const parts: string[] = [];
  for (const field of fields) {
    const presentation = PRESENTATION_BY_PATH.get(field.path);
    if (presentation?.restorable === false) {
      return null;
    }
    if (presentation?.defaultDisplay !== undefined) {
      parts.push(presentation.defaultDisplay);
      continue;
    }
    const value = valueAt(view.defaults, field.path);
    if (value === null) {
      return null;
    }
    parts.push(textOf(value));
  }
  return parts.join(" / ");
}

export function differedCount(view: ConfigView, drafts: Drafts, paths: readonly string[]): number {
  return paths.filter((path) => differsFromDefault(view, drafts, path)).length;
}

export function changedPaths(view: ConfigView, drafts: Drafts): string[] {
  const original = draftsOf(view);
  return [
    ...FIELDS.filter((field) => !isOff(drafts, field.path))
      .filter((field) => !sameInput(drafts[field.path] ?? "", original[field.path] ?? "", field.kind))
      .map((field) => field.path),
    ...Object.keys(secretEdits(view, drafts)),
  ];
}

function secretEdits(view: ConfigView, drafts: Drafts): SecretEdits {
  const edits: Record<string, string | null> = {};
  for (const secret of view.secrets) {
    if (secret.source === "environment" || isOff(drafts, secret.path)) {
      continue;
    }
    const typed = drafts[secret.path] ?? "";
    const value = typed.trim() === "" ? null : typed;
    if (value !== (secret.value ?? null)) {
      edits[secret.path] = value;
    }
  }
  return edits;
}

export function differsFromDefault(view: ConfigView, drafts: Drafts, path: string): boolean {
  return fieldsAt(path).some(
    (field) => !sameInput(drafts[field.path] ?? "", textOf(valueAt(view.defaults, field.path)), field.kind),
  );
}

export function outOfRange(
  view: ConfigView,
  drafts: Drafts,
  path: string,
): { readonly min: number; readonly max: number } | null {
  const key = view.keys.find((item) => item.path === path);
  const value = parse(drafts[path] ?? "", "number");
  if (key?.min == null || key.max == null || typeof value !== "number") {
    return null;
  }
  return value < key.min || value > key.max ? { min: key.min, max: key.max } : null;
}

export function restartsAmong(view: ConfigView, paths: readonly string[]): number {
  return paths.filter((path) => view.keys.some((key) => key.path === path && key.restart)).length;
}

export function bodyOf(
  view: ConfigView,
  drafts: Drafts,
): { readonly config: ConfigFile; readonly secrets: SecretEdits; readonly invalid: string[] } {
  const invalid: string[] = [];
  const values = new Map<string, Value>();
  for (const field of FIELDS.filter((field) => field.kind !== "toggle" && !isOff(drafts, field.path))) {
    const value = parse(drafts[field.path] ?? "", field.kind);
    if (value === undefined) {
      invalid.push(field.path);
    }
    values.set(field.path, value ?? valueAt(view.defaults, field.path));
  }

  let config: ConfigFile = structuredClone(view.file);
  for (const field of FIELDS.filter((field) => field.group === undefined && values.has(field.path))) {
    const value = values.get(field.path) ?? null;
    config = setAt(config, field.path, value === valueAt(view.defaults, field.path) ? null : value);
  }
  for (const group of new Set(FIELDS.flatMap((field) => (field.group === undefined ? [] : [field.group])))) {
    const pair = fieldsAt(group);
    const asDefault = pair.every((field) => values.get(field.path) === valueAt(view.defaults, field.path));
    config = setAt(
      config,
      group,
      asDefault ? null : Object.fromEntries(pair.map((field) => [lastKey(field.path), values.get(field.path) ?? null])),
    );
  }
  for (const toggle of FIELDS.filter((field) => field.kind === "toggle" && drafts[field.path] !== ON)) {
    config = setAt(config, toggle.path, null);
  }
  if (valueAt(config, "backup.webdav.url") === null && valueAt(config, "backup.webdav.username") === null) {
    config = setAt(config, "backup.webdav", null);
  }
  return { config, secrets: secretEdits(view, drafts), invalid };
}

export interface Pending {
  readonly path: string;
  readonly running: string;
  readonly saved: string;
}

export function pendingRestart(view: ConfigView): Pending[] {
  return view.keys
    .filter((key) => key.restart)
    .map((key) => ({
      path: key.path,
      running: textOf(effective(view, "running", key.path)),
      saved: textOf(effective(view, "file", key.path)),
    }))
    .filter((item) => item.running !== item.saved);
}

export function drifted(view: ConfigView): string[] {
  return view.keys
    .filter((key) => !key.restart && !key.readOnly)
    .filter((key) => textOf(effective(view, "file", key.path)) !== textOf(effective(view, "running", key.path)))
    .map((key) => key.path);
}

export interface PlacedProblems {
  readonly byField: Readonly<Record<string, string[]>>;
  readonly bySection: Partial<Record<SectionId, number>>;
  readonly unplaced: readonly ConfigProblem[];
  readonly first: string | null;
}

export function placeProblems(view: ConfigView, problems: readonly ConfigProblem[]): PlacedProblems {
  const byField: Record<string, string[]> = {};
  const bySection: Partial<Record<SectionId, number>> = {};
  const unplaced: ConfigProblem[] = [];
  const readOnly = readOnlyOf(view);
  const secrets = secretsOf(view);
  const apartPaths = new Set<string>([...readOnly, ...secrets]);
  for (const problem of problems) {
    const section =
      FIELDS.find((field) => field.path === problem.path || field.group === problem.path)?.section ??
      (apartPaths.has(problem.path) ? PRESENTATION_BY_PATH.get(problem.path)?.section : undefined);
    if (section === undefined) {
      unplaced.push(problem);
      continue;
    }
    (byField[problem.path] ??= []).push(problem.message);
    bySection[section] = (bySection[section] ?? 0) + 1;
  }
  const order = [...readOnly, ...FIELDS.flatMap((field) => [field.group, field.path]), ...secrets];
  const first = order.find((path) => path !== undefined && byField[path] !== undefined);
  return { byField, bySection, unplaced, first: first ?? null };
}

function isOff(drafts: Drafts, path: string): boolean {
  const toggle = FIELDS.find((field) => field.kind === "toggle" && path.startsWith(`${field.path}.`));
  return toggle !== undefined && drafts[toggle.path] !== ON;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

// Key paths follow `config.yaml` casing (`backup.webdav.url`), whereas JSON keys may differ (`webDav`), so match case-insensitively.
function nodeAt(file: ConfigFile, path: string): unknown {
  let node: unknown = file;
  for (const key of path.split(".")) {
    if (!isRecord(node)) {
      return undefined;
    }
    node = node[keyIn(node, key)];
  }
  return node;
}

function present(file: ConfigFile, path: string): boolean {
  const node = nodeAt(file, path);
  return node !== null && node !== undefined;
}

export function fieldsAt(path: string): readonly Field[] {
  return FIELDS.filter((field) => field.path === path || field.group === path);
}

export function inputIdOf(path: string): string {
  const field = fieldsAt(path)[0];
  return `setting-${(field?.path ?? path).replaceAll(".", "-")}`;
}

export function valueAt(file: ConfigFile, path: string): Value {
  const node = nodeAt(file, path);
  return typeof node === "number" || typeof node === "string" ? node : null;
}

export function effective(view: ConfigView, which: "file" | "running", path: string): Value {
  return valueAt(view[which], path) ?? valueAt(view.defaults, path);
}

export function textOf(value: Value): string {
  return value === null ? "" : String(value);
}

function setAt(file: ConfigFile, path: string, value: unknown): ConfigFile {
  const root: unknown = file;
  if (!isRecord(root)) {
    return file;
  }
  let node = root;
  const keys = path.split(".");
  for (const key of keys.slice(0, -1)) {
    const name = keyIn(node, key);
    const next = node[name];
    if (isRecord(next)) {
      node = next;
    } else {
      const created: Record<string, unknown> = {};
      node[name] = created;
      node = created;
    }
  }
  node[keyIn(node, lastKey(path))] = value;
  return file;
}

function keyIn(record: Record<string, unknown>, key: string): string {
  return Object.keys(record).find((name) => name.toLowerCase() === key.toLowerCase()) ?? key;
}

function lastKey(path: string): string {
  return path.slice(path.lastIndexOf(".") + 1);
}

function parse(text: string, kind: FieldKind): Value | undefined {
  const trimmed = text.trim();
  if (trimmed === "") {
    return null;
  }
  if (kind !== "integer" && kind !== "number") {
    return trimmed;
  }
  const value = Number(trimmed);
  return Number.isFinite(value) && (kind === "number" || Number.isInteger(value)) ? value : undefined;
}

function sameInput(a: string, b: string, kind: FieldKind): boolean {
  const loose = kind === "integer" ? "number" : kind;
  const x = parse(a, loose);
  const y = parse(b, loose);
  return x === undefined || y === undefined ? a.trim() === b.trim() : x === y;
}
