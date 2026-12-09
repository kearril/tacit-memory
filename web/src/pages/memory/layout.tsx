import type { UseQueryResult } from "@tanstack/react-query";
import { motion, useReducedMotion } from "motion/react";
import type { ReactNode } from "react";
import { Link, useLocation, useNavigate } from "react-router";
import { ChevronDoodle, SpinnerDoodle, TeacupDoodle } from "../../components/doodles";
import { SketchButton } from "../../components/pen";
import { PenScroll } from "../../components/pen-scroll";
import { copy } from "../../copy";

const text = copy.memory;

/**
 * A list beside what is picked from it. Wide enough, the list stands in a column of its own that keeps its place as
 * the page scrolls; narrower, the page shows the list until something is picked, then only that, with a way back.
 */
export function ListAndDetail({
  list,
  detail,
  backTo,
  empty,
}: {
  readonly list: ReactNode;
  /** What is picked, or null when nothing is. */
  readonly detail: ReactNode;
  readonly backTo: string;
  /** What the wide layout shows beside the list while nothing is picked. */
  readonly empty: ReactNode;
}) {
  const picked = detail !== null;
  return (
    <div className="mt-8 grid items-start gap-x-12 gap-y-6 lg:grid-cols-[minmax(17rem,22rem)_minmax(0,1fr)]">
      <PenScroll
        className={`lg:sticky lg:top-4 ${picked ? "hidden lg:block" : ""}`}
        boxClassName="lg:max-h-[calc(100dvh-2rem)] lg:overflow-y-auto lg:overscroll-contain lg:pr-4 lg:pb-6"
      >
        {list}
      </PenScroll>
      <div className={`min-w-0 ${picked ? "" : "hidden lg:block"}`}>
        {picked ? (
          <>
            <BackLink
              to={backTo}
              className="mb-5 inline-flex items-center gap-1.5 text-sm text-forest no-underline lg:hidden"
            >
              <ChevronDoodle className="rotate-90" />
              {text.back}
            </BackLink>
            {detail}
          </>
        ) : (
          empty
        )}
      </div>
    </div>
  );
}

/**
 * The way back to a list. Opened from that list, it goes back in history, which returns to the list as it was left:
 * scrolled where it was and with what was open still open. Opened from elsewhere, it goes to the list afresh.
 */
export function BackLink({
  to,
  className,
  children,
}: {
  readonly to: string;
  readonly className: string;
  readonly children: ReactNode;
}) {
  const { state } = useLocation();
  const navigate = useNavigate();
  return (
    <Link
      to={to}
      className={className}
      onClick={(event) => {
        if (typeof state === "number") {
          event.preventDefault();
          void navigate(-state);
        }
      }}
    >
      {children}
    </Link>
  );
}

/** The quiet side of the wide layout before anything is picked. */
export function PickOne({ message }: { readonly message: string }) {
  return (
    <div className="flex min-h-80 flex-col items-center justify-center gap-4 text-ink-muted">
      <TeacupDoodle />
      <p className="m-0 font-hand text-3xl text-ink-soft">{message}</p>
    </div>
  );
}

/**
 * What a query holds once it has it; until then a pen going round, and if the read failed, why, with a way to try
 * again. A read that fails after one that worked keeps showing what it had.
 */
export function Loaded<T>({
  query,
  children,
}: {
  readonly query: UseQueryResult<T>;
  readonly children: (data: T) => ReactNode;
}) {
  if (query.data !== undefined) {
    return children(query.data);
  }
  if (query.isError) {
    return (
      <div role="alert" className="flex flex-wrap items-center gap-4 py-6">
        <p className="m-0 [overflow-wrap:anywhere] text-amber-ink">{text.loadFailed(query.error.message)}</p>
        <SketchButton variant="secondary" size="sm" onClick={() => void query.refetch()}>
          {text.retry}
        </SketchButton>
      </div>
    );
  }
  return (
    <p className="flex items-center gap-2.5 py-6 text-ink-muted">
      <SpinnerDoodle />
      <span className="sr-only">{copy.memory.reader.loading}</span>
    </p>
  );
}

/**
 * A heading for a group in a list, with how many it holds, ruled across the list so the groups stand apart; `mark`
 * is a small badge before the label, `toggle` makes it open and close the group.
 */
export function GroupHeading({
  label,
  count,
  mark,
  open,
  onToggle,
}: {
  readonly label: string;
  readonly count: string;
  readonly mark?: ReactNode;
  readonly open?: boolean;
  readonly onToggle?: () => void;
}) {
  const inner = (
    <>
      {mark}
      <span className="font-serif text-[17px] font-semibold text-ink">{label}</span>
      <span className="text-[13px] text-ink-muted">{count}</span>
      <span aria-hidden="true" className="h-px flex-1 border-0 border-t border-dashed border-pencil" />
      {onToggle && (
        <ChevronDoodle
          className={`text-ink-muted transition-transform duration-200 motion-reduce:transition-none ${open ? "rotate-180" : ""}`}
        />
      )}
    </>
  );
  return onToggle ? (
    <h3 className="m-0">
      <button
        type="button"
        aria-expanded={open}
        onClick={onToggle}
        className="flex w-full cursor-pointer items-center gap-2.5 border-0 bg-transparent px-2 py-2 text-left"
      >
        {inner}
      </button>
    </h3>
  ) : (
    <h3 className="m-0 flex items-center gap-2.5 px-2 py-2">{inner}</h3>
  );
}

/** Something that opens below its heading and folds away again, its height eased both ways. */
export function Unfold({ open, children }: { readonly open: boolean; readonly children: ReactNode }) {
  // Motion's own reduced-motion setting leaves height alone; with less motion asked for, it changes at once and only
  // the fade is kept.
  const still = useReducedMotion() === true;
  return (
    <motion.div
      initial={false}
      animate={open ? { height: "auto", opacity: 1 } : { height: 0, opacity: 0 }}
      transition={
        still
          ? { height: { duration: 0 }, opacity: { duration: 0.2 } }
          : { type: "spring", duration: 0.38, bounce: 0.12 }
      }
      className="overflow-hidden"
      // Folded content is out of reach of the keyboard and the screen reader, not only out of sight.
      inert={!open}
    >
      {children}
    </motion.div>
  );
}

/** The look of a row in a list that leads to its detail; the current one is boxed by the list's sliding mark. */
export const ROW =
  "block rounded-sketch-soft border-pen border-transparent px-3 py-2.5 text-ink no-underline transition-colors hover:bg-sheet/70 not-supports-[anchor-name:--a]:aria-[current=page]:border-pencil not-supports-[anchor-name:--a]:aria-[current=page]:bg-sheet motion-reduce:transition-none";

/** A list whose current row the sliding mark boxes; `mark` names the anchor. */
export const LIST =
  "slide-mark m-0 flex list-none flex-col gap-0.5 p-0 before:rounded-sketch-soft before:border-pen before:border-pencil before:bg-sheet before:shadow-[2px_3px_0_var(--color-pencil-soft)]";
