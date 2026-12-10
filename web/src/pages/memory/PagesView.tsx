import { AnimatePresence, motion } from "motion/react";
import { useEffect, useState } from "react";
import { Link, NavLink, useParams } from "react-router";
import { ApiError } from "../../api/client";
import { Segmented, Switch } from "../../components/controls";
import {
  ChevronDoodle,
  DecisionDoodle,
  DoneDoodle,
  LessonDoodle,
  ReferenceDoodle,
  SearchDoodle,
  TeacupDoodle,
} from "../../components/doodles";
import { Chip, EmptyState, PaperCard, SketchButton, Stamp, TextButton, Unfold } from "../../components/pen";
import { Prose } from "../../components/prose";
import { copy } from "../../copy";
import { pageBody, parseHistory, type Revision, STALE_DAYS } from "../../lib/memory";
import { elementPoint, emitInkDrop, setPaperAge } from "../../lib/paper-world";
import { memoryPaths, pagePath } from "../../lib/routes";
import { dateKey, dayOf, daysBetween } from "../../lib/today";
import { LIST, ListAndDetail, Loaded, PickOne, PREVIEW_ROW, ROW } from "./layout";
import { useStepsToList } from "./steps";
import { type PageItem, titlesOf, useCorroborate, usePage, usePageHistory, usePages } from "./queries";

const text = copy.memory.pages;

const TYPES = ["decision", "lesson", "reference"] as const;

export function TypeIcon({ type, size }: { readonly type: string | null; readonly size?: number }) {
  return type === "decision" ? (
    <DecisionDoodle size={size} />
  ) : type === "lesson" ? (
    <LessonDoodle size={size} />
  ) : (
    <ReferenceDoodle size={size} />
  );
}

/** Days since the page was last confirmed, or null when it never was. */
function age(page: PageItem, today: string): number | null {
  return page.verified ? daysBetween(page.verified, today) : null;
}

function isStale(page: PageItem, today: string): boolean {
  return (age(page, today) ?? 0) > STALE_DAYS;
}

interface Filters {
  readonly words: string;
  readonly type: "all" | (typeof TYPES)[number];
  readonly tag: string | null;
  readonly deprecated: boolean;
}

const noFilters: Filters = { words: "", type: "all", tag: null, deprecated: false };

function matches(page: PageItem, filters: Filters): boolean {
  const words = filters.words.trim().toLowerCase();
  return (
    (filters.deprecated || !page.deprecated) &&
    (filters.type === "all" || page.type === filters.type) &&
    (filters.tag === null || page.tags.includes(filters.tag)) &&
    (words === "" ||
      page.title.toLowerCase().includes(words) ||
      page.slug.includes(words) ||
      page.tags.some((tag) => tag.toLowerCase().includes(words)))
  );
}

/** Tags by how many pages carry them, most first. */
function tagsOf(pages: readonly PageItem[]): string[] {
  const counts = new Map<string, number>();
  for (const tag of pages.flatMap((page) => page.tags)) {
    counts.set(tag, (counts.get(tag) ?? 0) + 1);
  }
  return [...counts].sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0])).map(([tag]) => tag);
}

const FEW_TAGS = 10;

function FilterBar({
  pages,
  filters,
  onChange,
}: {
  readonly pages: readonly PageItem[];
  readonly filters: Filters;
  readonly onChange: (filters: Filters) => void;
}) {
  const [allTags, setAllTags] = useState(false);
  const tags = tagsOf(pages);
  const shown = allTags ? tags : tags.slice(0, FEW_TAGS);
  if (filters.tag !== null && !shown.includes(filters.tag)) {
    shown.push(filters.tag);
  }
  return (
    <div className="flex flex-col gap-3.5">
      <label className="flex min-h-11 items-center gap-2 rounded-sketch border-pen border-pencil bg-sheet px-3.5 text-ink-muted focus-within:border-forest">
        <SearchDoodle />
        <span className="sr-only">{copy.memory.filter}</span>
        <input
          type="search"
          value={filters.words}
          placeholder={copy.memory.filterHint}
          onChange={(event) => onChange({ ...filters, words: event.target.value })}
          className="w-full min-w-0 border-0 bg-transparent text-[15px] text-ink outline-none placeholder:text-ink-muted"
        />
      </label>
      <Segmented
        label={text.typeFilter}
        value={filters.type}
        options={[
          { value: "all", label: text.allTypes },
          ...TYPES.map((type) => ({ value: type, label: text.types[type] ?? type })),
        ]}
        onChange={(type) => onChange({ ...filters, type })}
      />
      {tags.length > 0 && (
        <div role="group" aria-label={text.tagFilter} className="flex flex-wrap items-center gap-1.5">
          {shown.map((tag) => (
            <Chip
              key={tag}
              picked={filters.tag === tag}
              onClick={() => onChange({ ...filters, tag: filters.tag === tag ? null : tag })}
            >
              {tag}
            </Chip>
          ))}
          {tags.length > FEW_TAGS && (
            <TextButton onClick={() => setAllTags(!allTags)} className="ml-1">
              {allTags ? "−" : `+${tags.length - FEW_TAGS}`}
            </TextButton>
          )}
        </div>
      )}
      <label className="flex items-center gap-2.5 text-sm text-ink-soft">
        <Switch
          checked={filters.deprecated}
          label={text.showDeprecated}
          onChange={(deprecated) => onChange({ ...filters, deprecated })}
        />
        <span aria-hidden="true">{text.showDeprecated}</span>
      </label>
    </div>
  );
}

function VerifiedNote({ page, today }: { readonly page: PageItem; readonly today: string }) {
  const verified = page.verified ? dayOf(page.verified) : null;
  const todayYear = dayOf(today).getFullYear();
  return (
    <span className="text-[12.5px] text-ink-muted tabular-nums">
      {verified === null ? text.neverVerified : text.verified(verified, todayYear)}
    </span>
  );
}

function PageRow({
  page,
  today,
  steps,
  preview,
}: {
  readonly page: PageItem;
  readonly today: string;
  readonly steps: number | undefined;
  readonly preview: boolean;
}) {
  return (
    <NavLink to={pagePath(page.slug)} state={steps} className={`${ROW} ${preview ? PREVIEW_ROW : ""}`}>
      <span className="flex items-start gap-2.5">
        <span className="mt-0.5 flex-none">
          <TypeIcon type={page.type} size={16} />
        </span>
        <span className="min-w-0 flex-1">
          <span
            className={`block leading-snug font-medium [overflow-wrap:anywhere] ${page.deprecated ? "text-ink-muted line-through decoration-rust-line" : ""}`}
          >
            {page.title}
          </span>
          <span className="mt-1 flex flex-wrap items-center gap-x-2.5 gap-y-1">
            <VerifiedNote page={page} today={today} />
            {page.tags.slice(0, 3).map((tag) => (
              <span key={tag} className="text-[12.5px] text-forest">
                #{tag}
              </span>
            ))}
            {page.deprecated ? (
              <Stamp tone="rust" size="sm">
                {text.deprecated}
              </Stamp>
            ) : (
              isStale(page, today) && (
                <Stamp tone="amber" size="sm">
                  {text.stale}
                </Stamp>
              )
            )}
          </span>
        </span>
      </span>
    </NavLink>
  );
}

function sortPages(pages: readonly PageItem[]): PageItem[] {
  return [...pages].sort(
    (a, b) => (b.verified ?? "").localeCompare(a.verified ?? "") || a.title.localeCompare(b.title),
  );
}

function PageList({
  pages,
  shown,
  filters,
  onChange,
  today,
  previewSlug,
}: {
  readonly pages: readonly PageItem[];
  readonly shown: readonly PageItem[];
  readonly filters: Filters;
  readonly onChange: (filters: Filters) => void;
  readonly today: string;
  readonly previewSlug: string | null;
}) {
  const currentSlug = useParams().slug;
  const steps = useStepsToList(currentSlug !== undefined);
  const total = pages.filter((page) => filters.deprecated || !page.deprecated).length;
  return (
    <div className="flex flex-col gap-5">
      <FilterBar pages={pages} filters={filters} onChange={onChange} />
      <p className="m-0 px-1 text-[13px] text-ink-muted">{text.count(shown.length, total)}</p>
      {shown.length === 0 ? (
        <div className="flex flex-col items-start gap-3 px-1">
          <p className="m-0 font-hand text-2xl text-ink-soft">{text.noMatch}</p>
          <TextButton onClick={() => onChange(noFilters)}>{copy.memory.clearFilters}</TextButton>
        </div>
      ) : (
        <nav aria-label={copy.memory.tabs.pages}>
          <ul className={`${LIST} [--mark:--page-row]`}>
            {/* Rows a filter takes away fade at once; the rest slide up to close the gap. */}
            <AnimatePresence initial={false} mode="popLayout">
              {shown.map((page) => (
                <motion.li
                  key={page.slug}
                  layout="position"
                  initial={{ opacity: 0, y: 6 }}
                  animate={{ opacity: 1, y: 0 }}
                  exit={{ opacity: 0, scale: 0.97, transition: { duration: 0.14 } }}
                  transition={{ type: "spring", duration: 0.4, bounce: 0.18 }}
                >
                  <PageRow
                    page={page}
                    today={today}
                    steps={steps}
                    preview={currentSlug === undefined && page.slug === previewSlug}
                  />
                </motion.li>
              ))}
            </AnimatePresence>
          </ul>
        </nav>
      )}
    </div>
  );
}

const subjectKinds = ["new", "update", "corroborate", "supersede"] as const;

function subjectOf(subject: string): string {
  for (const kind of subjectKinds) {
    if (subject.startsWith(`page: ${kind} `)) {
      return text.subjects[kind] ?? subject;
    }
  }
  return subject.startsWith("manual: ") ? (text.subjects.manual ?? subject) : subject;
}

function RevisionRow({ revision }: { readonly revision: Revision }) {
  const [open, setOpen] = useState(false);
  const added = revision.lines.filter((line) => line.kind === "added").length;
  const removed = revision.lines.filter((line) => line.kind === "removed").length;
  return (
    <li className="border-b border-dashed border-pencil-soft last:border-b-0">
      <button
        type="button"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
        className="flex w-full cursor-pointer flex-wrap items-baseline gap-x-3 border-0 bg-transparent px-1 py-2.5 text-left text-[15px] hover:bg-sheet/60"
      >
        <span className="w-24 flex-none text-sm text-ink-muted tabular-nums">{revision.date}</span>
        <span className="min-w-0 flex-1 text-ink">{subjectOf(revision.subject)}</span>
        <span className="text-[13px] tabular-nums">
          <span className="text-forest">+{added}</span> <span className="text-rust">−{removed}</span>
        </span>
      </button>
      <Unfold open={open}>
        {revision.lines.length === 0 ? (
          <p className="m-0 px-1 pb-3 text-sm text-ink-muted">{text.unchanged}</p>
        ) : (
          <pre className="m-0 mb-3 overflow-x-auto rounded-sketch-soft border-pen border-pencil-soft bg-sheet py-2 text-[12.5px] leading-relaxed">
            {revision.lines.map((line, i) =>
              line.kind === "gap" ? (
                <span key={i} className="block px-3 text-ink-muted" aria-hidden="true">
                  ⋯
                </span>
              ) : (
                <span
                  key={i}
                  className={`block px-3 whitespace-pre-wrap ${line.kind === "added" ? "bg-forest-wash text-forest-deep" : line.kind === "removed" ? "bg-rust-paper text-rust line-through decoration-rust-line/70" : "text-ink-muted"}`}
                >
                  <span aria-hidden="true" className="mr-2 inline-block w-2 select-none">
                    {line.kind === "added" ? "+" : line.kind === "removed" ? "−" : " "}
                  </span>
                  {line.kind === "added" && <span className="sr-only">+</span>}
                  {line.kind === "removed" && <span className="sr-only">−</span>}
                  {line.text || " "}
                </span>
              ),
            )}
          </pre>
        )}
      </Unfold>
    </li>
  );
}

function History({ slug }: { readonly slug: string }) {
  const [open, setOpen] = useState(false);
  const history = usePageHistory(slug, open);
  const revisions = history.data === undefined ? [] : parseHistory(history.data);
  return (
    <section className="mt-12">
      <h3 className="m-0">
        <button
          type="button"
          aria-expanded={open}
          onClick={() => setOpen(!open)}
          className="flex cursor-pointer items-center gap-2.5 border-0 bg-transparent p-0 font-serif text-lg font-semibold text-ink"
        >
          {text.history}
          <ChevronDoodle
            size={14}
            className={`text-ink-muted transition-transform motion-reduce:transition-none ${open ? "rotate-180" : ""}`}
          />
        </button>
      </h3>
      <Unfold open={open}>
        <div className="pt-3">
          {history.isError ? (
            <p className="m-0 text-sm text-amber-ink">{text.historyFailed(history.error.message)}</p>
          ) : history.data === undefined ? (
            <p className="m-0 text-sm text-ink-muted">{text.historyLoading}</p>
          ) : revisions.length === 0 ? (
            <p className="m-0 text-sm text-ink-muted">{text.historyEmpty}</p>
          ) : (
            <ol className="m-0 list-none p-0">
              {revisions.map((revision) => (
                <RevisionRow key={revision.hash} revision={revision} />
              ))}
            </ol>
          )}
        </div>
      </Unfold>
    </section>
  );
}

function PageLinks({
  label,
  slugs,
  pages,
}: {
  readonly label: string;
  readonly slugs: readonly string[];
  readonly pages: ReadonlyMap<string, PageItem>;
}) {
  return (
    <p className="m-0 flex flex-wrap items-center gap-x-3 gap-y-1">
      <span>{label}</span>
      {slugs.map((slug) => (
        <Link
          key={slug}
          to={pagePath(slug)}
          className="font-medium text-forest underline decoration-forest-mist underline-offset-3"
        >
          {pages.get(slug)?.title ?? slug}
        </Link>
      ))}
    </p>
  );
}

function Stale({
  page,
  days,
  onConfirmed,
}: {
  readonly page: PageItem;
  readonly days: number;
  readonly onConfirmed: () => void;
}) {
  const corroborate = useCorroborate(page.slug);
  return (
    <PaperCard tone="warn" fasten="pin" className="mt-8">
      <div className="flex flex-wrap items-center gap-x-5 gap-y-3">
        <Stamp tone="amber">{text.stale}</Stamp>
        <p className="m-0 min-w-0 flex-[1_1_16rem] text-[15px] text-ink-soft">{text.staleWhy(days)}</p>
        <SketchButton
          size="sm"
          disabled={corroborate.isPending}
          onClick={(event) => {
            const point = elementPoint(event.currentTarget);
            corroborate.mutate(undefined, {
              onSuccess: () => {
                emitInkDrop("forest", point);
                onConfirmed();
              },
            });
          }}
        >
          {corroborate.isPending ? text.confirming : text.stillHolds}
        </SketchButton>
      </div>
      {corroborate.isError && (
        <p role="alert" className="mt-3 mb-0 text-sm text-rust">
          {text.confirmFailed(corroborate.error.message)}
        </p>
      )}
    </PaperCard>
  );
}

function Detail({
  slug,
  pages,
  today,
}: {
  readonly slug: string;
  readonly pages: ReadonlyMap<string, PageItem>;
  readonly today: string;
}) {
  const doc = usePage(slug);
  const item = pages.get(slug);
  const [confirmed, setConfirmed] = useState(false);
  const days = item ? age(item, today) : null;
  const pagePatina = item?.deprecated ? 0.38 : days !== null && days > STALE_DAYS ? 0.26 : 0;
  useEffect(() => {
    setPaperAge(pagePatina);
    return () => setPaperAge(0);
  }, [pagePatina]);
  if ((doc.error instanceof ApiError && doc.error.status === 404) || (doc.data && !item)) {
    return (
      <EmptyState
        picture={<TeacupDoodle />}
        message={text.notFound(slug)}
        action={
          // Narrower, the detail's own way back already stands above it.
          <Link to={memoryPaths.pages} className="hidden text-forest lg:inline">
            {copy.memory.back}
          </Link>
        }
      />
    );
  }
  const replacedBy = [...pages.values()].filter((page) => page.supersedes.includes(slug)).map((page) => page.slug);
  return (
    <Loaded query={doc}>
      {(reply) =>
        item && (
          <article key={slug} className="pen-enter max-w-[46rem]">
            <p className="m-0 flex items-center gap-2 text-sm text-ink-muted">
              <TypeIcon type={item.type} size={16} />
              {(item.type && text.types[item.type]) ?? item.type}
            </p>
            <h2
              className={`mt-2 mb-0 font-serif text-3xl leading-tight font-semibold [overflow-wrap:anywhere] desk:text-[34px] ${item.deprecated ? "text-ink-muted line-through decoration-rust-line decoration-2" : ""}`}
            >
              {item.title}
            </h2>
            <div className="mt-3.5 flex flex-wrap items-center gap-x-3 gap-y-2 text-sm">
              {item.deprecated && <Stamp tone="rust">{text.deprecated}</Stamp>}
              <VerifiedNote page={item} today={today} />
              {item.tags.map((tag) => (
                <span key={tag} className="text-[13px] text-forest">
                  #{tag}
                </span>
              ))}
            </div>
            {(item.deprecated || item.supersedes.length > 0) && (
              <div className="mt-6 flex flex-col gap-2 text-[15px] text-ink-soft">
                {item.deprecated &&
                  (replacedBy.length > 0 ? (
                    <PageLinks label={text.replacedBy} slugs={replacedBy} pages={pages} />
                  ) : (
                    <p className="m-0">{text.deprecatedNoReplacement}</p>
                  ))}
                {item.supersedes.length > 0 && (
                  <PageLinks label={text.replaces} slugs={item.supersedes} pages={pages} />
                )}
              </div>
            )}
            <AnimatePresence initial={false}>
              {!item.deprecated && days !== null && days > STALE_DAYS && (
                <motion.div key="stale" exit={{ opacity: 0, height: 0, transition: { duration: 0.25 } }}>
                  <Stale page={item} days={days} onConfirmed={() => setConfirmed(true)} />
                </motion.div>
              )}
            </AnimatePresence>
            {confirmed && days !== null && days <= STALE_DAYS && (
              <p role="status" className="mt-6 mb-0 flex items-center gap-2 text-[15px] text-forest">
                <DoneDoodle drawn />
                {text.confirmed}
              </p>
            )}
            <Prose text={pageBody(reply.text)} pages={titlesOf([...pages.values()])} className="mt-9" />
            <History slug={slug} />
          </article>
        )
      }
    </Loaded>
  );
}

/** The pages, filtered and sorted by when each was last confirmed; one picked is read in full beside them. */
export function PagesView() {
  const { slug } = useParams();
  const list = usePages();
  const [filters, setFilters] = useState(noFilters);
  const today = dateKey(new Date());
  return (
    <Loaded query={list}>
      {(reply) => {
        if (reply.pages.length === 0 && slug === undefined) {
          return <EmptyState picture={<TeacupDoodle />} message={text.empty} />;
        }
        const pageMap = new Map(reply.pages.map((page) => [page.slug, page]));
        const shown = sortPages(reply.pages.filter((page) => matches(page, filters)));
        const first = shown[0] ?? null;
        return (
          <ListAndDetail
            list={
              <PageList
                pages={reply.pages}
                shown={shown}
                filters={filters}
                onChange={setFilters}
                today={today}
                previewSlug={first?.slug ?? null}
              />
            }
            detail={slug === undefined ? null : <Detail key={slug} slug={slug} today={today} pages={pageMap} />}
            preview={
              first === null ? null : <Detail key={first.slug} slug={first.slug} today={today} pages={pageMap} />
            }
            activeKey={slug}
            backTo={memoryPaths.pages}
            empty={<PickOne message={text.pick} />}
          />
        );
      }}
    </Loaded>
  );
}
