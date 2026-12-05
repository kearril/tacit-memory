import { scopeParamOf } from "../../lib/routes";
import type {
  CandidateOccurrenceView,
  PersonaEntryView,
  PersonaReport,
  PersonaSection,
  PersonaSectionView,
} from "../../api/memory";

const SECTION_ORDER = ["redLines", "workingRules", "preferences", "profile"] as const;

export interface PersonaScope {
  readonly key: string;
  readonly kind: "global" | "domain" | "workstream";
  readonly name: string | null;
  readonly trigger: string | null;
  readonly count: number;
}

interface PersonaRow {
  readonly scope: PersonaScope;
  readonly heading: string | null;
  readonly entry: PersonaEntryView;
}

export interface PersonaSectionRows {
  readonly section: PersonaSection | null;
  readonly rows: readonly PersonaRow[];
}

function countOf(sections: readonly PersonaSectionView[]): number {
  return sections.flatMap((section) => section.entries).filter((entry) => entry.code !== null).length;
}

export function personaScopes(report: PersonaReport): readonly PersonaScope[] {
  return [
    { key: "global", kind: "global", name: null, trigger: null, count: countOf(report.global) },
    ...report.domains.map((block) => ({
      key: `domain:${block.name}`,
      kind: "domain" as const,
      name: block.name,
      trigger: block.trigger,
      count: countOf(block.sections),
    })),
    ...report.workstreams.map((block) => ({
      key: `workstream:${block.name}`,
      kind: "workstream" as const,
      name: block.name,
      trigger: null,
      count: countOf(block.sections),
    })),
  ];
}

export function personaSections(report: PersonaReport, scopeKey: string | null): readonly PersonaSectionRows[] {
  const scopes = personaScopes(report);
  const blocks = [
    report.global,
    ...report.domains.map((b) => b.sections),
    ...report.workstreams.map((b) => b.sections),
  ];
  const rows = blocks.flatMap((sections, index) => {
    const scope = scopes[index];
    if (scopeKey !== null && scope.key !== scopeKey) {
      return [];
    }
    return sections.flatMap((section) =>
      section.entries.map((entry) => ({ section: section.section, row: { scope, heading: section.heading, entry } })),
    );
  });
  const known = SECTION_ORDER.map((section) => ({
    section,
    rows: rows.filter((row) => row.section === section).map((row) => row.row),
  }));
  const other = rows.filter((row) => row.section === null).map((row) => row.row);
  return other.length === 0 ? known : [...known, { section: null, rows: other }];
}

export function scopeKeyOf(params: URLSearchParams, report: PersonaReport): string | null {
  const key = scopeParamOf(params);
  return personaScopes(report).some((scope) => scope.key === key) ? key : null;
}

interface OccurrenceDay {
  readonly date: string;
  readonly rejected: boolean;
}

export function occurrenceDaysOf(occurrences: readonly CandidateOccurrenceView[]): readonly OccurrenceDay[] {
  const days = new Map<string, boolean>();
  for (const occurrence of occurrences) {
    days.set(occurrence.date, (days.get(occurrence.date) ?? false) || occurrence.rejected);
  }
  return [...days].map(([date, rejected]) => ({ date, rejected }));
}
