import type { GraphOrigin, TraceUnit, UnitFate } from "../../api/memory";

const SEGMENT_FATES = [
  "shown",
  "beyondTopK",
  "belowRelativeFloor",
  "beyondActivityCap",
  "belowThreshold",
  "beyondCandidates",
] as const;
export type SegmentFate = (typeof SEGMENT_FATES)[number];

export interface Segment {
  readonly fate: SegmentFate;
  readonly units: readonly TraceUnit[];
  readonly share: number;
}

export function segmentsOf(units: readonly TraceUnit[]): Segment[] {
  const ordered = units.toSorted((a, b) => a.fusedRank - b.fusedRank);
  return SEGMENT_FATES.map((fate) => {
    const members = ordered.filter((item) => segmentOf(item.fate) === fate);
    return { fate, units: members, share: units.length === 0 ? 0 : members.length / units.length };
  });
}

// Rare unreadable pages fall into beyondTopK rather than adding a dedicated segment.
function segmentOf(fate: UnitFate): SegmentFate {
  return fate === "unreadable" ? "beyondTopK" : fate;
}

export function scoreText(score: number): string {
  return score !== 0 && Math.abs(score) < 0.001 ? score.toExponential(1) : String(Number(score.toPrecision(2)));
}

export function optionalScoreText(score: number | null | undefined): string {
  return score === null || score === undefined ? "—" : scoreText(score);
}

export function graphOriginLabel(
  origin: GraphOrigin | undefined,
  labels: { readonly supersedes: string; readonly related: string },
): string | null {
  switch (origin) {
    case "supersedes":
      return labels.supersedes;
    case "related":
      return labels.related;
    default:
      return null;
  }
}
