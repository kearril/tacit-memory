import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { useState } from "react";
import { Link } from "react-router";
import { ClientIcon } from "../../components/client-icons";
import { BubblesDoodle, ChevronDoodle, MoonDoodle, SunDoodle } from "../../components/doodles";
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
  if (card.excerptKind === "ws-status" || card.excerptKind === "ws-update") {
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
  const headline = isRule
    ? (excerpt ?? text.writeTitle["rule-add"] ?? "")
    : (card.title ?? card.target ?? text.chapter.categories[card.category]);
  const showBodyExcerpt = !isRule && excerpt !== null;
  const clock = text.clock(card.latest);
  const category = text.chapter.categories[card.category];

  // Distilled detail page: the one tactile paper slip in the stream, with a true clipped amber dog-ear.
  if (isPage) {
    return (
      <article
        className={`group relative rounded-tl-lg rounded-br-lg rounded-bl-lg drop-shadow-[0_2px_6px_color-mix(in_srgb,var(--color-forest-deep)_6%,transparent)] transition-[transform,filter] duration-200 has-[a:focus-visible]:outline-2 has-[a:focus-visible]:outline-offset-3 has-[a:focus-visible]:outline-forest motion-reduce:transition-none ${
          place
            ? "hover:-translate-y-0.5 hover:drop-shadow-[0_4px_12px_color-mix(in_srgb,var(--color-forest-deep)_9%,transparent)] motion-reduce:hover:translate-y-0"
            : ""
        }`}
      >
        <div
          className={`relative rounded-tl-lg rounded-br-lg rounded-bl-lg border-pen border-pencil/80 bg-sheet/95 px-5 py-3.5 transition-colors duration-200 [clip-path:polygon(0_0,calc(100%-20px)_0,100%_20px,100%_100%,0_100%)] motion-reduce:transition-none ${
            place ? "group-hover:border-forest-mist" : ""
          }`}
        >
          <svg
            aria-hidden="true"
            width="21"
            height="21"
            viewBox="0 0 21 21"
            className="pointer-events-none absolute -top-[1.5px] -right-[1.5px] drop-shadow-[-1px_2px_2px_color-mix(in_srgb,var(--color-forest-deep)_10%,transparent)]"
          >
            <path
              d="M0.75 0.75 L20.25 20.25 L3.75 20.25 A3 3 0 0 1 0.75 17.25 Z"
              className="fill-amber-wash stroke-amber-line/90 transition-colors duration-200 group-hover:fill-amber-fill/85"
              strokeWidth={1.3}
              strokeLinejoin="round"
            />
          </svg>

          <header className="mb-1 flex items-center justify-between gap-4 pr-6 text-xs text-ink-muted">
            <span className="inline-flex items-center gap-1.5 font-medium text-forest">
              <span aria-hidden="true" className="size-1.5 rounded-full bg-amber" />
              {category}
              {caption ? ` · ${caption}` : ""}
            </span>
            <span className="tabular-nums">{clock}</span>
          </header>

          <h3 className="m-0 font-serif text-[17.5px] leading-snug font-semibold [overflow-wrap:anywhere] text-ink">
            {place === null ? (
              headline
            ) : (
              <Link
                to={place}
                className="text-ink no-underline transition-colors duration-150 group-hover:text-forest-deep after:absolute after:inset-0 focus-visible:outline-none motion-reduce:transition-none"
              >
                {headline}
              </Link>
            )}
          </h3>

          {showBodyExcerpt && (
            <p className="mt-1 mb-0 line-clamp-2 text-[14px] leading-[1.65] [overflow-wrap:anywhere] text-ink-soft">
              {excerpt}
            </p>
          )}

          {card.target && card.title && card.title !== card.target && (
            <footer className="mt-2 border-t border-dashed border-pencil-soft/60 pt-1.5 font-mono text-[11.5px] text-ink-muted/75">
              {card.target}
            </footer>
          )}
        </div>
      </article>
    );
  }

  // Confirmed persona rule written in session: a soft dashed highlight band directly on the paper, matching body size.
  if (isRule) {
    return (
      <article className="group relative rounded-md border-y border-dashed border-forest-mist/80 bg-forest-wash/55 px-4 py-3 transition-colors duration-200 hover:bg-forest-wash/80 has-[a:focus-visible]:outline-2 has-[a:focus-visible]:outline-offset-3 has-[a:focus-visible]:outline-forest motion-reduce:transition-none">
        <header className="mb-1 flex items-baseline justify-between gap-4 text-xs text-ink-muted">
          <span className="font-medium text-forest">
            {category}
            {caption ? ` · ${caption}` : ""}
          </span>
          <span className="tabular-nums">{clock}</span>
        </header>
        <h3 className="m-0 font-sans text-[15px] leading-relaxed font-normal [overflow-wrap:anywhere] text-ink">
          <Link
            to={memoryPaths.persona}
            className="text-ink no-underline decoration-forest-mist decoration-2 underline-offset-4 group-hover:underline after:absolute after:inset-0 focus-visible:outline-none"
          >
            {headline}
          </Link>
        </h3>
      </article>
    );
  }

  // Workstream and general memory updates: frameless full-width editorial journal entries directly on the dotted paper.
  const meta = [category, caption, clock].filter(Boolean).join(" · ");
  return (
    <article
      className={`group relative -mx-3.5 rounded-lg px-3.5 py-3 transition-colors duration-200 has-[a:focus-visible]:outline-2 has-[a:focus-visible]:outline-offset-3 has-[a:focus-visible]:outline-forest motion-reduce:transition-none ${
        place ? "hover:bg-sheet/75" : ""
      }`}
    >
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <h3 className="m-0 flex min-w-0 items-start gap-2.5 font-serif text-[20px] leading-snug font-semibold [overflow-wrap:anywhere] text-ink">
          <span aria-hidden="true" className="mt-2.5 size-2 flex-none rounded-full bg-forest" />
          {place === null ? (
            <span className="min-w-0">{headline}</span>
          ) : (
            <Link
              to={place}
              className="min-w-0 text-ink no-underline decoration-forest-mist decoration-2 underline-offset-4 group-hover:underline after:absolute after:inset-0 focus-visible:outline-none"
            >
              {headline}
            </Link>
          )}
        </h3>
        <span className="text-[13px] text-ink-muted tabular-nums">{meta}</span>
      </div>

      {showBodyExcerpt && (
        <p className="mt-1.5 mb-0 line-clamp-2 pl-4.5 text-[15px] leading-[1.75] [overflow-wrap:anywhere] text-ink-soft">
          {excerpt}
        </p>
      )}
    </article>
  );
}

function ChatStrip({ group }: { readonly group: MachineChats }) {
  const [open, setOpen] = useState(false);
  const preview = group.sessions.slice(0, PREVIEW_SESSIONS);
  const rest = group.sessions.slice(PREVIEW_SESSIONS);

  return (
    <div className="pt-1">
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 text-[13.5px] text-ink-muted">
        <div className="flex items-center gap-2 text-ink-soft">
          <BubblesDoodle size={15} />
          <span>{text.chatTitle(group.machine, group.sessions.length)}</span>
        </div>
        <div className="flex flex-wrap items-center gap-x-3.5 gap-y-1 text-[13px]">
          {group.clients.map(({ client, count }) => (
            <span key={client} className="flex items-center gap-1.5">
              <ClientIcon client={client} tone="mono" size={13} />
              {text.clientCount(clientName(client), count)}
            </span>
          ))}
        </div>
      </div>

      <ul className="-mx-2 mt-2 mb-0 flex list-none flex-col gap-0.5 p-0">
        {preview.map((session) => (
          <SessionRow key={session.id} session={session} />
        ))}
      </ul>

      {rest.length > 0 && (
        <>
          <div className="-mx-3.5">
            <Unfold open={open}>
              <ul className="mt-0.5 mb-0 flex list-none flex-col gap-0.5 px-1.5 py-1.5">
                {rest.map((session) => (
                  <SessionRow key={session.id} session={session} />
                ))}
              </ul>
            </Unfold>
          </div>
          <button
            type="button"
            aria-expanded={open}
            onClick={() => setOpen((was) => !was)}
            className="mt-1.5 inline-flex cursor-pointer items-center gap-1.5 border-0 bg-transparent px-1 py-0.5 text-[13px] font-medium text-forest hover:underline"
          >
            <span>{open ? text.chapter.lessSessions : text.chapter.moreSessions(rest.length)}</span>
            <ChevronDoodle
              size={12}
              className={`text-forest transition-transform motion-reduce:transition-none ${open ? "rotate-180" : ""}`}
            />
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
        className="group flex items-baseline gap-x-3 rounded-lg px-2 py-1 text-[14.5px] text-ink no-underline transition-colors hover:bg-sheet/75 motion-reduce:transition-none"
      >
        <span className="w-10.5 flex-none text-[13px] text-ink-muted tabular-nums">
          {text.clock(new Date(session.ended))}
        </span>
        <span className="w-24 flex-none truncate text-[13.5px] text-ink-soft">{clientName(session.client)}</span>
        <span className="line-clamp-1 min-w-0 flex-1 [overflow-wrap:anywhere] decoration-pencil underline-offset-4 group-hover:underline">
          {session.title}
        </span>
      </Link>
    </li>
  );
}

/** Natural working chapters of the day: frameless journal entries with archival page slips and light chat footnotes. */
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
            <header className="mb-3 flex items-center gap-2.5 text-sm text-ink-soft">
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
              <div className="flex flex-col gap-2.5">
                {chapter.notes.map((card) => (
                  <NoteSlip key={card.id} card={card} />
                ))}
              </div>
            )}

            {chapter.chats.length > 0 && (
              <div
                className={`flex flex-col gap-2.5 ${chapter.notes.length > 0 ? "mt-3 border-t border-dashed border-pencil-soft/75 pt-2.5" : ""}`}
              >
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
