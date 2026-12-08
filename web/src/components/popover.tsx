import { type KeyboardEvent, type ReactNode, type RefObject, type ToggleEvent, useEffect, useId, useRef } from "react";
import { DotsDoodle, InfoDoodle } from "./doodles";

// Things that open over the page: a tip on hover or focus, a bubble or a menu on a click. All of them are the browser's
// own popovers, so the top layer, Escape and (for bubbles and menus) a click outside come from the browser; what is
// added here is placing them beside what opened them and handing focus back when they close.

type Align = "start" | "center" | "end";

const GAP = 8;
const MARGIN = 8;

/**
 * Puts the popover under the anchor (above it when there is no room below), kept inside the window; one taller than
 * the window scrolls within it.
 */
function place(popover: HTMLElement, anchor: HTMLElement, align: Align, above: boolean) {
  const at = anchor.getBoundingClientRect();
  const room = window.innerHeight - 2 * MARGIN;
  popover.style.maxHeight = `${room}px`;
  popover.style.overflowY = popover.scrollHeight > room ? "auto" : "";
  // The layout size, not the drawn one: while the popover scales in, its drawn box is smaller than it will be.
  const size = { width: popover.offsetWidth, height: popover.offsetHeight };
  const below = at.bottom + GAP;
  const over = at.top - GAP - size.height;
  const roomBelow = below + size.height <= window.innerHeight - MARGIN;
  const top = above ? (over >= MARGIN ? over : below) : roomBelow || over < MARGIN ? below : over;
  const wanted =
    align === "start" ? at.left : align === "end" ? at.right - size.width : at.left + at.width / 2 - size.width / 2;
  const left = Math.min(Math.max(wanted, MARGIN), window.innerWidth - size.width - MARGIN);
  // With room on neither side, it covers the anchor rather than run off the window.
  popover.style.top = `${Math.max(Math.min(top, window.innerHeight - MARGIN - size.height), MARGIN)}px`;
  popover.style.left = `${Math.max(left, MARGIN)}px`;
}

/**
 * Keeps an open popover beside its anchor while the page scrolls or the window changes size, and, when it closes with
 * focus inside it, returns focus to the anchor.
 */
function usePlacement(
  popover: RefObject<HTMLElement | null>,
  anchor: RefObject<HTMLElement | null>,
  align: Align,
  above = false,
  focusFirst?: string,
) {
  const stop = useRef<(() => void) | null>(null);
  useEffect(() => () => stop.current?.(), []);
  return (event: ToggleEvent<HTMLElement>) => {
    const panel = popover.current;
    const opener = anchor.current;
    if (!panel || !opener) {
      return;
    }
    stop.current?.();
    stop.current = null;
    if (event.newState === "open") {
      const follow = () => place(panel, opener, align, above);
      follow();
      window.addEventListener("scroll", follow, true);
      window.addEventListener("resize", follow);
      stop.current = () => {
        window.removeEventListener("scroll", follow, true);
        window.removeEventListener("resize", follow);
      };
      if (focusFirst) {
        panel.querySelector<HTMLElement>(focusFirst)?.focus();
      }
    } else if (panel.contains(document.activeElement) || document.activeElement === document.body) {
      opener.focus();
    }
  };
}

const POPOVER = "pen-popover fixed inset-auto m-0 overflow-visible p-0";

/**
 * A small note that appears while its trigger is pointed at or focused. The trigger is a button, named by `name`
 * (the note describes it) or, without a name, by the note itself, such as a status mark. `className` styles the
 * trigger and, when given, its colour.
 */
export function Tip({
  text,
  name,
  children,
  className = "",
}: {
  readonly text: string;
  readonly name?: string;
  readonly children?: ReactNode;
  readonly className?: string;
}) {
  const id = useId();
  const tip = useRef<HTMLSpanElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const onToggle = usePlacement(tip, trigger, "center", true);
  const show = () => {
    if (!tip.current?.matches(":popover-open")) {
      tip.current?.showPopover();
    }
  };
  const hide = () => {
    if (tip.current?.matches(":popover-open")) {
      tip.current.hidePopover();
    }
  };
  return (
    <>
      <button
        ref={trigger}
        type="button"
        aria-label={name ?? text}
        aria-describedby={name ? id : undefined}
        onPointerEnter={show}
        onPointerLeave={hide}
        onFocus={show}
        onBlur={hide}
        onKeyDown={(event) => event.key === "Escape" && hide()}
        className={`inline-grid min-h-6 min-w-6 flex-none cursor-help place-items-center rounded-full ${className || "text-ink-muted"}`}
      >
        {children ?? <InfoDoodle />}
      </button>
      <span
        ref={tip}
        id={id}
        role="tooltip"
        popover="manual"
        onToggle={onToggle}
        className={`${POPOVER} pointer-events-none max-w-66 rounded-sketch-soft bg-ink px-3.5 py-2.5 text-[13px] leading-relaxed text-paper shadow-[2px_3px_0_var(--color-pencil-soft)]`}
      >
        {text}
      </span>
    </>
  );
}

/**
 * A button that opens a bubble on paper beside it, which can hold fields and buttons. `children` draws the bubble and
 * is handed a way to close it. Focus moves to the first field or button in the bubble.
 */
export function Bubble({
  label,
  buttonClassName = "",
  align = "start",
  className = "",
  children,
}: {
  readonly label: ReactNode;
  readonly buttonClassName?: string;
  readonly align?: Align;
  readonly className?: string;
  readonly children: (close: () => void) => ReactNode;
}) {
  const id = useId();
  const panel = useRef<HTMLDivElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const onToggle = usePlacement(panel, trigger, align, false, "input, select, button, [href]");
  return (
    <>
      <button ref={trigger} type="button" popoverTarget={id} className={buttonClassName}>
        {label}
      </button>
      <div
        ref={panel}
        id={id}
        popover="auto"
        onToggle={onToggle}
        className={`${POPOVER} rounded-sketch-soft border-pen border-ink-muted bg-sheet p-4 text-ink shadow-[3px_4px_0_var(--color-pencil-soft)] ${className}`}
      >
        {/* By its id, not its ref: react-hooks/refs flags a function that reads a ref when it is passed during render. */}
        {children(() => document.getElementById(id)?.hidePopover())}
      </div>
    </>
  );
}

export interface MenuItem {
  readonly label: string;
  readonly icon: ReactNode;
  readonly onSelect: () => void;
  readonly tone?: "plain" | "danger";
  readonly disabled?: boolean;
}

function moveFocus(event: KeyboardEvent<HTMLDivElement>) {
  const items = [...event.currentTarget.querySelectorAll<HTMLElement>('[role="menuitem"]:not([disabled])')];
  const at = items.indexOf(document.activeElement as HTMLElement);
  const next =
    event.key === "ArrowDown"
      ? items[(at + 1) % items.length]
      : event.key === "ArrowUp"
        ? items[(at - 1 + items.length) % items.length]
        : event.key === "Home"
          ? items[0]
          : event.key === "End"
            ? items.at(-1)
            : undefined;
  if (next) {
    event.preventDefault();
    next.focus();
  }
}

/** The ⋯ button and its short menu of actions; arrow keys move between them. */
export function MoreMenu({ label, items }: { readonly label: string; readonly items: readonly MenuItem[] }) {
  const id = useId();
  const menu = useRef<HTMLDivElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const onToggle = usePlacement(menu, trigger, "end", false, '[role="menuitem"]:not([disabled])');
  return (
    <>
      <button
        ref={trigger}
        type="button"
        popoverTarget={id}
        aria-label={label}
        aria-haspopup="menu"
        className="grid size-9 flex-none cursor-pointer place-items-center rounded-full text-ink-soft transition-[background-color,scale] duration-150 hover:bg-forest-wash active:scale-90 motion-reduce:transition-none"
      >
        <DotsDoodle />
      </button>
      <div
        ref={menu}
        id={id}
        role="menu"
        aria-label={label}
        popover="auto"
        onToggle={onToggle}
        onKeyDown={moveFocus}
        className={`${POPOVER} min-w-36 rounded-sketch-soft border-pen border-ink-muted bg-sheet p-1.5 shadow-[3px_4px_0_var(--color-pencil-soft)]`}
      >
        {items.map((item) => (
          <button
            key={item.label}
            type="button"
            role="menuitem"
            disabled={item.disabled}
            onClick={() => {
              menu.current?.hidePopover();
              item.onSelect();
            }}
            className={`flex w-full cursor-pointer items-center gap-2.5 rounded-lg px-3 py-2 text-left text-[15px] hover:bg-paper focus-visible:bg-paper disabled:cursor-default disabled:opacity-50 ${item.tone === "danger" ? "text-rust" : "text-ink"}`}
          >
            {item.icon}
            {item.label}
          </button>
        ))}
      </div>
    </>
  );
}
