import { type CSSProperties, useState } from "react";
import { Link, NavLink, useParams } from "react-router";
import { ApiError } from "../../api/client";
import { DoneDoodle, TeacupDoodle } from "../../components/doodles";
import { EmptyState, PaperCard, Stamp, Unfold } from "../../components/pen";
import { MoreMenu } from "../../components/popover";
import { Prose } from "../../components/prose";
import { copy } from "../../copy";
import {
  isWorkstreamStatus,
  type LogEntry,
  parseWorkstream,
  plainExcerpt,
  WORKSTREAM_STATUSES,
  type WorkstreamStatus,
} from "../../lib/memory";
import { memoryPaths, workstreamPath } from "../../lib/routes";
import { GroupHeading, LIST, ListAndDetail, Loaded, PickOne, PREVIEW_ROW, ROW } from "./layout";
import { useStepsToList } from "./steps";
import { titlesOf, usePages, useSetStatus, useWorkstream, useWorkstreams, type WorkstreamItem } from "./queries";

const text = copy.memory.workstreams;

const stampTone = { active: "forest", paused: "amber", done: "pencil" } as const;

function StatusStamp({ status, size }: { readonly status: string; readonly size?: "sm" | "md" }) {
  return (
    <Stamp tone={isWorkstreamStatus(status) ? stampTone[status] : "pencil"} size={size}>
      {text.statuses[status] ?? status}
    </Stamp>
  );
}

function Group({
  status,
  items,
  folds,
  previewName,
}: {
  readonly status: WorkstreamStatus;
  readonly items: readonly WorkstreamItem[];
  readonly folds: boolean;
  readonly previewName: string | null;
}) {
  const { name } = useParams();
  const steps = useStepsToList(name !== undefined);
  // A finished workstream is out of the way until asked for, or while it is the one open or previewed; once asked, as asked.
  const [asked, setAsked] = useState<boolean | null>(null);
  const shownName = name ?? previewName;
  const open = asked ?? (!folds || items.some((item) => item.name === shownName));
  if (items.length === 0) {
    return null;
  }
  const label = text.statuses[status] ?? status;
  const rows = (
    <ul className={`${LIST} mt-1`} style={{ "--mark": `--ws-${status}` } as CSSProperties}>
      {items.map((item) => (
        <li key={item.name}>
          <NavLink
            to={workstreamPath(item.name)}
            state={steps}
            className={`${ROW} ${name === undefined && item.name === previewName ? PREVIEW_ROW : ""}`}
          >
            <span className="block font-medium [overflow-wrap:anywhere]">{item.name}</span>
            {item.summary && (
              <span className="mt-0.5 line-clamp-2 text-sm leading-snug text-ink-soft">
                {plainExcerpt(item.summary)}
              </span>
            )}
          </NavLink>
        </li>
      ))}
    </ul>
  );
  return (
    <section>
      {folds ? (
        <>
          <GroupHeading
            mark={<StatusDot status={status} />}
            label={label}
            count={text.groupCount(items.length)}
            open={open}
            onToggle={() => setAsked(!open)}
          />
          <Unfold open={open}>{rows}</Unfold>
        </>
      ) : (
        <>
          <GroupHeading mark={<StatusDot status={status} />} label={label} count={text.groupCount(items.length)} />
          {rows}
        </>
      )}
    </section>
  );
}

function WorkstreamList({
  items,
  previewName,
}: {
  readonly items: readonly WorkstreamItem[];
  readonly previewName: string | null;
}) {
  return (
    <nav aria-label={copy.memory.tabs.workstreams} className="flex flex-col gap-7">
      {WORKSTREAM_STATUSES.map((status) => (
        <Group
          key={status}
          status={status}
          folds={status === "done"}
          previewName={previewName}
          items={items.filter((item) => (isWorkstreamStatus(item.status) ? item.status : "active") === status)}
        />
      ))}
    </nav>
  );
}

/** The log as a pencil line down the page, newest at the top. */
function Log({ entries }: { readonly entries: readonly LogEntry[] }) {
  if (entries.length === 0) {
    return <p className="m-0 text-sm text-ink-muted">{text.logEmpty}</p>;
  }
  return (
    <ol className="relative m-0 list-none p-0">
      <span aria-hidden="true" className="absolute top-2 bottom-2 left-[5px] w-px bg-pencil-soft" />
      {entries.map((entry, i) => (
        <li
          key={i}
          className="pen-enter relative flex gap-4 pb-5 last:pb-0"
          style={{ animationDelay: `${0.15 + Math.min(i, 10) * 0.05}s` }}
        >
          <span
            aria-hidden="true"
            className={`mt-1.5 size-[11px] flex-none rounded-full border-pen ${i === 0 ? "border-forest bg-forest" : "border-pencil bg-paper"}`}
          />
          <div className="min-w-0 flex-1">
            {(entry.date || entry.machine) && (
              <p className="m-0 flex flex-wrap gap-x-2 text-[13px] text-ink-muted tabular-nums">
                {entry.date && <span>{entry.date}</span>}
                {entry.machine && <span>{entry.machine}</span>}
              </p>
            )}
            <Prose text={entry.text} className="text-[15px]! leading-relaxed!" />
          </div>
        </li>
      ))}
    </ol>
  );
}

function Detail({ name, known }: { readonly name: string; readonly known: ReadonlyMap<string, string> | undefined }) {
  const doc = useWorkstream(name);
  const setStatus = useSetStatus(name);
  if (doc.error instanceof ApiError && doc.error.status === 404) {
    return (
      <EmptyState
        picture={<TeacupDoodle />}
        message={text.notFound(name)}
        action={
          // Narrower, the detail's own way back already stands above it.
          <Link to={memoryPaths.workstreams} className="hidden text-forest lg:inline">
            {copy.memory.back}
          </Link>
        }
      />
    );
  }
  return (
    <Loaded query={doc}>
      {(reply) => {
        const ws = parseWorkstream(reply.text);
        const status = ws.status ?? "active";
        return (
          <article key={name} className="pen-enter max-w-[46rem]">
            <header>
              <div className="flex items-center gap-2">
                <h2 className="m-0 min-w-0 font-serif text-3xl leading-tight font-semibold [overflow-wrap:anywhere] desk:text-[34px]">
                  {name}
                </h2>
                <MoreMenu
                  label={text.status}
                  items={WORKSTREAM_STATUSES.map((next) => ({
                    label: text.setStatus(text.statuses[next] ?? next),
                    icon: <StatusDot status={next} />,
                    disabled: next === status || setStatus.isPending,
                    onSelect: () => setStatus.mutate(next),
                  }))}
                />
              </div>
              <div>
                <div className="mt-3 flex flex-wrap items-center gap-3">
                  <StatusStamp key={status} status={status} />
                  {setStatus.isSuccess && (
                    <span role="status" className="flex items-center gap-1.5 text-sm text-forest">
                      <DoneDoodle drawn />
                      {text.statusChanged(text.statuses[status] ?? status)}
                    </span>
                  )}
                  {setStatus.isError && (
                    <span role="alert" className="text-sm text-rust">
                      {text.statusFailed(setStatus.error.message)}
                    </span>
                  )}
                </div>
              </div>
            </header>
            {ws.summary && (
              <Prose
                text={ws.summary}
                pages={known}
                className="mt-6 font-serif text-xl! leading-relaxed! text-ink-soft! desk:text-[22px]!"
              />
            )}
            <div className="mt-10 flex flex-col gap-10">
              {ws.sections.length === 0 && <p className="m-0 text-ink-muted">{text.noSections}</p>}
              {ws.sections.map((section) => (
                <section key={section.heading}>
                  <h3 className="m-0 mb-3 flex items-center gap-3 font-serif text-lg font-semibold">
                    {section.heading}
                    <span aria-hidden="true" className="h-px flex-1 bg-pencil-soft" />
                  </h3>
                  <Prose text={section.body} pages={known} />
                </section>
              ))}
              <PaperCard fasten="clip" lined className="pl-9!">
                <h3 className="m-0 mb-4 font-serif text-lg font-semibold">{text.log}</h3>
                <Log entries={ws.log} />
              </PaperCard>
            </div>
          </article>
        );
      }}
    </Loaded>
  );
}

const dotLook = { active: "bg-forest", paused: "bg-amber", done: "bg-pencil" };

function StatusDot({ status }: { readonly status: WorkstreamStatus }) {
  return <span aria-hidden="true" className={`size-2.5 flex-none rounded-full ${dotLook[status]}`} />;
}

function firstWorkstream(items: readonly WorkstreamItem[]): WorkstreamItem | null {
  for (const status of WORKSTREAM_STATUSES) {
    const found = items.find((item) => (isWorkstreamStatus(item.status) ? item.status : "active") === status);
    if (found) {
      return found;
    }
  }
  return items[0] ?? null;
}

/** The workstreams, grouped by how they stand; one picked is read in full beside them. */
export function WorkstreamsView() {
  const { name } = useParams();
  const list = useWorkstreams();
  const pages = usePages();
  const known = pages.data ? titlesOf(pages.data.pages) : undefined;
  return (
    <Loaded query={list}>
      {(reply) => {
        if (reply.workstreams.length === 0 && name === undefined) {
          return <EmptyState picture={<TeacupDoodle />} message={text.empty} />;
        }
        const first = firstWorkstream(reply.workstreams);
        return (
          <ListAndDetail
            list={<WorkstreamList items={reply.workstreams} previewName={first?.name ?? null} />}
            detail={name === undefined ? null : <Detail key={name} name={name} known={known} />}
            preview={first === null ? null : <Detail key={first.name} name={first.name} known={known} />}
            activeKey={name}
            backTo={memoryPaths.workstreams}
            empty={<PickOne message={text.pick} />}
          />
        );
      }}
    </Loaded>
  );
}
