import { useState } from "react";
import { Link } from "react-router";
import { PaperHint } from "../../components/pen";
import { copy } from "../../copy";
import { dayPath, paths } from "../../lib/routes";
import { dayOf, daysBetween, shadeOf, shiftKey } from "../../lib/today";
import { HISTORY_DAYS } from "./queries";

const text = copy.today.history;

/** Days shown by name in the list beside the heatmap (and as chips on a phone). */
const LISTED_DAYS = 8;

const shades = ["", "bg-forest-wash", "bg-forest-mist", "bg-forest/70", "bg-forest"] as const;
// Each square is drawn a little differently: three hand-cut corner sets, turned slightly.
const corners = ["rounded-[3px_4px_2px_4px]", "rounded-[4px_2px_4px_3px]", "rounded-[2px_4px_3px_2px]"] as const;
const turns = ["-rotate-3", "rotate-2", "-rotate-1", "rotate-3", "rotate-1", "-rotate-2"] as const;
// A hint is about as wide as twelve columns, so over the first and last six it hangs from that edge's side of the
// square instead of its middle, to stay inside the column.
const hintAlign = ["", "-translate-x-1/2", "-translate-x-full"] as const;

/** The square under the pointer and where its hint hangs; the words are read afresh, as the counts may still arrive. */
interface Hint {
  readonly key: string;
  readonly left: number;
  readonly top: number;
  readonly align: 0 | 1 | 2;
}

function dayLabel(key: string, today: string): string {
  const distance = daysBetween(key, today);
  if (distance === 0) {
    return copy.today.title;
  }
  if (distance === 1) {
    return text.yesterday;
  }
  return copy.today.dayTitle(dayOf(key));
}

/**
 * The left column: eighteen weeks of conversations as a hand-drawn heatmap, then the latest days by name. On a phone
 * only the days remain, as a row of chips to swipe through.
 */
export function History({
  today,
  selected,
  counts,
}: {
  readonly today: string;
  readonly selected: string;
  readonly counts: ReadonlyMap<string, number>;
}) {
  const cells = Array.from({ length: HISTORY_DAYS }, (_, i) => shiftKey(today, i + 1 - HISTORY_DAYS));
  const listed = Array.from({ length: LISTED_DAYS }, (_, i) => shiftKey(today, -i));
  const to = (key: string) => (key === today ? paths.today : dayPath(key));
  const [hint, setHint] = useState<Hint | null>(null);

  return (
    <nav aria-label={text.days}>
      <div className="hidden desk:block">
        <h2 className="m-0 mb-2.5 ml-0.5 text-sm font-medium text-ink-soft">{text.heading}</h2>
        {/* A pointer's shortcut to any day: kept out of the tab order and from screen readers, which have the list. */}
        <div
          aria-hidden="true"
          onPointerLeave={() => setHint(null)}
          className="slide-mark mb-1.5 grid grid-flow-col grid-cols-[repeat(18,minmax(0,1fr))] grid-rows-[repeat(7,9px)] gap-[3px] [--mark-x:4px] [--mark-y:4px] [--mark:--heat-mark] before:rounded-full before:border-[1.6px] before:border-amber"
        >
          {cells.map((key, i) => {
            const column = Math.floor(i / 7);
            const shade = shadeOf(counts.get(key) ?? 0);
            const look = shade === 0 ? "border border-pencil-soft/55 bg-sheet/55" : shades[shade];
            return (
              <Link
                key={key}
                to={to(key)}
                tabIndex={-1}
                data-current={key === selected ? "" : undefined}
                onPointerEnter={(event) => {
                  // A tap would leave the hint behind on the next page: only a mouse ever leaves a square.
                  if (event.pointerType !== "mouse") {
                    return;
                  }
                  const cell = event.currentTarget;
                  const align = column < 6 ? 0 : column > 11 ? 2 : 1;
                  const left = cell.offsetLeft + [0, cell.offsetWidth / 2, cell.offsetWidth][align];
                  setHint({ key, left, top: cell.offsetTop, align });
                }}
                className={`block ${corners[i % 3]} ${turns[i % 6]} ${look} hover:outline-[1.4px] hover:outline-offset-1 hover:outline-ink-muted hover:outline-solid not-supports-[anchor-name:--a]:data-current:rounded-full not-supports-[anchor-name:--a]:data-current:outline-[1.6px] not-supports-[anchor-name:--a]:data-current:outline-offset-2 not-supports-[anchor-name:--a]:data-current:outline-amber not-supports-[anchor-name:--a]:data-current:outline-solid`}
              />
            );
          })}
          {hint && (
            <PaperHint
              className={`-mt-2 -translate-y-full ${hintAlign[hint.align]}`}
              style={{ left: hint.left, top: hint.top }}
            >
              {text.sessionsLabel(dayLabel(hint.key, today), counts.get(hint.key) ?? 0)}
            </PaperHint>
          )}
        </div>
        <div aria-hidden="true" className="mb-6 flex justify-between px-0.5 text-[11px] text-ink-muted/80 tabular-nums">
          <span>{copy.memory.raw.monthShort(dayOf(cells[0] ?? today).getMonth() + 1)}</span>
          <span>{copy.memory.raw.monthShort(dayOf(cells[Math.floor(cells.length / 2)] ?? today).getMonth() + 1)}</span>
          <span>{copy.memory.raw.monthShort(dayOf(today).getMonth() + 1)}</span>
        </div>
      </div>
      <ul className="slide-mark m-0 flex list-none gap-1.5 overflow-x-auto p-0 pb-1 [--mark:--day-mark] before:rounded-lg before:border before:border-forest/35 before:bg-sheet desk:flex-col desk:gap-0.5 desk:overflow-visible">
        {listed.map((key) => {
          const count = counts.get(key) ?? 0;
          const label = dayLabel(key, today);
          const current = key === selected;
          return (
            <li key={key} className="flex-none">
              <Link
                to={to(key)}
                aria-current={current ? "page" : undefined}
                aria-label={text.sessionsLabel(label, count)}
                className="flex min-h-11 items-center justify-between gap-4 rounded-lg border border-transparent px-3 text-[15px] whitespace-nowrap text-ink-soft no-underline transition-colors hover:bg-sheet/70 hover:text-ink aria-[current=page]:font-semibold aria-[current=page]:text-ink not-supports-[anchor-name:--a]:aria-[current=page]:border-forest/35 not-supports-[anchor-name:--a]:aria-[current=page]:bg-sheet motion-reduce:transition-none desk:min-h-0 desk:py-1.5"
              >
                <span className="flex items-center gap-2">
                  <span
                    aria-hidden="true"
                    className={`size-1.5 rounded-full ${current ? "bg-forest" : "bg-transparent"}`}
                  />
                  {label}
                </span>
                <span className="text-[14px] text-ink-muted tabular-nums">{text.sessions(count)}</span>
              </Link>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}
