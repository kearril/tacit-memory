import { StarDoodle, StrikeDoodle, TickDoodle } from "../../components/doodles";
import { SketchButton, Tag } from "../../components/pen";
import { copy } from "../../copy";
import { elementPoint, type ScreenPoint } from "../../lib/paper-world";
import { candidateKey, type DayCandidate, relativeAge } from "../../lib/today";
import type { Verdict } from "./queries";

const text = copy.today;

/** A candidate the person has just decided on; kept on the board until the next visit so the grid never jumps. */
export interface Decided {
  readonly candidate: DayCandidate;
  readonly verdict: Verdict;
}

function ageLabel(added: string, referenceDate: string): string {
  const age = relativeAge(added, referenceDate);
  switch (age.kind) {
    case "today":
      return text.clock(age.date);
    case "yesterday":
      return text.board.earlierYesterday;
    case "daysAgo":
      return text.board.earlierDaysAgo(age.days);
    case "date":
      return text.board.earlierOn(age.date);
  }
}

/**
 * Pinned amber sticky notes at the top of the desk spread: gathers every candidate awaiting a nod (today's, and on
 * today also any unresolved ones from earlier days) so the reader can clear the inbox in one pass.
 */
export function StickyBoard({
  candidates,
  referenceDate,
  decided,
  busy,
  onReview,
}: {
  readonly candidates: readonly DayCandidate[];
  readonly referenceDate: string;
  readonly decided: ReadonlyMap<string, Decided>;
  readonly busy: boolean;
  readonly onReview: (candidate: DayCandidate, verdict: Verdict, point?: ScreenPoint | null) => void;
}) {
  if (candidates.length === 0) {
    return null;
  }
  const waiting = candidates.filter((candidate) => !decided.has(candidateKey(candidate))).length;

  return (
    <section aria-labelledby="sticky-board-heading" className="mt-7">
      <div className="mb-3.5 flex items-center gap-2">
        <StarDoodle sway={waiting > 0} />
        <h2 id="sticky-board-heading" className="m-0 font-serif text-lg font-semibold text-amber-ink">
          {text.board.heading}
        </h2>
        <span className="text-sm text-ink-muted">
          {waiting > 0 ? text.board.pendingCount(waiting) : text.board.done}
        </span>
      </div>
      <div className={candidates.length === 1 ? "max-w-xl" : "grid grid-cols-1 items-stretch gap-4 desk:grid-cols-2"}>
        {candidates.map((candidate, index) => {
          const key = candidateKey(candidate);
          const outcome = decided.get(key);
          const age = relativeAge(candidate.added, referenceDate);
          const isEarlier = age.kind !== "today";
          const tilt =
            outcome !== undefined
              ? ""
              : index % 2 === 0
                ? "desk:-rotate-[0.55deg] hover:rotate-0 motion-reduce:rotate-0"
                : "desk:rotate-[0.55deg] hover:rotate-0 motion-reduce:rotate-0";
          const surface =
            outcome?.verdict === "keep"
              ? "border-forest-mist/80 bg-forest-wash/55"
              : outcome?.verdict === "drop"
                ? "border-pencil-soft bg-sheet/65 opacity-75"
                : "border-amber-line/85 bg-note shadow-[0_2px_0_color-mix(in_srgb,var(--color-amber)_10%,transparent)]";

          return (
            <article
              key={key}
              className={`relative flex flex-col rounded-sketch-soft border-pen px-5 pt-5 pb-4 transition-[transform,background-color,border-color,opacity] duration-200 motion-reduce:transition-none ${surface} ${tilt}`}
            >
              <span
                aria-hidden="true"
                className="pointer-events-none absolute -top-2 left-1/2 h-3.5 w-12 -translate-x-1/2 -rotate-2 bg-tape"
              />
              <header className="mb-2.5 flex flex-wrap items-center justify-between gap-2 text-xs">
                <div className="flex flex-wrap items-center gap-1.5">
                  <Tag tone={outcome?.verdict === "keep" ? "forest" : "amber"}>{candidate.section}</Tag>
                  {candidate.domain && (
                    <span className="rounded-sketch-soft bg-amber-wash px-1.5 py-0.5 text-amber-ink">
                      {candidate.domain}
                    </span>
                  )}
                </div>
                <span
                  className={`tabular-nums ${
                    isEarlier
                      ? "rounded-sketch-soft bg-amber-fill/55 px-1.5 py-0.5 font-medium text-amber-ink"
                      : "text-ink-muted"
                  }`}
                >
                  {ageLabel(candidate.added, referenceDate)}
                </span>
              </header>

              <p
                className={`m-0 font-serif text-[17px] leading-snug font-semibold text-ink ${
                  outcome?.verdict === "drop" ? "line-through decoration-pencil" : ""
                }`}
              >
                {candidate.text}
              </p>

              {(candidate.tags || candidate.domain) && (
                <p className="mt-1.5 mb-0 text-[13.5px] text-ink-soft">
                  {candidate.domain && text.ask.inDomain(candidate.domain)}
                  {candidate.tags && text.ask.onlyFor(candidate.tags)}
                  {text.ask.suggest} {candidate.section}
                </p>
              )}

              <footer className="mt-auto pt-4">
                {outcome?.verdict === "keep" ? (
                  <p role="status" className="m-0 flex items-center gap-2 text-sm text-forest">
                    <TickDoodle drawn size={16} />
                    <span>
                      {text.ask.kept} <Tag tone="forest">{candidate.section}</Tag>
                    </span>
                  </p>
                ) : outcome?.verdict === "drop" ? (
                  <p role="status" className="m-0 flex items-center gap-2 text-sm text-ink-muted">
                    <StrikeDoodle drawn size={18} />
                    {text.ask.dropped}
                  </p>
                ) : (
                  <div className="flex flex-wrap gap-2.5">
                    <SketchButton
                      disabled={busy}
                      onClick={(event) => onReview(candidate, "keep", elementPoint(event.currentTarget))}
                    >
                      {text.ask.keep}
                    </SketchButton>
                    <SketchButton
                      variant="secondary"
                      disabled={busy}
                      onClick={(event) => onReview(candidate, "drop", elementPoint(event.currentTarget))}
                    >
                      {text.ask.drop}
                    </SketchButton>
                  </div>
                )}
              </footer>
            </article>
          );
        })}
      </div>
    </section>
  );
}
