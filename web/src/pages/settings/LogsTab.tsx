import type { UseQueryResult } from "@tanstack/react-query";
import { motion } from "motion/react";
import { ErrorDoodle, RefreshDoodle, TeacupDoodle, WarningDoodle } from "../../components/doodles";
import { EmptyState, PaperCard, SketchButton } from "../../components/pen";
import { Tip } from "../../components/popover";
import { copy } from "../../copy";
import { dayOf, shiftKey } from "../../lib/today";
import type { LogEntry, Warnings } from "./queries";

const text = copy.settings.logs;

function dayTitle(date: string, today: string): string {
  if (date === today) {
    return text.today;
  }
  if (date === shiftKey(today, -1)) {
    return text.yesterday;
  }
  return text.day(dayOf(date));
}

function Entry({ entry, index }: { readonly entry: LogEntry; readonly index: number }) {
  return (
    <motion.li
      initial={{ opacity: 0, y: 6 }}
      animate={{ opacity: 1, y: 0 }}
      transition={{ delay: Math.min(index, 8) * 0.03 }}
      className="flex items-start gap-3.5 border-b border-dashed border-dot py-3.5 last:border-b-0"
    >
      <Tip text={text.levels[entry.level]} className="mt-0.5">
        {entry.level === "error" ? <ErrorDoodle /> : <WarningDoodle />}
      </Tip>
      <span className="w-11 flex-none pt-0.5 text-sm text-ink-muted tabular-nums">
        {entry.time ? text.clock(new Date(entry.time)) : ""}
      </span>
      <span className="min-w-0 text-[15px] leading-relaxed [overflow-wrap:anywhere] whitespace-pre-wrap">
        {entry.message}
      </span>
    </motion.li>
  );
}

/** The service's warnings and errors of the last days, newest first; read when the page opens and when asked. */
export function LogsTab({ warnings }: { readonly warnings: UseQueryResult<Warnings> }) {
  return (
    <div className="pen-enter mt-10">
      <div className="mb-6 flex items-center gap-3">
        <p className="m-0 text-[15px] text-ink-soft">{text.lead}</p>
        <button
          type="button"
          aria-label={text.refresh}
          disabled={warnings.isFetching}
          onClick={() => void warnings.refetch()}
          className="ml-auto grid size-9 cursor-pointer place-items-center rounded-full text-forest hover:bg-forest-wash disabled:cursor-default"
        >
          <RefreshDoodle className={warnings.isFetching ? "pen-spin" : ""} />
        </button>
      </div>
      {warnings.isPending ? (
        <p className="text-ink-muted">{text.loading}</p>
      ) : warnings.isError ? (
        <div className="flex flex-wrap items-center gap-4">
          <p className="m-0 [overflow-wrap:anywhere] text-amber-ink">{text.loadFailed(warnings.error.message)}</p>
          <SketchButton variant="secondary" onClick={() => void warnings.refetch()}>
            {copy.settings.retry}
          </SketchButton>
        </div>
      ) : warnings.data.days.length === 0 ? (
        <EmptyState picture={<TeacupDoodle />} message={text.quiet} />
      ) : (
        <div className="flex flex-col gap-8">
          {warnings.data.days.map((day) => (
            <section key={day.date} aria-label={dayTitle(day.date, warnings.data.today)}>
              <h2 className="m-0 mb-3 text-[15px] font-medium text-ink-soft">
                {dayTitle(day.date, warnings.data.today)}
              </h2>
              <PaperCard className="py-1.5!">
                <ul className="m-0 list-none p-0">
                  {day.entries.map((entry, index) => (
                    <Entry key={`${entry.time ?? ""}-${index}`} entry={entry} index={index} />
                  ))}
                </ul>
              </PaperCard>
            </section>
          ))}
        </div>
      )}
    </div>
  );
}
