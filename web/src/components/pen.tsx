import { motion, useReducedMotion } from "motion/react";
import type { ButtonHTMLAttributes, ComponentPropsWithRef, CSSProperties, ReactNode } from "react";
import { type Tone, titleInk } from "./tone";

// The pieces of the notebook that hold content, drawn with the one pen. Every page builds from these and the
// doodles; none of them carries words of its own.

// The sheet is filled by its own wobbly outline, so no straight edge shows beyond the drawn one.
const sheetLook: Record<Tone, string> = {
  plain: "fill-sheet stroke-pencil",
  warn: "fill-amber-wash stroke-amber-line",
  danger: "fill-rust-paper stroke-rust-line",
  ok: "fill-forest-wash stroke-forest-mist",
};

/**
 * What holds a card to the page: a strip of washi tape (centred, or towards one side), a paper clip for a card that
 * holds things to look up, such as paths or logs, a pin for news about the service itself, or "none" for a plain sheet.
 */
type Fasten = "tape" | "tape-left" | "tape-right" | "clip" | "pin" | "none";

const tapeAt: Partial<Record<Fasten, string>> = {
  "tape-left": "left-[30%] rotate-3",
  tape: "left-1/2 -rotate-[4deg]",
  "tape-right": "left-[68%] -rotate-2",
};

const pinLook: Record<Tone, string> = {
  plain: "fill-forest",
  warn: "fill-amber",
  danger: "fill-rust",
  ok: "fill-forest",
};

function Fastener({ fasten, tone }: { readonly fasten: Fasten; readonly tone: Tone }) {
  if (fasten === "none") {
    return null;
  }
  const tape = tapeAt[fasten];
  if (tape) {
    return (
      <span
        aria-hidden="true"
        className={`pen-card-fasten absolute -top-[11px] -ml-[calc(var(--tape-width)/2)] h-5 w-(--tape-width) bg-tape ${tape}`}
      />
    );
  }
  if (fasten === "clip") {
    return (
      <svg
        aria-hidden="true"
        width="16"
        height="40"
        viewBox="0 0 16 40"
        className="pen-card-fasten absolute -top-4 right-7 rotate-6 overflow-visible stroke-ink-muted"
      >
        <path
          d="M5 26V9a3 3 0 0 1 6 0v20a5 5 0 0 1-10 0V6a7 7 0 0 1 14 0v22"
          fill="none"
          strokeWidth={1.5}
          strokeLinecap="round"
        />
      </svg>
    );
  }
  return (
    <svg
      aria-hidden="true"
      width="22"
      height="24"
      viewBox="0 0 22 24"
      className="pen-card-fasten absolute -top-3 left-1/2 -ml-[11px] overflow-visible"
    >
      <ellipse cx="13" cy="20" rx="6" ry="2" className="fill-pencil-soft" />
      <path d="M11 12v8" className="stroke-ink-muted" strokeWidth={1.5} strokeLinecap="round" />
      <circle cx="11" cy="8" r="7" className={`${pinLook[tone]} stroke-ink/40`} strokeWidth={1} />
      <circle cx="8.5" cy="5.5" r="1.8" className="fill-sheet/70" />
    </svg>
  );
}

/**
 * A sheet of paper with a wobbly hand-drawn edge, held to the page by `fasten`; `lined` paper has a notebook's margin
 * line 1rem in, so its writing starts past 1.75rem. A card arrives laid down: the sheet spreads from left to right, then what is written on it rises into place and
 * what holds it down is pressed on. A change of tone washes over in place; a card turning to `danger` shakes once.
 */
export function PaperCard({
  tone = "plain",
  fasten = "tape",
  lined = false,
  stretch = false,
  className = "",
  children,
}: {
  readonly tone?: Tone;
  readonly fasten?: Fasten;
  readonly lined?: boolean;
  /** Stretch to fill a grid cell height and let children push actions to the bottom with `mt-auto`. */
  readonly stretch?: boolean;
  readonly className?: string;
  readonly children: ReactNode;
}) {
  return (
    <section
      data-tone={tone}
      className={`pen-card relative isolate px-6 pt-6 pb-5.5 ${stretch ? "flex h-full flex-col" : ""} ${className}`}
    >
      <svg
        aria-hidden="true"
        className="pen-card-sheet pointer-events-none absolute inset-0 -z-10 size-full overflow-visible"
        viewBox="0 0 100 100"
        preserveAspectRatio="none"
      >
        <path
          className={`transition-[fill,stroke] duration-500 motion-reduce:transition-none ${sheetLook[tone]}`}
          d="M.4 1C30-.6 70 .8 99.6 0c.8 30-.4 66 .4 99.4C70 100.8 30 99.2.8 100.4-.4 70 1 32 .4 1z"
          strokeWidth={1.4}
          vectorEffect="non-scaling-stroke"
        />
      </svg>
      {lined && (
        <span aria-hidden="true" className="pen-card-sheet absolute inset-y-2 left-4 -z-10 w-px bg-rust-line/60" />
      )}
      <Fastener fasten={fasten} tone={tone} />
      <div className={`pen-card-body ${stretch ? "flex flex-1 flex-col" : ""}`}>{children}</div>
    </section>
  );
}

const squiggleLook: Record<Tone, string> = {
  plain: "stroke-forest-mist",
  warn: "stroke-amber-line",
  danger: "stroke-rust-line",
  ok: "stroke-forest",
};

/** A wavy hand-drawn underline, placed under a card's heading. */
function Squiggle({ tone = "plain" }: { readonly tone?: Tone }) {
  return (
    <svg aria-hidden="true" width="64" height="8" viewBox="0 0 64 8" className="mt-0.5 mb-3 block">
      <path
        className={`transition-[stroke] duration-500 motion-reduce:transition-none ${squiggleLook[tone]}`}
        d="M2 5c10-3 18 2 28-1s20-1 32 1"
        fill="none"
        strokeWidth={1.6}
        strokeLinecap="round"
      />
    </svg>
  );
}

/** A heading set the notebook's way: the serif face, with a squiggle underneath. */
export function CardHeading({ tone = "plain", children }: { readonly tone?: Tone; readonly children: ReactNode }) {
  return (
    <>
      <h2 className={`m-0 font-serif text-[17px] font-semibold ${titleInk[tone]}`}>{children}</h2>
      <Squiggle tone={tone} />
    </>
  );
}

/** A small label in a hand-drawn box, for structure words such as Must or Defaults. */
export function Tag({
  tone = "amber",
  children,
}: {
  readonly tone?: "amber" | "forest";
  readonly children: ReactNode;
}) {
  const colours =
    tone === "amber" ? "border-amber text-amber-ink bg-amber-wash" : "border-forest text-forest-deep bg-forest-wash";
  return (
    <span className={`mx-0.5 inline-block rounded-sketch border-pen px-2 text-sm leading-relaxed ${colours}`}>
      {children}
    </span>
  );
}

const sketchLook = {
  primary:
    "border-forest-deep bg-forest text-ink-on-forest shadow-[2px_3px_0_var(--color-forest-deep)] enabled:hover:shadow-[3px_4px_0_var(--color-forest-deep)]",
  secondary: "border-ink-muted bg-sheet text-ink enabled:hover:shadow-[2px_3px_0_var(--color-pencil)]",
  danger:
    "border-rust bg-sheet text-rust enabled:hover:bg-rust-wash enabled:hover:shadow-[2px_3px_0_var(--color-rust-line)]",
};

type SketchButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & {
  readonly variant?: keyof typeof sketchLook;
  readonly size?: "md" | "sm";
};

/**
 * A button with uneven hand-drawn corners; the primary one carries an offset marker shadow, the danger one is for what
 * cannot be taken back. `sm` sits in a line of text or a note.
 */
export function SketchButton({
  variant = "primary",
  size = "md",
  className = "",
  type = "button",
  ...rest
}: SketchButtonProps) {
  // Lifted a little off the paper under the pointer, pressed flat into it on a click.
  return (
    <button
      type={type}
      className={`cursor-pointer rounded-sketch border-pen transition-[translate,box-shadow,background-color] duration-150 ease-out enabled:hover:-translate-x-px enabled:hover:-translate-y-px enabled:active:translate-x-0.5 enabled:active:translate-y-0.5 enabled:active:shadow-none disabled:cursor-default motion-reduce:transition-none ${size === "md" ? "min-h-11 px-5 text-[15px]" : "min-h-9 px-3.5 text-sm"} ${sketchLook[variant]} ${className}`}
      {...rest}
    />
  );
}

/**
 * A button that is only words, underlined with a short wavy stroke that the pen draws again under the pointer. For the
 * small ways out beside something: undo, reload, back to the default. `danger` is for one that throws something away.
 */
export function TextButton({
  tone = "plain",
  className = "",
  type = "button",
  children,
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { readonly tone?: "plain" | "danger" }) {
  return (
    <button
      type={type}
      className={`pen-link relative inline-flex cursor-pointer items-center gap-1.5 pb-1 text-sm disabled:cursor-default disabled:opacity-50 ${tone === "danger" ? "text-rust" : "text-forest"} ${className}`}
      {...rest}
    >
      {children}
      <svg
        aria-hidden="true"
        className="pointer-events-none absolute inset-x-0 bottom-0 h-1.5 w-full overflow-visible"
        viewBox="0 0 100 6"
        preserveAspectRatio="none"
      >
        <path
          d="M1 3.5c12-2 22 1.5 33 0s22-2 33 0 21 1.5 32-.5"
          pathLength={1}
          fill="none"
          stroke="currentColor"
          strokeWidth={1.4}
          strokeLinecap="round"
        />
      </svg>
    </button>
  );
}

const iconSize = { sm: "size-6", md: "size-8", lg: "size-9" };

const iconInk = { soft: "text-ink-soft", muted: "text-ink-muted", forest: "text-forest" };

/** A round button holding only a doodle, named by `label`; washed with green under the pointer and pressed in on a click. */
export function IconButton({
  label,
  size = "md",
  ink = "soft",
  className = "",
  type = "button",
  ...rest
}: Omit<ComponentPropsWithRef<"button">, "aria-label"> & {
  readonly label: string;
  readonly size?: keyof typeof iconSize;
  readonly ink?: keyof typeof iconInk;
}) {
  return (
    <button
      type={type}
      aria-label={label}
      className={`grid flex-none cursor-pointer place-items-center rounded-full transition-[background-color,scale] duration-150 enabled:hover:bg-forest-wash enabled:active:scale-90 disabled:cursor-default disabled:opacity-50 motion-reduce:transition-none ${iconSize[size]} ${iconInk[ink]} ${className}`}
      {...rest}
    />
  );
}

/** A loop drawn around something picked, such as a number used as a filter. */
export function Encircle({ tone = "forest" }: { readonly tone?: "forest" | "amber" }) {
  return (
    <svg
      aria-hidden="true"
      className="pen-draw pointer-events-none absolute -top-2 -left-3 h-[calc(100%+16px)] w-[calc(100%+24px)]"
      viewBox="0 0 100 40"
      preserveAspectRatio="none"
    >
      <path
        className={tone === "amber" ? "stroke-amber" : "stroke-forest"}
        d="M60 4C30 1 4 8 3 20c-1 12 30 17 58 16 24-1 37-8 36-18C96 8 74 2 50 4"
        pathLength={1}
        fill="none"
        strokeWidth={2}
        strokeLinecap="round"
        vectorEffect="non-scaling-stroke"
      />
    </svg>
  );
}

/** A quiet page: a picture, a handwritten line and, when there is somewhere to go, a way out. */
export function EmptyState({
  picture,
  message,
  action,
}: {
  readonly picture: ReactNode;
  readonly message: ReactNode;
  readonly action?: ReactNode;
}) {
  return (
    <div className="flex flex-col items-start gap-4.5 pt-10 pl-2">
      {picture}
      <p className="m-0 font-hand text-3xl text-ink-soft">{message}</p>
      {action}
    </div>
  );
}

/** A small note on paper, standing in for the browser's own tooltip. Place it inside a positioned element. */
export function PaperHint({
  className = "",
  style,
  children,
}: {
  readonly className?: string;
  readonly style?: CSSProperties;
  readonly children: string;
}) {
  return (
    <span
      aria-hidden="true"
      style={style}
      className={`pen-hint pointer-events-none absolute z-10 rounded-sketch border-pen border-pencil bg-sheet px-2.5 py-1 text-[13px] whitespace-nowrap text-ink shadow-[1px_2px_0_var(--color-pencil-soft)] ${className}`}
    >
      {children}
    </span>
  );
}

/**
 * A file path in the typewriter face, cut short at its start rather than its end when it does not fit, so the file's
 * own name stays in view. The whole path shows on hover.
 */
export function PathText({ path, className = "" }: { readonly path: string; readonly className?: string }) {
  return (
    <span title={path} className={`min-w-0 truncate text-left font-mono text-[13px] [direction:rtl] ${className}`}>
      {/* Marks that keep the path reading left to right inside the right-to-left box that cuts it. */}
      {`‎${path}‎`}
    </span>
  );
}

const stampLook = {
  forest: "text-forest border-forest",
  amber: "text-amber-ink border-amber",
  rust: "text-rust border-rust",
  pencil: "text-ink-muted border-pencil",
};

/**
 * A rubber stamp pressed onto the page: a word in a double outline, a little askew and a little faded, as ink is.
 * Pressed on with a thump when it first appears.
 */
export function Stamp({
  tone = "forest",
  size = "md",
  className = "",
  children,
}: {
  readonly tone?: keyof typeof stampLook;
  readonly size?: "sm" | "md";
  readonly className?: string;
  readonly children: ReactNode;
}) {
  return (
    <span
      className={`pen-stamp inline-flex flex-none items-center rounded-sketch-soft border-pen font-serif font-semibold whitespace-nowrap opacity-85 outline outline-offset-2 outline-current/35 ${size === "md" ? "-rotate-3 px-2.5 py-0.5 text-sm" : "-rotate-2 px-1.5 text-xs leading-relaxed"} ${stampLook[tone]} ${className}`}
    >
      {children}
    </span>
  );
}

/**
 * How sure something is, from 0 to 1, as a stroke of ink along a faint pencil line, drawn in when it appears. The
 * meaning is in `label`, for those who cannot see the stroke.
 */
export function InkBar({
  value,
  label,
  className = "",
}: {
  readonly value: number;
  readonly label: string;
  readonly className?: string;
}) {
  const end = 2 + Math.max(0.04, Math.min(1, value)) * 96;
  return (
    <span role="img" aria-label={label} title={label} className={`inline-block h-2.5 ${className}`}>
      <svg
        aria-hidden="true"
        className="block size-full overflow-visible"
        viewBox="0 0 100 10"
        preserveAspectRatio="none"
      >
        <path
          className="stroke-pencil-soft"
          d="M2 6c16-1.4 32 .8 48-.4s32-.6 48 .2"
          fill="none"
          strokeWidth={1.2}
          strokeLinecap="round"
          vectorEffect="non-scaling-stroke"
        />
        <g className="pen-draw">
          <path
            className="stroke-forest"
            d={`M2 5.4C${2 + (end - 2) * 0.3} 4.2 ${2 + (end - 2) * 0.6} 6.4 ${end} 4.8`}
            pathLength={1}
            fill="none"
            strokeWidth={4.2}
            strokeLinecap="round"
          />
        </g>
      </svg>
    </span>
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
          : { type: "spring", duration: 0.36, bounce: 0.1 }
      }
      className="overflow-hidden"
      // Folded content is out of reach of the keyboard and the screen reader, not only out of sight.
      inert={!open}
    >
      {children}
    </motion.div>
  );
}

/** A word to pick or put back, such as a tag to filter by; a picked one is inked in. */
export function Chip({
  picked,
  className = "",
  type = "button",
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { readonly picked: boolean }) {
  return (
    <button
      type={type}
      aria-pressed={picked}
      className={`min-h-8 cursor-pointer rounded-sketch-soft border-pen px-2.5 text-[13px] transition-[background-color,color,border-color,scale] duration-150 active:scale-95 motion-reduce:transition-none ${picked ? "border-forest-deep bg-forest text-ink-on-forest" : "border-pencil-soft bg-sheet text-ink-soft hover:border-pencil"} ${className}`}
      {...rest}
    />
  );
}
