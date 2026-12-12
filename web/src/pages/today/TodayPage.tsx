import { useEffect, useMemo, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { useLatestRelease, useStatus } from "../../api/queries";
import { useDocumentTitle } from "../../app/use-document-title";
import { MoonDoodle, SunDoodle, TeacupDoodle } from "../../components/doodles";
import { EmptyState, Encircle, SketchButton, TextButton } from "../../components/pen";
import { copy } from "../../copy";
import { isDaytime } from "../../lib/daytime";
import { patinaForDaysAgo, setPaperAge, setPaperDayPeriod } from "../../lib/paper-world";
import { paths } from "../../lib/routes";
import {
  type ActivityDay,
  buildChapters,
  dateKey,
  dateOf,
  dayMarks,
  daysBetween,
  type Filter,
  headingKind,
  type Period,
  summarize,
} from "../../lib/today";
import { NotFound } from "../NotFound";
import { ActiveCard, ClientsCard, StatusCard, StatusLine } from "./Cards";
import { ChapterStream } from "./ChapterStream";
import { DaylightRibbon } from "./DaylightRibbon";
import { History } from "./History";
import { useActiveWorkstreams, useDay, useHistory } from "./queries";

const text = copy.today;

/** The home page: today, or another day picked from the history, at /ui/ and /ui/day/YYYY-MM-DD. */
export function TodayPage() {
  const { date } = useParams();
  const now = useNow();
  const today = dateKey(now);
  const selected = date ?? today;
  const at = dateOf(selected);
  if (at === null) {
    return <NotFound />;
  }
  // A page left open past midnight moves on to the new today, as `today` is read afresh each minute.
  return <Day date={selected} at={at} today={today} now={now} />;
}

/** The current time, moving on once a minute so "today" and "an hour ago" stay true on a page left open. */
function useNow(): Date {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const timer = setInterval(() => setNow(new Date()), 60_000);
    return () => clearInterval(timer);
  }, []);
  return now;
}

function Day({
  date,
  at,
  today,
  now,
}: {
  readonly date: string;
  readonly at: Date;
  readonly today: string;
  readonly now: Date;
}) {
  const isToday = date === today;
  useDocumentTitle(isToday ? text.title : text.dayTitle(at));
  const lastDateRef = useRef<string | null>(null);
  useEffect(() => {
    const daysAgo = Math.max(0, daysBetween(date, today));
    const switched = lastDateRef.current !== null && lastDateRef.current !== date;
    lastDateRef.current = date;
    setPaperAge(patinaForDaysAgo(daysAgo), switched && daysAgo > 0);
  }, [date, today]);
  useEffect(() => () => setPaperAge(0), []);
  const day = useDay(date);
  const history = useHistory(today);
  const status = useStatus();
  const active = useActiveWorkstreams();
  const release = useLatestRelease();

  const counts = useMemo(
    () => new Map((history.data?.days ?? []).map((item) => [item.date, item.sessions] as const)),
    [history.data],
  );
  const latest = release.data?.latestVersion ?? null;

  return (
    <div className="flex flex-col gap-8 desk:flex-row desk:flex-wrap desk:items-start desk:gap-12">
      <div className="min-w-0 desk:flex-[0_0_216px]">
        <History today={today} selected={date} counts={counts} />
      </div>
      <section aria-labelledby="day-heading" className="min-w-0 desk:max-w-190 desk:flex-[999_1_560px]">
        {status.data && (
          <div className="desk:hidden">
            <StatusLine status={status.data} latest={latest} />
          </div>
        )}
        <p className="m-0 mb-2.5 text-base text-ink-soft">{text.dateLine(at)}</p>
        {day.isPending ? (
          <p className="text-ink-muted">{text.loading}</p>
        ) : day.isError ? (
          <div role="alert" className="flex flex-col items-start gap-3">
            <p className="m-0 text-amber-ink">{text.loadFailed(day.error.message)}</p>
            <SketchButton variant="secondary" onClick={() => void day.refetch()}>
              {text.retry}
            </SketchButton>
          </div>
        ) : (
          // Keyed by the day, so a filter on one day does not carry over to another, and each day
          // arrives with its own small entrance; the frame around it stays, so the marks in it can slide.
          <div key={date} className="pen-enter">
            <DayStory day={day.data} isToday={isToday} night={!isDaytime(now)} />
          </div>
        )}
      </section>
      <aside className="flex min-w-0 flex-col gap-9 desk:flex-[0_0_280px] desk:pt-2.5">
        {status.data && (
          <div className="hidden desk:block">
            <StatusCard status={status.data} latest={latest} />
          </div>
        )}
        <ActiveCard workstreams={active.data?.workstreams ?? []} />
        <ClientsCard
          clients={status.data?.clients.map((client) => client.name) ?? []}
          latest={history.data?.clients ?? []}
          now={now}
        />
      </aside>
    </div>
  );
}

function DayStory({
  day,
  isToday,
  night,
}: {
  readonly day: ActivityDay;
  readonly isToday: boolean;
  readonly night: boolean;
}) {
  const [filter, setFilter] = useState<Filter>("all");
  const [period, setPeriod] = useState<Period | null>(null);

  const summary = summarize(day);
  const kind = headingKind(summary.sessions, summary.writes);
  const marks = useMemo(() => dayMarks(day), [day]);
  const chapters = useMemo(() => buildChapters(day, { filter, period }), [day, filter, period]);

  useEffect(() => {
    setPaperDayPeriod(period);
    return () => setPaperDayPeriod(null);
  }, [period]);

  if (kind === "quiet") {
    return (
      <>
        <h1 id="day-heading" className="m-0 font-serif text-4xl leading-tight font-semibold desk:text-[50px]">
          {isToday ? text.quietTodayHeading : text.quietHeading}
        </h1>
        <EmptyState
          picture={<TeacupDoodle />}
          message={text.quiet}
          action={
            isToday ? undefined : (
              <Link to={paths.today} className="text-forest">
                {text.backToToday}
              </Link>
            )
          }
        />
      </>
    );
  }

  const heading =
    kind === "sessions"
      ? isToday
        ? text.heading(summary.sessions)
        : text.pastHeading(summary.sessions)
      : isToday
        ? text.headingWrites(summary.writes)
        : text.pastHeadingWrites(summary.writes);

  const pick = (next: Filter) => {
    setFilter(filter === next ? "all" : next);
  };
  const clearFilters = () => {
    setFilter("all");
    setPeriod(null);
  };
  const isFiltered = filter !== "all" || period !== null;
  const nothingShown = chapters.length === 0;

  return (
    <>
      <h1 id="day-heading" className="m-0 font-serif text-4xl leading-tight font-semibold desk:text-[50px]">
        {heading}
      </h1>
      <p className="mt-4.5 mb-0 text-lg leading-loose text-ink-soft">
        {summary.writes > 0 ? (
          <>
            {text.summary.wrote}
            <Pick on={filter === "note"} onClick={() => pick("note")}>
              {text.summary.things(summary.writes)}
            </Pick>
            {summary.workstreams.length > 0 ? text.summary.comma : text.summary.fullStop}
          </>
        ) : (
          text.summary.nothingWritten
        )}
        {summary.workstreams.length > 0 && text.summary.moved(summary.workstreams.join(text.summary.join))}
        {isFiltered && (
          <TextButton onClick={clearFilters} className="ml-2.5 text-[15px]">
            {text.summary.showAll}
          </TextButton>
        )}
      </p>
      {marks.length > 0 && <DaylightRibbon marks={marks} period={period} filter={filter} onSelectPeriod={setPeriod} />}
      {isToday && !isFiltered && (
        <p className="mt-5 mb-0 flex items-center gap-3 text-ink-soft">
          {night ? <MoonDoodle size={30} /> : <SunDoodle size={30} />}
          <span className="font-hand text-[24px] leading-none">{night ? text.endOfDay : text.dayGoesOn}</span>
        </p>
      )}
      {chapters.length > 0 && <ChapterStream chapters={chapters} />}
      {nothingShown && isFiltered && (
        <p className="mt-8 flex items-center gap-3 text-base text-ink-muted">
          <span>{text.ribbon.filteredEmpty}</span>
          <TextButton onClick={clearFilters}>{text.summary.showAll}</TextButton>
        </p>
      )}
    </>
  );
}

/** A number in the summary that filters the spread; picked, a hand-drawn loop goes round it. */
function Pick({
  on,
  onClick,
  children,
}: {
  readonly on: boolean;
  readonly onClick: () => void;
  readonly children: string;
}) {
  return (
    <button
      type="button"
      aria-pressed={on}
      onClick={onClick}
      className="relative mx-1 min-h-6 cursor-pointer border-0 border-b-[1.5px] border-dashed border-forest-mist bg-transparent p-0 text-lg font-medium text-ink hover:border-solid"
    >
      {children}
      {on && <Encircle tone="forest" />}
    </button>
  );
}
