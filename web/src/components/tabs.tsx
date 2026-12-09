import type { CSSProperties, ReactNode } from "react";
import { Link, NavLink } from "react-router";

interface TabItem {
  readonly to: string;
  readonly label: string;
  /** Current only on exactly this path, not the paths under it. */
  readonly end?: boolean;
  /** Whether the tab is current; by default, when the path is `to` or under it. */
  readonly current?: boolean;
  /** Something beside the label, such as a count. */
  readonly extra?: ReactNode;
}

const LOOK =
  "relative py-1.5 text-[17px] text-ink-soft no-underline transition-colors aria-[current=page]:font-medium aria-[current=page]:text-ink not-supports-[anchor-name:--a]:aria-[current=page]:underline motion-reduce:transition-none";

/**
 * A page's parts beside its heading, each with its own address; a pen line under the current one slides to the next.
 * `mark` names the line's anchor and must differ between tab strips on one page.
 */
export function PageTabs({
  label,
  mark,
  items,
}: {
  readonly label: string;
  readonly mark: string;
  readonly items: readonly TabItem[];
}) {
  return (
    <nav
      aria-label={label}
      style={{ "--mark": mark } as CSSProperties}
      className="slide-mark flex flex-wrap gap-x-7 gap-y-1 [--mark-y:6px] before:top-auto before:h-[3px] before:rounded-full before:bg-forest"
    >
      {items.map((item) =>
        item.current === undefined ? (
          <NavLink key={item.to} to={item.to} end={item.end} className={LOOK}>
            {item.label}
            {item.extra}
          </NavLink>
        ) : (
          <Link key={item.to} to={item.to} aria-current={item.current ? "page" : undefined} className={LOOK}>
            {item.label}
            {item.extra}
          </Link>
        ),
      )}
    </nav>
  );
}
