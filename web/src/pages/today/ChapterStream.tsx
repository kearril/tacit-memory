import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { useState } from "react";
import { Link } from "react-router";
import { ClientIcon } from "../../components/client-icons";
import { BubblesDoodle, MoonDoodle, SunDoodle } from "../../components/doodles";
import { Unfold } from "../../components/pen";
import { copy } from "../../copy";
import { clientName } from "../../lib/client-name";
import { memoryPaths, pagePath, rawPath, workstreamPath } from "../../lib/routes";
import type { Chapter, MachineChats, NoteCard } from "../../lib/today";

const text = copy.today;
const PREVIEW_SESSIONS = 2;
const settle = { type: "spring", duration: 0.36, bounce: 0.14 } as const;

function chapterRange(chapter: Chapter): string {
  const start = text.clock(chapter.start);
  const end = text.clock(chapter.end);
  const period = text.periods[chapter.period];
  return start === end ? `${period} · ${start}` : `${period} · ${start} – ${end}`;
}

function chapterMeta(chapter: Chapter): string {
  const parts: string[] = [];
  if (chapter.writeCount > 0) {
    parts.push(text.chapter.writesCount(chapter.writeCount));
  }
  if (chapter.sessionCount > 0) {
    parts.push(text.chapter.sessionsCount(chapter.sessionCount));
  }
  return parts.join(" · ");
}

function placeOf(card: NoteCard): string | null {
  if (card.category === "rule") {
    return memoryPaths.persona;
  }
  if (card.target === null) {
    return null;
  }
  return card.category === "page"
    ? pagePath(card.target)
    : card.category === "workstream"
      ? workstreamPath(card.target)
      : null;
}

function formatExcerpt(card: NoteCard): string | null {
  if (!card.excerpt) {
    return null;
  }
  if (card.kinds.length === 1 && card.kinds[0] === "ws-status") {
    const label = text.chapter.statusLabels[card.excerpt];
    if (label) {
      return text.chapter.statusChanged(label);
    }
  }
  return card.excerpt;
}

function opCaption(card: NoteCard): string {
  const labels = card.kinds.map((kind) => text.chapter.opShort[kind] ?? text.otherWrite(kind));
  return labels.join(" · ");
}

function NoteSlip({ card }: { readonly card: NoteCard }) {
  const place = placeOf(card);
  const excerpt = formatExcerpt(card);
  const caption = opCaption(card);
  const isRule = card.category === "rule";
  const isPage = card.category === "page";
  const isWorkstream = card.category === "workstream";
  const headline = isRule
    ? (excerpt ?? text.writeTitle["rule-add"] ?? "")
    : (card.title ?? card.target ?? text.chapter.categories[card.category]);
  const showBodyExcerpt = !isRule && excerpt !== null;

  const surface = isRule
    ? "border-forest-mist/90 bg-forest-wash/55 hover:border-forest"
    : isWorkstream
      ? "border-pencil/85 border-l-[3.5px] border-l-forest/80 bg-sheet hover:border-forest-mist"
      : "border-pencil/85 bg-sheet hover:border-forest-mist";

  return (
    <article
      className={`group relative flex flex-col rounded-sketch-soft border-pen px-4.5 py-4 transition-[transform,border-color,background-color] duration-200 has-[a:focus-visible]:outline-2 has-[a:focus-visible]:outline-offset-3 has-[a:focus-visible]:outline-forest motion-reduce:transition-none ${
        place ? "hover:-translate-y-0.5 motion-reduce:hover:translate-y-0" : ""
      } ${surface}`}
    >
      {/* Dog-ear fold in the top-right corner marks a detail page index card. */}
      {isPage && (
        <svg
          aria-hidden="true"
          width="18"
          height="18"
          viewBox="0 0 18 18"
          className="pointer-events-none absolute -top-px -right-px"
        >
          <path d="M0 0h18v18z" className="fill-paper" />
          <path d="M1 1l16 16H1z" className="fill-forest-wash stroke-pencil" strokeWidth={1.2} strokeLinejoin="round" />
        </svg>
      )}

      <header className="mb-1.5 flex items-center justify-between gap-2 text-xs text-ink-muted">
        <span className="flex items-center gap-1.5 font-medium text-forest">
          {isWorkstream && <span aria-hidden="true" className="size-1.5 rounded-full bg-forest" />}
          <span>{text.chapter.categories[card.category]}</span>
          {card.writes.length > 1 && (
            <span className="rounded-sketch-soft bg-forest-wash px-1.5 py-0.5 text-[11px] font-medium text-forest tabular-nums">
              {text.chapter.foldedWrites(card.writes.length)}
            </span>
          )}
        </span>
        <span className={`tabular-nums ${isPage ? "pr-4" : ""}`}>{text.clock(card.latest)}</span>
      </header>

      <h3 className={`m-0 font-serif leading-snug font-semibold text-ink ${isRule ? "text-[16.5px]" : "text-[19px]"}`}>
        {place === null ? (
          headline
        ) : (
          <Link
            to={place}
            className="text-ink no-underline decoration-forest-mist decoration-2 underline-offset-4 group-hover:underline after:absolute after:inset-0 focus-visible:outline-none"
          >
            {headline}
          </Link>
        )}
      </h3>

      {showBodyExcerpt && (
        <p className="mt-2 mb-0 line-clamp-2 text-[14.5px] leading-relaxed [overflow-wrap:anywhere] text-ink-soft">
          {excerpt}
        </p>
      )}

      <footer className="mt-auto flex flex-wrap items-center justify-between gap-x-2 gap-y-1 pt-2.5 text-xs text-ink-muted">
        <span>{caption}</span>
        {isPage && card.target && card.title && card.title !== card.target && (
          <span className="font-mono text-[11.5px] text-ink-muted/80">{card.target}</span>
        )}
      </footer>
    </article>
  );
}

function ChatStrip({ group }: { readonly group: MachineChats }) {
  const [open, setOpen] = useState(false);
  const preview = group.sessions.slice(0, PREVIEW_SESSIONS);
  const rest = group.sessions.slice(PREVIEW_SESSIONS);

  return (
    <div className="rounded-sketch-soft border border-dashed border-pencil/85 bg-sheet/60 px-4 py-3">
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1">
        <div className="flex items-center gap-2 text-[14.5px] font-medium text-ink">
          <BubblesDoodle size={16} />
          <span>{text.chatTitle(group.machine, group.sessions.length)}</span>
        </div>
        <div className="flex flex-wrap items-center gap-x-3.5 gap-y-1 text-[13px] text-ink-soft">
          {group.clients.map(({ client, count }) => (
            <span key={client} className="flex items-center gap-1.5">
              <ClientIcon client={client} tone="mono" size={13} />
              {text.clientCount(clientName(client), count)}
            </span>
          ))}
        </div>
      </div>

      <ul className="mt-2.5 mb-0 flex list-none flex-col gap-1 p-0">
        {preview.map((session) => (
          <SessionRow key={session.id} session={session} />
        ))}
      </ul>

      {rest.length > 0 && (
        <>
          <Unfold open={open}>
            <ul className="mt-1 mb-0 flex list-none flex-col gap-1 p-0">
              {rest.map((session) => (
                <SessionRow key={session.id} session={session} />
              ))}
            </ul>
          </Unfold>
          <button
            type="button"
            aria-expanded={open}
            onClick={() => setOpen((was) => !was)}
            className="mt-2 inline-flex cursor-pointer items-center gap-1.5 border-0 bg-transparent px-1.5 py-0.5 text-[13px] font-medium text-forest hover:underline"
          >
            <span>{open ? text.chapter.lessSessions : text.chapter.moreSessions(rest.length)}</span>
            <svg
              aria-hidden="true"
              width="12"
              height="12"
              viewBox="0 0 14 14"
              className={`transition-transform motion-reduce:transition-none ${open ? "rotate-180" : ""}`}
            >
              <path
                className="stroke-forest"
                d="M3 5.2c1.4 1.3 2.6 2.6 4 4 1.3-1.5 2.6-2.8 4-4"
                fill="none"
                strokeWidth={1.7}
                strokeLinecap="round"
              />
            </svg>
          </button>
        </>
      )}
    </div>
  );
}

function SessionRow({ session }: { readonly session: MachineChats["sessions"][number] }) {
  return (
    <li>
      <Link
        to={rawPath(session.id)}
        className="group flex items-baseline gap-x-3 rounded-sketch-soft px-2 py-1 text-[14px] text-ink no-underline transition-colors hover:bg-paper/85 motion-reduce:transition-none"
      >
        <span className="w-10.5 flex-none text-[13px] text-ink-muted tabular-nums">
          {text.clock(new Date(session.started))}
        </span>
        <span className="w-24 flex-none truncate text-[13px] text-ink-soft">{clientName(session.client)}</span>
        <span className="line-clamp-1 min-w-0 flex-1 [overflow-wrap:anywhere] decoration-pencil group-hover:underline">
          {session.first}
        </span>
      </Link>
    </li>
  );
}

/** Natural working chapters of the day: note cards grouped by target, with the chapter's conversations below. */
export function ChapterStream({ chapters }: { readonly chapters: readonly Chapter[] }) {
  const reduced = useReducedMotion();
  return (
    <div className="mt-8 flex flex-col gap-9">
      <AnimatePresence initial={false} mode="popLayout">
        {chapters.map((chapter) => (
          <motion.section
            key={chapter.id}
            layout={reduced ? false : "position"}
            initial={reduced ? false : { opacity: 0, y: 8 }}
            animate={{ opacity: 1, y: 0 }}
            exit={reduced ? { opacity: 0 } : { opacity: 0, scale: 0.98, transition: { duration: 0.16 } }}
            transition={reduced ? { duration: 0 } : settle}
            aria-label={chapterRange(chapter)}
          >
            <header className="mb-4 flex items-center gap-2.5 text-sm text-ink-soft">
              {chapter.period === "night" || chapter.period === "evening" ? (
                <MoonDoodle size={16} />
              ) : (
                <SunDoodle size={16} />
              )}
              <span className="font-medium text-ink tabular-nums">{chapterRange(chapter)}</span>
              <span aria-hidden="true" className="h-px flex-1 border-t border-dashed border-pencil-soft" />
              <span className="text-xs text-ink-muted">{chapterMeta(chapter)}</span>
            </header>

            {chapter.notes.length > 0 && (
              <div
                className={
                  chapter.notes.length === 1
                    ? "grid grid-cols-1"
                    : "grid grid-cols-1 items-stretch gap-3.5 desk:grid-cols-2"
                }
              >
                {chapter.notes.map((card) => (
                  <NoteSlip key={card.id} card={card} />
                ))}
              </div>
            )}

            {chapter.chats.length > 0 && (
              <div className={`flex flex-col gap-2.5 ${chapter.notes.length > 0 ? "mt-3.5" : ""}`}>
                {chapter.chats.map((group) => (
                  <ChatStrip key={group.machine} group={group} />
                ))}
              </div>
            )}
          </motion.section>
        ))}
      </AnimatePresence>
    </div>
  );
}
