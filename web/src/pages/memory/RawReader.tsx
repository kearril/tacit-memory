import { useQuery } from "@tanstack/react-query";
import { useEffect, useRef, useState } from "react";
import { Link, useParams, useSearchParams } from "react-router";
import { api, ApiError, call } from "../../api/client";
import { ClientIcon } from "../../components/client-icons";
import { ChevronDoodle, GearDoodle, SpinnerDoodle, TeacupDoodle } from "../../components/doodles";
import { EmptyState, TextButton } from "../../components/pen";
import { Prose } from "../../components/prose";
import { copy } from "../../copy";
import { clientName } from "../../lib/client-name";
import { parseTranscriptLine, type TranscriptLine } from "../../lib/memory";
import { memoryPaths } from "../../lib/routes";
import { useTranscript } from "./queries";

const text = copy.memory.reader;

/** Lines as they are shown: turns one by one, and each run of tool calls between them as one group. */
type Shown =
  | { readonly kind: "turn"; readonly line: Extract<TranscriptLine, { role: "user" | "assistant" }> }
  | { readonly kind: "tools"; readonly lines: readonly Extract<TranscriptLine, { role: "tool" }>[] }
  | { readonly kind: "unreadable"; readonly line: number };

function shownOf(lines: readonly { readonly number: number; readonly json: string }[]): Shown[] {
  const shown: Shown[] = [];
  for (const { number, json } of lines) {
    const line = parseTranscriptLine(json, number);
    const last = shown.at(-1);
    if (line === null) {
      shown.push({ kind: "unreadable", line: number });
    } else if (line.role === "tool") {
      if (last?.kind === "tools") {
        shown[shown.length - 1] = { kind: "tools", lines: [...last.lines, line] };
      } else {
        shown.push({ kind: "tools", lines: [line] });
      }
    } else {
      shown.push({ kind: "turn", line });
    }
  }
  return shown;
}

const clock = (at: string | null) => (at === null ? null : copy.memory.raw.clock(new Date(at)));

function Turn({ line, found }: { readonly line: Shown & { kind: "turn" }; readonly found: boolean }) {
  const { role, text: words, at } = line.line;
  const mine = role === "user";
  return (
    <li
      id={`line-${line.line.line}`}
      data-found={found || undefined}
      className={`flex scroll-mt-24 flex-col ${mine ? "items-end" : "items-start"}`}
    >
      <span className="mb-1 px-1 text-[12px] text-ink-muted tabular-nums">
        {mine ? text.you : text.agent}
        {at && <span className="ml-2">{clock(at)}</span>}
      </span>
      <div
        className={`max-w-[min(44rem,92%)] rounded-sketch-soft border-pen px-4 py-2.5 ${mine ? "border-forest-mist bg-forest-wash text-ink" : "border-pencil-soft bg-sheet"} ${found ? "pen-found outline-2 outline-offset-3 outline-amber" : ""}`}
      >
        {found && <span className="sr-only">{text.found}</span>}
        {mine ? (
          <p className="m-0 text-[15.5px] leading-relaxed [overflow-wrap:anywhere] whitespace-pre-wrap">{words}</p>
        ) : (
          <Prose text={words} className="text-[15.5px]!" />
        )}
      </div>
    </li>
  );
}

function Tools({ group, found }: { readonly group: Shown & { kind: "tools" }; readonly found: ReadonlySet<number> }) {
  const holdsFound = group.lines.some((line) => found.has(line.line));
  const [open, setOpen] = useState(holdsFound);
  return (
    <li className="flex flex-col items-start pl-1">
      <button
        type="button"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
        className="flex cursor-pointer items-center gap-2 border-0 bg-transparent p-0 text-[13px] text-ink-muted hover:text-ink-soft"
      >
        <GearDoodle size={14} />
        {text.tools(group.lines.length)}
        <ChevronDoodle
          size={13}
          className={`transition-transform motion-reduce:transition-none ${open ? "rotate-180" : ""}`}
        />
      </button>
      {open && (
        <ol className="pen-enter mt-2 mb-0 flex list-none flex-col gap-1 border-l-[1.5px] border-dashed border-pencil-soft py-0.5 pl-3.5">
          {group.lines.map((line) => (
            <li
              key={line.line}
              id={`line-${line.line}`}
              data-found={found.has(line.line) || undefined}
              className={`scroll-mt-24 font-mono text-[12.5px] [overflow-wrap:anywhere] text-ink-soft ${found.has(line.line) ? "pen-found" : ""}`}
            >
              {line.summary}
            </li>
          ))}
        </ol>
      )}
    </li>
  );
}

/** The first user turn of a transcript, to name it; read on its own so a reader opened halfway down still has it. */
function useOpening(id: string) {
  return useQuery({
    queryKey: ["raw-opening", id],
    queryFn: async () => {
      const head = await call(api.GET("/api/raw/lines", { params: { query: { id, from: 1, limit: 20 } } }));
      for (const [i, json] of head.lines.entries()) {
        const line = parseTranscriptLine(json, i + 1);
        if (line?.role === "user") {
          return { first: line.text, at: line.at };
        }
      }
      const first = head.lines[0] === undefined ? null : parseTranscriptLine(head.lines[0], 1);
      return { first: null, at: first?.at ?? null };
    },
  });
}

/** One conversation, read a chunk at a time as the page scrolls; a search hit or a source opens it at its lines. */
export function RawReader() {
  const id = (useParams()["*"] ?? "").split("/").map(decodeURIComponent).join("/");
  const [params] = useSearchParams();
  const from = Number(params.get("line")) || null;
  const to = Number(params.get("to")) || from;
  const start = from === null ? 1 : Math.max(1, from - 6);
  const transcript = useTranscript(id, start);
  const opening = useOpening(id);
  const end = useRef<HTMLDivElement>(null);
  const [machine, client, month] = id.split("/");

  const found = new Set<number>();
  if (from !== null && to !== null) {
    for (let line = from; line <= to; line++) {
      found.add(line);
    }
  }

  const { hasNextPage, isFetchingNextPage, fetchNextPage } = transcript;
  useEffect(() => {
    const sentinel = end.current;
    if (!sentinel || !hasNextPage) {
      return;
    }
    const watcher = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting) && !isFetchingNextPage) {
          void fetchNextPage();
        }
      },
      { rootMargin: "600px 0px" },
    );
    watcher.observe(sentinel);
    return () => watcher.disconnect();
  }, [hasNextPage, isFetchingNextPage, fetchNextPage]);

  // Once the lines asked for are on the page, bring them into view, once.
  const loaded = transcript.data !== undefined;
  const scrolled = useRef(false);
  useEffect(() => {
    if (loaded && from !== null && !scrolled.current) {
      scrolled.current = true;
      document.getElementById(`line-${from}`)?.scrollIntoView({ block: "center" });
    }
  }, [loaded, from]);

  if (transcript.error instanceof ApiError && transcript.error.status === 404) {
    return (
      <EmptyState
        picture={<TeacupDoodle />}
        message={text.notFound}
        action={
          <Link to={memoryPaths.raw} className="text-forest">
            {text.back}
          </Link>
        }
      />
    );
  }

  const pages = transcript.data?.pages ?? [];
  const lines = pages.flatMap((page) => page.lines.map((json, i) => ({ number: page.from + i, json })));
  const total = pages[0]?.total ?? null;
  const shown = shownOf(lines);
  const title = opening.data?.first ?? null;
  const at = opening.data?.at ?? null;

  return (
    <article className="mt-8 max-w-3xl">
      <Link to={memoryPaths.raw} className="inline-flex items-center gap-1.5 text-sm text-forest no-underline">
        <ChevronDoodle className="rotate-90" />
        {text.back}
      </Link>
      <header className="mt-5 border-b border-dashed border-pencil-soft pb-5">
        <h2 className="m-0 line-clamp-3 font-serif text-2xl leading-snug font-semibold [overflow-wrap:anywhere] desk:text-[28px]">
          {title ?? text.title}
        </h2>
        <p className="mt-3 mb-0 flex flex-wrap items-center gap-x-4 gap-y-1 text-sm text-ink-muted">
          {client && (
            <span className="flex items-center gap-1.5 text-ink-soft">
              <ClientIcon client={client} tone="brand" size={15} />
              {text.meta(clientName(client), machine ?? "")}
            </span>
          )}
          {at ? (
            <span>
              {copy.memory.raw.day(new Date(at))} {clock(at)}
            </span>
          ) : (
            month && <span>{month}</span>
          )}
          {total !== null && <span>{text.lines(total)}</span>}
        </p>
      </header>

      {transcript.isError && !(transcript.error instanceof ApiError && transcript.error.status === 404) && (
        <p role="alert" className="mt-6 text-amber-ink">
          {copy.memory.loadFailed(transcript.error.message)}
        </p>
      )}

      {transcript.hasPreviousPage && (
        <div className="mt-6 flex justify-center">
          <TextButton disabled={transcript.isFetchingPreviousPage} onClick={() => void transcript.fetchPreviousPage()}>
            {transcript.isFetchingPreviousPage ? text.loading : text.earlier}
          </TextButton>
        </div>
      )}

      <ol className="mt-7 mb-0 flex list-none flex-col gap-5 p-0">
        {shown.map((item) =>
          item.kind === "turn" ? (
            <Turn key={item.line.line} line={item} found={found.has(item.line.line)} />
          ) : item.kind === "tools" ? (
            <Tools key={item.lines[0]?.line} group={item} found={found} />
          ) : (
            <li key={`x${item.line}`} className="text-center text-[12.5px] text-ink-muted">
              {text.unreadable(item.line)}
            </li>
          ),
        )}
      </ol>

      <div ref={end} className="mt-10 flex justify-center pb-6">
        {transcript.isPending || transcript.isFetchingNextPage ? (
          <span className="flex items-center gap-2 text-sm text-ink-muted">
            <SpinnerDoodle />
            {text.loading}
          </span>
        ) : transcript.hasNextPage ? (
          <TextButton onClick={() => void fetchNextPage()}>{text.more}</TextButton>
        ) : (
          loaded && <p className="m-0 font-hand text-2xl text-ink-muted">{text.end}</p>
        )}
      </div>
    </article>
  );
}
