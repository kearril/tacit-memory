import { type CSSProperties, useState } from "react";
import { Link, useSearchParams } from "react-router";
import { ClientIcon } from "../../components/client-icons";
import { Segmented } from "../../components/controls";
import { ChevronDoodle, TeacupDoodle } from "../../components/doodles";
import { Chip, EmptyState, Unfold } from "../../components/pen";
import { copy } from "../../copy";
import { clientName } from "../../lib/client-name";
import { rawPath } from "../../lib/routes";
import { dateKey } from "../../lib/today";
import { Loaded } from "./layout";
import { type RawItem, useRawSessions } from "./queries";

const text = copy.memory.raw;

interface Session extends RawItem {
  /** When it was last active, in local time; a transcript without a timestamp counts from the first of its folder's month. */
  readonly at: Date;
}

interface Month {
  /** YYYY-MM, in local time. */
  readonly key: string;
  readonly year: number;
  readonly month: number;
  readonly sessions: readonly Session[];
}

const valid = (date: Date) => !Number.isNaN(date.getTime());

function sessionsOf(items: readonly RawItem[]): Session[] {
  return items.map((item) => {
    // Without a time of its own, a session goes under its month folder; failing that, the epoch, since an invalid date
    // cannot be shown at all.
    const active = new Date(item.ended ?? item.started ?? NaN);
    const folder = new Date(`${item.id.split("/")[2] ?? ""}-01T00:00:00`);
    return { ...item, at: valid(active) ? active : valid(folder) ? folder : new Date(0) };
  });
}

/** Months newest first, each with its sessions newest first. */
function monthsOf(sessions: readonly Session[]): Month[] {
  const months = new Map<string, Session[]>();
  for (const session of sessions) {
    const key = dateKey(session.at).slice(0, 7);
    months.set(key, [...(months.get(key) ?? []), session]);
  }
  return [...months]
    .sort((a, b) => b[0].localeCompare(a[0]))
    .map(([key, list]) => ({
      key,
      year: Number(key.slice(0, 4)),
      month: Number(key.slice(5, 7)),
      sessions: list.sort((a, b) => b.at.getTime() - a.at.getTime()),
    }));
}

/** How many of each value, most first. */
function tally(values: readonly string[]): [string, number][] {
  const counts = new Map<string, number>();
  for (const value of values) {
    counts.set(value, (counts.get(value) ?? 0) + 1);
  }
  return [...counts].sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]));
}

/** A strip of pencil strokes, one per day of the month, as tall as that day was busy. */
function DayStrip({ month }: { readonly month: Month }) {
  const days = new Date(month.year, month.month, 0).getDate();
  const counts = new Array<number>(days).fill(0);
  for (const session of month.sessions) {
    counts[session.at.getDate() - 1] = (counts[session.at.getDate() - 1] ?? 0) + 1;
  }
  const most = Math.max(1, ...counts);
  return (
    <svg aria-hidden="true" viewBox={`0 0 ${days * 6} 40`} preserveAspectRatio="none" className="block h-10 w-full">
      <path
        className="stroke-pencil-soft"
        d={`M0 39.2C${days * 2} 38.6 ${days * 4} 39.6 ${days * 6} 38.8`}
        strokeWidth={1}
        vectorEffect="non-scaling-stroke"
        fill="none"
      />
      {counts.map((count, i) => {
        if (count === 0) {
          return null;
        }
        const height = 6 + (count / most) * 30;
        const x = i * 6 + 3;
        // Each stroke leans a little its own way, as a hand would draw it.
        const lean = ((i * 7) % 5) / 5 - 0.4;
        return (
          <path
            key={i}
            className={`pen-grow ${count === most ? "stroke-forest" : "stroke-forest-mist"}`}
            d={`M${x} 38.6L${x + lean} ${38.6 - height}`}
            strokeWidth={3.4}
            strokeLinecap="round"
            vectorEffect="non-scaling-stroke"
            style={{ "--grow-delay": `${i * 12}ms` } as CSSProperties}
          />
        );
      })}
    </svg>
  );
}

function MonthDays({ month }: { readonly month: Month }) {
  const days = new Map<string, Session[]>();
  for (const session of month.sessions) {
    const key = dateKey(session.at);
    days.set(key, [...(days.get(key) ?? []), session]);
  }
  return (
    <div className="flex flex-col gap-6 pt-2 pb-6 desk:pl-28">
      {[...days].map(([key, sessions]) => (
        <section key={key}>
          <h4 className="m-0 mb-2 flex items-baseline gap-2 font-serif text-[15px] font-semibold text-ink">
            {text.day(sessions[0]?.at ?? new Date())}
            <span className="font-sans text-[13px] font-normal text-ink-muted">{text.sessions(sessions.length)}</span>
          </h4>
          <ul className="m-0 flex list-none flex-col p-0">
            {sessions.map((session) => (
              <li key={session.id}>
                <Link
                  to={rawPath(session.id)}
                  state={1}
                  className="group flex items-baseline gap-x-3.5 rounded-sketch-soft px-2 py-1.5 text-[15px] text-ink no-underline transition-[background-color,transform] duration-150 hover:bg-sheet active:scale-[0.995] motion-reduce:transition-none motion-reduce:active:scale-100"
                >
                  <span className="w-11 flex-none text-sm text-ink-muted tabular-nums">{text.clock(session.at)}</span>
                  <span
                    className="flex w-6 flex-none translate-y-0.5 justify-center text-ink-soft"
                    title={clientName(session.client)}
                  >
                    <ClientIcon
                      client={session.client}
                      tone="mono"
                      size={14}
                      fallback={<span className="text-xs">·</span>}
                    />
                    <span className="sr-only">{clientName(session.client)}</span>
                  </span>
                  <span className="min-w-0 flex-1 truncate decoration-pencil group-hover:underline">
                    {session.title ?? text.untitled}
                  </span>
                  <span className="hidden flex-none text-[13px] text-ink-muted desk:inline">{session.machine}</span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  );
}

function MonthRow({
  month,
  open,
  onToggle,
}: {
  readonly month: Month;
  readonly open: boolean;
  readonly onToggle: () => void;
}) {
  const clients = tally(month.sessions.map((session) => session.client));
  const machines = tally(month.sessions.map((session) => session.machine));
  const label = text.month(month.year, month.month);
  return (
    <li className="border-b border-dashed border-pencil-soft">
      <h3 className="m-0">
        <button
          type="button"
          aria-expanded={open}
          onClick={onToggle}
          className={`pen-month grid w-full cursor-pointer grid-cols-[4.5rem_minmax(0,1fr)_auto] items-center gap-x-5 gap-y-2 rounded-sketch-soft border-0 bg-transparent px-2 py-4 text-left transition-[background-color,transform] duration-150 hover:bg-sheet/70 active:scale-[0.995] motion-reduce:transition-none motion-reduce:active:scale-100 desk:grid-cols-[6rem_minmax(0,1fr)_14rem_auto] ${open ? "bg-sheet/70" : ""}`}
        >
          <span className="font-serif text-[28px] leading-none font-semibold text-ink tabular-nums">
            <span className="sr-only">{label}</span>
            <span aria-hidden="true">{text.monthShort(month.month)}</span>
          </span>
          <span className="min-w-0">
            <DayStrip month={month} />
          </span>
          <span className="col-span-3 col-start-1 row-start-2 flex flex-wrap items-center gap-x-3.5 gap-y-1 text-[13px] text-ink-soft desk:col-span-1 desk:col-start-3 desk:row-start-1">
            <span className="font-serif text-lg font-semibold text-ink tabular-nums">
              {text.sessions(month.sessions.length)}
            </span>
            {clients.map(([client, count]) => (
              <span key={client} className="flex items-center gap-1" title={clientName(client)}>
                <ClientIcon client={client} tone="mono" size={13} fallback={<span>{clientName(client)}</span>} />
                <span className="sr-only">{clientName(client)}</span>
                {count}
              </span>
            ))}
            {machines.length > 1 &&
              machines.map(([machine, count]) => (
                <span key={machine} className="text-ink-muted">
                  {machine} {count}
                </span>
              ))}
          </span>
          <ChevronDoodle
            className={`col-start-3 row-start-1 text-ink-muted transition-transform duration-200 motion-reduce:transition-none desk:col-start-4 ${open ? "rotate-180" : ""}`}
          />
        </button>
      </h3>
      <Unfold open={open}>{open && <MonthDays month={month} />}</Unfold>
    </li>
  );
}

const ALL = "";

/** Every conversation kept, month by month, newest first; a month opens to its days and their sessions. */
export function RawView() {
  const raw = useRawSessions();
  const [params, setParams] = useSearchParams();
  const [machine, setMachine] = useState(ALL);
  const [client, setClient] = useState(ALL);
  const monthParam = params.get("month");
  // The open month is kept in the address, so coming back from a conversation finds it still open.
  // Without an explicit query param, the newest month opens by default; collapsing sets month=none.
  const toggle = (key: string, isOpen: boolean) =>
    setParams(
      (now) => {
        const next = new URLSearchParams(now);
        if (isOpen) {
          next.set("month", "none");
        } else {
          next.set("month", key);
        }
        return next;
      },
      { replace: true, preventScrollReset: true },
    );
  return (
    <Loaded query={raw}>
      {(reply) => {
        if (reply.sessions.length === 0) {
          return <EmptyState picture={<TeacupDoodle />} message={text.empty} />;
        }
        const all = sessionsOf(reply.sessions);
        const machines = tally(all.map((session) => session.machine)).map(([name]) => name);
        const clients = tally(all.map((session) => session.client)).map(([name]) => name);
        const shown = all.filter(
          (session) =>
            (machine === ALL || session.machine === machine) && (client === ALL || session.client === client),
        );
        const months = monthsOf(shown);
        const openMonth = monthParam === "none" ? null : (monthParam ?? months[0]?.key ?? null);
        let year: number | null = null;
        return (
          <div className="mx-auto mt-8 max-w-5xl">
            <p className="m-0 text-[15px] text-ink-soft">{text.lead(reply.sessions.length)}</p>
            <div className="mt-5 flex flex-wrap items-center gap-x-6 gap-y-3">
              {machines.length > 1 && (
                <Segmented
                  label={text.machineFilter}
                  value={machine}
                  options={[
                    { value: ALL, label: text.allMachines },
                    ...machines.map((name) => ({ value: name, label: name })),
                  ]}
                  onChange={setMachine}
                />
              )}
              {clients.length > 1 && (
                <div role="group" aria-label={text.clientFilter} className="flex flex-wrap items-center gap-1.5">
                  <Chip picked={client === ALL} onClick={() => setClient(ALL)}>
                    {text.allClients}
                  </Chip>
                  {clients.map((name) => (
                    <Chip key={name} picked={client === name} onClick={() => setClient(client === name ? ALL : name)}>
                      <span className="flex items-center gap-1.5">
                        <ClientIcon client={name} tone="mono" size={13} />
                        {clientName(name)}
                      </span>
                    </Chip>
                  ))}
                </div>
              )}
            </div>
            {months.length === 0 ? (
              <p className="mt-8 font-hand text-2xl text-ink-soft">{text.noMatch}</p>
            ) : (
              <ol className="mt-6 mb-0 list-none p-0">
                {months.map((month) => {
                  const newYear = month.year !== year;
                  year = month.year;
                  return [
                    newYear && (
                      <li
                        key={`y${month.year}`}
                        aria-hidden="true"
                        className="mt-6 mb-1 px-2 font-hand text-2xl text-ink-muted first:mt-0"
                      >
                        {month.year}
                      </li>
                    ),
                    <MonthRow
                      key={month.key}
                      month={month}
                      open={openMonth === month.key}
                      onToggle={() => toggle(month.key, openMonth === month.key)}
                    />,
                  ];
                })}
              </ol>
            )}
          </div>
        );
      }}
    </Loaded>
  );
}
