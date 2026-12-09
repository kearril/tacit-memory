import type { UseQueryResult } from "@tanstack/react-query";
import { motion } from "motion/react";
import { Fragment, type ReactNode, useState } from "react";
import { Segmented } from "../../components/controls";
import { ErrorDoodle, RefreshDoodle, TeacupDoodle, WarningDoodle } from "../../components/doodles";
import { EmptyState, IconButton, PaperCard, SketchButton } from "../../components/pen";
import { Tip } from "../../components/popover";
import { copy } from "../../copy";
import { dayOf, shiftKey } from "../../lib/today";
import type { LogEntry, Warnings } from "./queries";

const text = copy.settings.logs;

type LogFilter = "all" | "error";

// Matches standalone Unix/Windows absolute or home-relative file paths (not URLs or mid-word slashes).
const PATH_IN_LOG = /((?<=^|[\s("'`=])(?:~\/|\/[A-Za-z0-9._-]+\/|[A-Za-z]:\\)[^\s,;:)"']*[^\s,;:)"'.])/g;

function formatLogMessage(message: string): ReactNode {
  const parts = message.split(PATH_IN_LOG);
  if (parts.length === 1) {
    return message;
  }
  return parts.map((part, i) =>
    i % 2 === 1 ? (
      <code key={i} className="rounded-[4px] bg-paper px-1 font-mono text-[13px] text-ink-muted">
        {part}
      </code>
    ) : (
      <Fragment key={i}>{part}</Fragment>
    ),
  );
}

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
      <span className="min-w-0 text-[15px] leading-relaxed [overflow-wrap:anywhere] whitespace-pre-wrap text-ink-soft">
        {formatLogMessage(entry.message)}
      </span>
    </motion.li>
  );
}

/** The service's warnings and errors of the last days, newest first; read when the page opens and when asked. */
export function LogsTab({ warnings }: { readonly warnings: UseQueryResult<Warnings> }) {
  const [filter, setFilter] = useState<LogFilter>("all");
  const allDays = warnings.data?.days ?? [];
  const shownDays =
    filter === "all"
      ? allDays
      : allDays
          .map((day) => ({ ...day, entries: day.entries.filter((entry) => entry.level === "error") }))
          .filter((day) => day.entries.length > 0);

  return (
    <div className="pen-enter mt-10">
      <div className="mb-6 flex flex-wrap items-center gap-3">
        <p className="m-0 text-[15px] text-ink-soft">{text.lead}</p>
        <div className="ml-auto flex items-center gap-3">
          {!warnings.isError && allDays.length > 0 && (
            <Segmented
              label={text.filterLabel}
              value={filter}
              options={[
                { value: "all" as const, label: text.filters.all },
                { value: "error" as const, label: text.filters.error },
              ]}
              onChange={setFilter}
            />
          )}
          <IconButton
            size="lg"
            label={text.refresh}
            disabled={warnings.isFetching}
            onClick={() => void warnings.refetch()}
            ink="forest"
            className="disabled:opacity-100"
          >
            <RefreshDoodle className={warnings.isFetching ? "pen-spin" : ""} />
          </IconButton>
        </div>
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
      ) : allDays.length === 0 ? (
        <EmptyState picture={<TeacupDoodle />} message={text.quiet} />
      ) : shownDays.length === 0 ? (
        <EmptyState picture={<TeacupDoodle />} message={text.noErrors} />
      ) : (
        <div className="flex flex-col gap-8">
          {shownDays.map((day) => (
            <section key={day.date} aria-label={dayTitle(day.date, warnings.data.today)}>
              <h2 className="m-0 mb-3 text-[15px] font-medium text-ink-soft">
                {dayTitle(day.date, warnings.data.today)}
              </h2>
              <PaperCard fasten="clip" lined className="py-1.5! pl-9!">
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
