import { MoonDoodle, SunDoodle } from "../../components/doodles";
import { TextButton } from "../../components/pen";
import { copy } from "../../copy";
import { type DayMark, type Filter, PERIODS, type Period } from "../../lib/today";

const text = copy.today;

const HOURS = ["00:00", "06:00", "12:00", "18:00", "24:00"] as const;

function PeriodIcon({ period }: { readonly period: Period }) {
  return period === "night" || period === "evening" ? <MoonDoodle size={14} /> : <SunDoodle size={14} />;
}

/**
 * Hand-drawn 24-hour daylight horizon: projects conversations, distilled memory writes and waiting rules along the
 * day's clock, and lets the reader narrow the desk spread to a single part of the day.
 */
export function DaylightRibbon({
  marks,
  period,
  filter,
  onSelectPeriod,
}: {
  readonly marks: readonly DayMark[];
  readonly period: Period | null;
  readonly filter: Filter;
  readonly onSelectPeriod: (next: Period | null) => void;
}) {
  const counts = new Map<Period, number>(PERIODS.map((p) => [p, 0]));
  for (const mark of marks) {
    counts.set(mark.period, (counts.get(mark.period) ?? 0) + 1);
  }

  return (
    <div
      role="region"
      aria-label={text.ribbon.label}
      className="mt-7 rounded-sketch-soft border-pen border-pencil/80 bg-sheet/85 px-3.5 pt-3 pb-2.5"
    >
      <div className="grid grid-cols-4 gap-1 desk:gap-1.5">
        {PERIODS.map((slot) => {
          const count = counts.get(slot) ?? 0;
          const active = period === slot;
          const label = text.periods[slot];
          return (
            <button
              key={slot}
              type="button"
              disabled={count === 0 && !active}
              aria-pressed={active}
              aria-label={text.ribbon.periodLabel(label, count)}
              onClick={() => onSelectPeriod(active ? null : slot)}
              className={`flex min-h-8 items-center justify-center gap-1 rounded-sketch-soft px-1 py-1 text-xs whitespace-nowrap transition-colors motion-reduce:transition-none desk:gap-1.5 desk:px-2 desk:text-[13.5px] ${
                active
                  ? "cursor-pointer bg-forest-wash font-medium text-forest ring-1 ring-forest-mist"
                  : count > 0
                    ? "cursor-pointer text-ink-soft hover:bg-paper/90 hover:text-ink"
                    : "cursor-default text-ink-muted/50"
              }`}
            >
              <PeriodIcon period={slot} />
              <span>{label}</span>
              {count > 0 && (
                <span className={`text-[11px] tabular-nums desk:text-xs ${active ? "text-forest" : "text-ink-muted"}`}>
                  {count}
                </span>
              )}
            </button>
          );
        })}
      </div>

      {/* The wavy pencil horizon with quarter-day ticks and every event's dot projected by its local clock time. */}
      <div className="relative mt-2.5 h-7 select-none">
        <svg
          aria-hidden="true"
          className="pointer-events-none absolute inset-x-0 top-1/2 h-2 w-full -translate-y-1/2"
          viewBox="0 0 400 8"
          preserveAspectRatio="none"
        >
          <path
            className="stroke-pencil-soft"
            d="M2 4c32-1.6 64 1.6 98 0s68-1.5 100 0 66 1.5 100 0 66-1.4 98 0"
            fill="none"
            strokeWidth={1.4}
            vectorEffect="non-scaling-stroke"
          />
        </svg>
        {[25, 50, 75].map((pct) => (
          <span
            key={pct}
            aria-hidden="true"
            style={{ left: `${pct}%` }}
            className="pointer-events-none absolute top-1.5 bottom-1.5 w-px bg-pencil-soft/70"
          />
        ))}
        {marks.map((mark) => {
          const matchesPeriod = period === null || mark.period === period;
          const matchesFilter = filter === "all" || mark.kind === filter;
          const highlighted = matchesPeriod && matchesFilter;
          const look =
            mark.kind === "note"
              ? "top-1/2 z-20 size-2.5 -translate-x-1/2 -translate-y-1/2 rounded-full bg-forest ring-2 ring-sheet"
              : mark.kind === "ask"
                ? "top-1/2 z-30 size-2.5 -translate-x-1/2 -translate-y-1/2 rotate-45 rounded-[2px] bg-amber ring-2 ring-sheet"
                : "top-1/2 z-10 size-2 -translate-x-1/2 -translate-y-1/2 rounded-full bg-pencil/80 ring-2 ring-sheet";
          return (
            <span
              key={mark.id}
              title={`${text.clock(mark.at)} · ${mark.label}`}
              style={{ left: `${mark.position}%` }}
              className={`absolute transition-opacity motion-reduce:transition-none ${look} ${
                highlighted ? "opacity-100" : "opacity-20"
              }`}
            />
          );
        })}
      </div>

      {/* Hour labels span the full track width so 06:00, 12:00 and 18:00 sit directly under the quarter-day ticks. */}
      <div className="relative mt-0.5 h-4 text-[11px] text-ink-muted/75 tabular-nums select-none">
        {HOURS.map((hour, index) => {
          const pos = index === 0 ? "left-0" : index === HOURS.length - 1 ? "right-0" : "-translate-x-1/2";
          const style = index > 0 && index < HOURS.length - 1 ? { left: `${index * 25}%` } : undefined;
          return (
            <span key={hour} style={style} className={`absolute top-0 ${pos}`}>
              {hour}
            </span>
          );
        })}
      </div>

      <div className="mt-2 flex items-center justify-between gap-3 border-t border-pencil-soft/45 pt-2 text-xs text-ink-muted">
        <div className="flex items-center gap-3.5">
          <span className="flex items-center gap-1.5">
            <span aria-hidden="true" className="size-1.5 rounded-full bg-pencil/85" />
            {text.ribbon.legend.chat}
          </span>
          <span className="flex items-center gap-1.5">
            <span aria-hidden="true" className="size-2 rounded-full bg-forest" />
            {text.ribbon.legend.note}
          </span>
          <span className="flex items-center gap-1.5">
            <span aria-hidden="true" className="size-1.5 rotate-45 rounded-[1px] bg-amber" />
            {text.ribbon.legend.ask}
          </span>
        </div>
        {period !== null && (
          <TextButton onClick={() => onSelectPeriod(null)} className="text-xs">
            {text.ribbon.allDay}
          </TextButton>
        )}
      </div>
    </div>
  );
}
