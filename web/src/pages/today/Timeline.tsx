import { AnimatePresence, motion } from "motion/react";
import { useState } from "react";
import { Link } from "react-router";
import { ClientIcon } from "../../components/client-icons";
import { BlobDoodle, BubblesDoodle, StarDoodle, StrikeDoodle, TickDoodle } from "../../components/doodles";
import { SketchButton, Tag, Unfold } from "../../components/pen";
import { copy } from "../../copy";
import { memoryPaths, pagePath, rawPath, workstreamPath } from "../../lib/routes";
import { candidateKey, type ChatGroup, type DayCandidate, type DayWrite, type Entry } from "../../lib/today";
import { clientName } from "../../lib/client-name";
import type { Verdict } from "./queries";

const text = copy.today;

// One spring for the entries and the pencil line, so the line reaches its new length as the entries settle.
const settle = { type: "spring", duration: 0.42, bounce: 0.22 } as const;

/** A candidate the person has just decided on; kept on the page after the list itself has moved on. */
export interface Decided {
  readonly candidate: DayCandidate;
  readonly verdict: Verdict;
}

export function Timeline({
  entries,
  decided,
  busy,
  onReview,
}: {
  readonly entries: readonly Entry[];
  readonly decided: ReadonlyMap<string, Decided>;
  readonly busy: boolean;
  readonly onReview: (candidate: DayCandidate, verdict: Verdict) => void;
}) {
  return (
    <ol className="relative m-0 list-none p-0">
      {/* The pencil line the entries hang from; it grows and shrinks with them rather than jumping to the new length.
          Motion animates the layout of HTML elements only, so a box around the drawing carries it. */}
      <motion.div
        layout
        transition={settle}
        aria-hidden="true"
        className="absolute top-2.5 left-[69px] h-[calc(100%-20px)] w-1.5 desk:left-[83px]"
      >
        <svg className="block size-full" viewBox="0 0 6 100" preserveAspectRatio="none">
          <path
            className="stroke-pencil-soft"
            d="M3 0C1.6 12 4.4 22 3 34 1.8 46 4.2 58 3 70 2 82 4 92 3 100"
            fill="none"
            strokeWidth={1.4}
            vectorEffect="non-scaling-stroke"
          />
        </svg>
      </motion.div>
      {/* Entries a filter takes away fade out of the flow at once, and the rest slide to their new places. */}
      <AnimatePresence initial={false} mode="popLayout">
        {keysOf(entries).map(([entry, key]) => (
          <motion.li
            key={key}
            layout="position"
            initial={{ opacity: 0, y: 8 }}
            animate={{ opacity: 1, y: 0 }}
            exit={{ opacity: 0, scale: 0.97, transition: { duration: 0.16, ease: "easeOut" } }}
            transition={settle}
            className="relative flex gap-3.5 pb-10 desk:gap-4.5"
          >
            <span className="w-14 flex-none pt-0.5 text-right text-sm text-ink-muted tabular-nums">
              {entry.kind === "chat" ? text.periods[entry.group.period] : text.clock(entry.at)}
            </span>
            <span className="mt-0.5 grid size-4.5 flex-none place-items-center rounded-full bg-paper">
              {entry.kind === "ask" ? (
                <StarDoodle sway={!decided.has(candidateKey(entry.candidate))} />
              ) : entry.kind === "note" ? (
                <BlobDoodle />
              ) : (
                <BubblesDoodle />
              )}
            </span>
            <div className="min-w-0 flex-1">
              {entry.kind === "ask" ? (
                <Ask
                  candidate={entry.candidate}
                  decided={decided.get(candidateKey(entry.candidate))}
                  busy={busy}
                  onReview={onReview}
                />
              ) : entry.kind === "note" ? (
                <Note write={entry.write} />
              ) : (
                <Chat group={entry.group} />
              )}
            </div>
          </motion.li>
        ))}
      </AnimatePresence>
    </ol>
  );
}

// Two writes can share their second, kind and target, so such a write's key also counts the ones before it. The count,
// unlike a place in the list, stays the same when a filter takes other kinds away, so an entry keeps its key and moves.
function keysOf(entries: readonly Entry[]): [Entry, string][] {
  const seen = new Map<string, number>();
  return entries.map((entry) => {
    const key = keyOf(entry);
    const repeat = seen.get(key) ?? 0;
    seen.set(key, repeat + 1);
    return [entry, `${key}:${repeat}`];
  });
}

function keyOf(entry: Entry): string {
  switch (entry.kind) {
    case "ask":
      return `ask:${candidateKey(entry.candidate)}`;
    case "note":
      return `note:${entry.write.at}:${entry.write.kind}:${entry.write.target ?? ""}`;
    case "chat":
      return `chat:${entry.group.period}:${entry.group.machine}`;
  }
}

function Kind({ tone, children }: { readonly tone: "ask" | "note" | "chat"; readonly children: string }) {
  const colour = { ask: "text-amber-ink", note: "text-forest", chat: "text-ink-muted" }[tone];
  return <div className={`mb-1.5 text-sm font-medium ${colour}`}>{children}</div>;
}

function Ask({
  candidate,
  decided,
  busy,
  onReview,
}: {
  readonly candidate: DayCandidate;
  readonly decided: Decided | undefined;
  readonly busy: boolean;
  readonly onReview: (candidate: DayCandidate, verdict: Verdict) => void;
}) {
  return (
    <>
      <Kind tone="ask">{decided ? text.kinds.reviewed : text.kinds.ask}</Kind>
      <p className="m-0 font-serif text-xl leading-snug font-semibold desk:text-[23px]">{candidate.text}</p>
      <p className="mt-1.5 mb-0 text-base text-ink-soft">
        {candidate.domain && text.ask.inDomain(candidate.domain)}
        {candidate.tags && text.ask.onlyFor(candidate.tags)}
        {text.ask.suggest} <Tag>{candidate.section}</Tag>
      </p>
      {decided?.verdict === "keep" ? (
        <p role="status" className="mt-3.5 mb-0 flex items-center gap-2.5 text-[15px] text-forest">
          <TickDoodle drawn />
          <span>
            {text.ask.kept} <Tag tone="forest">{candidate.section}</Tag>
            {text.ask.keptTail}
          </span>
        </p>
      ) : decided?.verdict === "drop" ? (
        <p role="status" className="mt-3.5 mb-0 flex items-center gap-2.5 text-[15px] text-ink-muted">
          <StrikeDoodle drawn />
          {text.ask.dropped}
        </p>
      ) : (
        <div className="mt-4 flex flex-wrap gap-3.5">
          <SketchButton disabled={busy} onClick={() => onReview(candidate, "keep")}>
            {text.ask.keep}
          </SketchButton>
          <SketchButton variant="secondary" disabled={busy} onClick={() => onReview(candidate, "drop")}>
            {text.ask.drop}
          </SketchButton>
        </div>
      )}
    </>
  );
}

/** Where what a write changed can be read now: the page or the workstream, or the persona for a rule. */
function placeOf(write: DayWrite): string | null {
  if (write.kind === "rule-add") {
    return memoryPaths.persona;
  }
  if (write.target === null) {
    return null;
  }
  return write.kind.startsWith("page-")
    ? pagePath(write.target)
    : write.kind.startsWith("ws-")
      ? workstreamPath(write.target)
      : null;
}

function Note({ write }: { readonly write: DayWrite }) {
  const target = write.target ?? "";
  const detail = text.writes[write.kind]?.(target) ?? text.otherWrite(write.kind);
  const title = write.title ?? text.writeTitle[write.kind] ?? target;
  const place = placeOf(write);
  return (
    <>
      <Kind tone="note">{text.kinds.note}</Kind>
      <p className="m-0 font-serif text-xl leading-snug font-semibold desk:text-[23px]">
        {place === null ? (
          title
        ) : (
          <Link
            to={place}
            className="text-ink no-underline decoration-forest-mist decoration-2 underline-offset-5 hover:underline"
          >
            {title}
          </Link>
        )}
      </p>
      <p className="mt-1.5 mb-0 text-base text-ink-soft">{detail}</p>
    </>
  );
}

function Chat({ group }: { readonly group: ChatGroup }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <Kind tone="chat">{text.kinds.chat}</Kind>
      <button
        type="button"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
        className="flex cursor-pointer items-center gap-2.5 border-0 bg-transparent p-0 text-left text-lg font-medium text-ink"
      >
        {text.chatTitle(group.machine, group.sessions.length)}
        <svg
          aria-hidden="true"
          width="14"
          height="14"
          viewBox="0 0 14 14"
          className={`transition-transform motion-reduce:transition-none ${open ? "rotate-180" : ""}`}
        >
          <path
            className="stroke-ink-muted"
            d="M3 5.2c1.4 1.3 2.6 2.6 4 4 1.3-1.5 2.6-2.8 4-4"
            fill="none"
            strokeWidth={1.6}
            strokeLinecap="round"
          />
        </svg>
      </button>
      <p className="mt-2 mb-0 flex flex-wrap gap-x-4.5 gap-y-1.5 text-[15px] text-ink-soft">
        {group.clients.map(({ client, count }) => (
          <span key={client} className="flex items-center gap-1.5">
            <ClientIcon client={client} tone="mono" size={14} />
            {text.clientCount(clientName(client), count)}
          </span>
        ))}
      </p>
      <Unfold open={open}>
        <ul className="mt-3.5 mb-0 flex list-none flex-col gap-1.5 p-0">
          {group.sessions.map((session) => (
            <li key={session.id}>
              <Link
                to={rawPath(session.id)}
                className="group -mx-2 flex items-baseline gap-x-3.5 rounded-sketch-soft px-2 py-1 text-[15px] text-ink no-underline transition-colors hover:bg-sheet/80 motion-reduce:transition-none"
              >
                <span className="w-11 flex-none text-ink-muted tabular-nums">
                  {text.clock(new Date(session.started))}
                </span>
                <span className="w-26 flex-none text-ink-soft">{clientName(session.client)}</span>
                <span className="line-clamp-2 min-w-0 flex-1 [overflow-wrap:anywhere] decoration-pencil group-hover:underline">
                  {session.first}
                </span>
              </Link>
            </li>
          ))}
        </ul>
      </Unfold>
    </>
  );
}
