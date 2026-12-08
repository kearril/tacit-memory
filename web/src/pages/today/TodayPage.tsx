import { useEffect, useMemo, useState } from "react";
import { Link, useParams } from "react-router";
import { useDocumentTitle } from "../../app/use-document-title";
import { MoonDoodle, SunDoodle, TeacupDoodle } from "../../components/doodles";
import { EmptyState, Encircle, SketchButton } from "../../components/pen";
import { copy } from "../../copy";
import { isDaytime } from "../../lib/daytime";
import { paths } from "../../lib/routes";
import {
  type ActivityDay,
  candidateKey,
  dateKey,
  dateOf,
  type DayCandidate,
  type Filter,
  summarize,
  timeline,
} from "../../lib/today";
import { NotFound } from "../NotFound";
import { ActiveCard, ClientsCard, StatusCard, StatusLine } from "./Cards";
import { History } from "./History";
import { useLatestRelease, useStatus } from "../../api/queries";
import { isMovedList, useActiveWorkstreams, useDay, useHistory, useReview, useWaiting, type Verdict } from "./queries";
import { type Decided, Timeline } from "./Timeline";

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
  const day = useDay(date);
  const history = useHistory(today);
  const status = useStatus();
  const active = useActiveWorkstreams();
  const release = useLatestRelease();
  const waiting = useWaiting();

  const counts = useMemo(
    () => new Map((history.data?.days ?? []).map((item) => [item.date, item.sessions] as const)),
    [history.data],
  );
  const latest = release.data?.latestVersion ?? null;
  // Today also recalls the rules added on earlier days that still wait: they would otherwise sit unseen on their day.
  const earlier =
    isToday && waiting.data && day.data ? Math.max(0, waiting.data.candidates.length - day.data.candidates.length) : 0;

  return (
    <div className="flex flex-col gap-8 desk:flex-row desk:flex-wrap desk:items-start desk:gap-12 desk:pt-8">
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
            <DayStory day={day.data} isToday={isToday} earlier={earlier} night={!isDaytime(now)} />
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
  earlier,
  night,
}: {
  readonly day: ActivityDay;
  readonly isToday: boolean;
  /** Rules added on earlier days that still wait; counted on today only. */
  readonly earlier: number;
  readonly night: boolean;
}) {
  const [filter, setFilter] = useState<Filter>("all");
  const [decided, setDecided] = useState<ReadonlyMap<string, Decided>>(new Map());
  const [notice, setNotice] = useState<string | null>(null);
  const review = useReview(day.date);

  // What the service still lists, plus what was decided here: those stay, ticked or struck through.
  const candidates = useMemo(() => {
    const waiting = day.candidates.filter((candidate) => !decided.has(candidateKey(candidate)));
    return [...waiting, ...[...decided.values()].map((item) => item.candidate)];
  }, [day.candidates, decided]);
  const waiting = candidates.filter((candidate) => !decided.has(candidateKey(candidate))).length;
  const summary = summarize(day, waiting);
  const entries = timeline(day, candidates, filter);

  function onReview(candidate: DayCandidate, verdict: Verdict) {
    setNotice(null);
    review.mutate(
      { candidate, verdict },
      {
        onSuccess: () => setDecided((before) => new Map(before).set(candidateKey(candidate), { candidate, verdict })),
        onError: (error) => setNotice(isMovedList(error) ? text.ask.moved : text.ask.failed(error.message)),
      },
    );
  }

  if (day.sessions.length === 0 && day.writes.length === 0 && candidates.length === 0) {
    return (
      <>
        <h1 id="day-heading" className="m-0 font-serif text-4xl leading-tight font-semibold desk:text-[50px]">
          {isToday ? text.quietTodayHeading : text.quietHeading}
        </h1>
        {earlier > 0 && <p className="mt-4.5 mb-0 text-lg text-ink-soft">{text.summary.earlier(earlier)}</p>}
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

  const pick = (next: Filter) => setFilter(filter === next ? "all" : next);
  return (
    <>
      <h1 id="day-heading" className="m-0 font-serif text-4xl leading-tight font-semibold desk:text-[50px]">
        {isToday ? text.heading(summary.sessions) : text.pastHeading(summary.sessions)}
      </h1>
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
          candidates.length > 0 && text.summary.allReviewed
        )}
        {earlier > 0 && text.summary.earlier(earlier)}
        {filter !== "all" && (
          <button
            type="button"
            onClick={() => setFilter("all")}
            className="ml-2.5 cursor-pointer border-0 border-b-[1.5px] border-dashed border-forest-mist bg-transparent p-0 text-[15px] text-forest"
          >
            {text.summary.showAll}
          </button>
        )}
      </p>
      {notice && (
        <p
          role="alert"
          className="pen-enter mt-4 mb-0 rounded-sketch border-pen border-amber-line bg-amber-wash px-4 py-2.5 text-amber-ink"
        >
          {notice}
        </p>
      )}
      <div className="mt-12">
        <Timeline entries={entries} decided={decided} busy={review.isPending} onReview={onReview} />
        {isToday && filter === "all" && (
          <p className="m-0 flex items-center gap-3.5 pl-16 text-ink-soft">
            {night ? <MoonDoodle size={36} /> : <SunDoodle size={36} />}
            <span className="font-hand text-[26px]">{night ? text.endOfDay : text.dayGoesOn}</span>
          </p>
        )}
      </div>
    </>
  );
}

/** A number in the summary that filters the timeline; picked, a hand-drawn loop goes round it. */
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
