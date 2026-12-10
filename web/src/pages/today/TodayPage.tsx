import { useEffect, useMemo, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { useLatestRelease, useStatus } from "../../api/queries";
import { useDocumentTitle } from "../../app/use-document-title";
import { MoonDoodle, SunDoodle, TeacupDoodle } from "../../components/doodles";
import { EmptyState, Encircle, SketchButton, TextButton } from "../../components/pen";
import { copy } from "../../copy";
import { isDaytime } from "../../lib/daytime";
import { emitInkDrop, patinaForDaysAgo, type ScreenPoint, setPaperAge, setPaperDayPeriod } from "../../lib/paper-world";
import { paths } from "../../lib/routes";
import {
  type ActivityDay,
  buildChapters,
  candidateKey,
  dateKey,
  dateOf,
  type DayCandidate,
  dayMarks,
  daysBetween,
  type Filter,
  headingKind,
  type Period,
  periodOf,
  relativeAge,
  summarize,
} from "../../lib/today";
import { NotFound } from "../NotFound";
import { ActiveCard, ClientsCard, StatusCard, StatusLine } from "./Cards";
import { ChapterStream } from "./ChapterStream";
import { DaylightRibbon } from "./DaylightRibbon";
import { History } from "./History";
import { isMovedList, useActiveWorkstreams, useDay, useHistory, useReview, type Verdict } from "./queries";
import { type Decided, StickyBoard } from "./StickyBoard";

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
          // Keyed by the day, so a filter or a decision on one day does not carry over to another, and each day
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
  const [decided, setDecided] = useState<ReadonlyMap<string, Decided>>(new Map());
  const [pinnedOrder, setPinnedOrder] = useState<readonly string[] | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const review = useReview(day.date);

  // On today, unresolved rules from earlier days join the sticky board so the inbox can be cleared in one place.
  const liveCandidates = useMemo(
    () => (isToday ? [...day.candidates, ...day.earlierCandidates] : day.candidates),
    [day.candidates, day.earlierCandidates, isToday],
  );
  // Once a review starts, keep every note in its original slot so neighboring cards never swap places or tilt.
  const boardCandidates = useMemo(() => {
    if (pinnedOrder === null) {
      return liveCandidates;
    }
    const byKey = new Map<string, DayCandidate>();
    for (const candidate of liveCandidates) {
      byKey.set(candidateKey(candidate), candidate);
    }
    for (const [key, item] of decided) {
      if (!byKey.has(key)) {
        byKey.set(key, item.candidate);
      }
    }
    const ordered: DayCandidate[] = [];
    for (const key of pinnedOrder) {
      const candidate = byKey.get(key);
      if (candidate) {
        ordered.push(candidate);
        byKey.delete(key);
      }
    }
    return [...ordered, ...byKey.values()];
  }, [liveCandidates, decided, pinnedOrder]);

  const waiting = boardCandidates.filter((candidate) => !decided.has(candidateKey(candidate))).length;
  const summary = summarize(day, waiting);
  const kind = headingKind(summary.sessions, summary.writes, boardCandidates.length);

  // Today's own candidates (for the 24-hour horizon) exclude earlier carryover rules.
  const todayCandidates = useMemo(() => {
    const live = day.candidates.filter((candidate) => !decided.has(candidateKey(candidate)));
    const decidedToday = [...decided.values()]
      .map((item) => item.candidate)
      .filter((candidate) => relativeAge(candidate.added, day.date).kind === "today");
    return [...live, ...decidedToday];
  }, [day.candidates, day.date, decided]);

  const marks = useMemo(() => dayMarks(day, todayCandidates), [day, todayCandidates]);
  const chapters = useMemo(() => buildChapters(day, { filter, period }), [day, filter, period]);

  const visibleBoard = useMemo(() => {
    if (filter === "note") {
      return [];
    }
    if (period === null) {
      return boardCandidates;
    }
    return boardCandidates.filter(
      (candidate) =>
        relativeAge(candidate.added, day.date).kind === "today" && periodOf(new Date(candidate.added)) === period,
    );
  }, [boardCandidates, day.date, filter, period]);

  useEffect(() => {
    setPaperDayPeriod(period);
    return () => setPaperDayPeriod(null);
  }, [period]);

  function onReview(candidate: DayCandidate, verdict: Verdict, point: ScreenPoint | null = null) {
    setNotice(null);
    const snapshot = boardCandidates.map(candidateKey);
    review.mutate(
      { candidate, verdict },
      {
        onSuccess: () => {
          emitInkDrop(verdict === "keep" ? "forest" : "erase", point);
          setPinnedOrder((before) => before ?? snapshot);
          setDecided((before) => new Map(before).set(candidateKey(candidate), { candidate, verdict }));
        },
        onError: (error) => setNotice(isMovedList(error) ? text.ask.moved : text.ask.failed(error.message)),
      },
    );
  }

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
      : kind === "writes"
        ? isToday
          ? text.headingWrites(summary.writes)
          : text.pastHeadingWrites(summary.writes)
        : summary.waiting > 0
          ? text.headingWaiting(summary.waiting)
          : text.headingAllReviewed;

  const pick = (next: Filter) => {
    const target = filter === next ? "all" : next;
    setFilter(target);
    if (target === "ask") {
      setPeriod(null);
    }
  };
  const clearFilters = () => {
    setFilter("all");
    setPeriod(null);
  };
  const isFiltered = filter !== "all" || period !== null;
  const nothingShown = visibleBoard.length === 0 && chapters.length === 0;

  return (
    <>
      <h1 id="day-heading" className="m-0 font-serif text-4xl leading-tight font-semibold desk:text-[50px]">
        {heading}
      </h1>
      {kind !== "waiting" && (
        <p className="mt-4.5 mb-0 text-lg leading-loose text-ink-soft">
          {summary.writes > 0 ? (
            <>
              {text.summary.wrote}
              <Pick on={filter === "note"} tone="forest" onClick={() => pick("note")}>
                {text.summary.things(summary.writes)}
              </Pick>
              {text.summary.period}
            </>
          ) : (
            text.summary.nothingWritten
          )}
          {summary.workstreams.length > 0 && text.summary.moved(summary.workstreams.join(text.summary.join))}
          {summary.waiting > 0 ? (
            <>
              {text.summary.waitingLead}
              <Pick on={filter === "ask"} tone="amber" onClick={() => pick("ask")}>
                {text.summary.rules(summary.waiting)}
              </Pick>
              {text.summary.waitingTail}
            </>
          ) : (
            boardCandidates.length > 0 && text.summary.allReviewed
          )}
          {isFiltered && (
            <TextButton onClick={clearFilters} className="ml-2.5 text-[15px]">
              {text.summary.showAll}
            </TextButton>
          )}
        </p>
      )}
      {notice && (
        <p
          role="alert"
          className="pen-enter mt-4 mb-0 rounded-sketch border-pen border-amber-line bg-amber-wash px-4 py-2.5 text-amber-ink"
        >
          {notice}
        </p>
      )}
      {marks.length > 0 && <DaylightRibbon marks={marks} period={period} filter={filter} onSelectPeriod={setPeriod} />}
      {isToday && !isFiltered && (
        <p className="mt-5 mb-0 flex items-center gap-3 text-ink-soft">
          {night ? <MoonDoodle size={30} /> : <SunDoodle size={30} />}
          <span className="font-hand text-[24px] leading-none">{night ? text.endOfDay : text.dayGoesOn}</span>
        </p>
      )}
      <StickyBoard
        candidates={visibleBoard}
        referenceDate={day.date}
        decided={decided}
        busy={review.isPending}
        onReview={onReview}
      />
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
  tone,
  onClick,
  children,
}: {
  readonly on: boolean;
  readonly tone: "forest" | "amber";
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
      {on && <Encircle tone={tone} />}
    </button>
  );
}
