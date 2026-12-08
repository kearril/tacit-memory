import type { ButtonHTMLAttributes, CSSProperties, ReactNode } from "react";

// The pieces of the notebook that hold content, drawn with the one pen. Every page builds from these and the
// doodles; none of them carries words of its own.

type Tone = "plain" | "warn";

// The sheet is filled by its own wobbly outline, so no straight edge shows beyond the drawn one.
const sheetLook: Record<Tone, string> = {
  plain: "fill-sheet stroke-pencil",
  warn: "fill-amber-wash stroke-amber-line",
};

/** A sheet of paper with a wobbly hand-drawn edge and a strip of washi tape across its top. */
export function PaperCard({
  tone = "plain",
  tape = "center",
  className = "",
  children,
}: {
  readonly tone?: Tone;
  readonly tape?: "left" | "center" | "right";
  readonly className?: string;
  readonly children: ReactNode;
}) {
  const tapeAt = { left: "left-[30%] rotate-3", center: "left-1/2 -rotate-[4deg]", right: "left-[68%] -rotate-2" }[
    tape
  ];
  return (
    <section className={`relative isolate px-6 pt-6 pb-5.5 ${className}`}>
      <svg
        aria-hidden="true"
        className="pointer-events-none absolute inset-0 -z-10 size-full overflow-visible"
        viewBox="0 0 100 100"
        preserveAspectRatio="none"
      >
        <path
          className={sheetLook[tone]}
          d="M.4 1C30-.6 70 .8 99.6 0c.8 30-.4 66 .4 99.4C70 100.8 30 99.2.8 100.4-.4 70 1 32 .4 1z"
          strokeWidth={1.4}
          vectorEffect="non-scaling-stroke"
        />
      </svg>
      <span
        aria-hidden="true"
        className={`absolute -top-[11px] -ml-[calc(var(--tape-width)/2)] h-5 w-(--tape-width) bg-tape ${tapeAt}`}
      />
      {children}
    </section>
  );
}

/** A wavy hand-drawn underline, placed under a card's heading. */
function Squiggle({ tone = "plain" }: { readonly tone?: Tone }) {
  return (
    <svg aria-hidden="true" width="64" height="8" viewBox="0 0 64 8" className="mt-0.5 mb-3 block">
      <path
        className={tone === "warn" ? "stroke-amber-line" : "stroke-forest-mist"}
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
      <h2 className={`m-0 font-serif text-[17px] font-semibold ${tone === "warn" ? "text-amber-ink" : ""}`}>
        {children}
      </h2>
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

type SketchButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & { readonly variant?: "primary" | "secondary" };

/** A button with uneven hand-drawn corners; the primary one carries an offset marker shadow. */
export function SketchButton({ variant = "primary", className = "", type = "button", ...rest }: SketchButtonProps) {
  // Lifted a little off the paper under the pointer, pressed flat into it on a click.
  const look =
    variant === "primary"
      ? "border-forest-deep bg-forest text-ink-on-forest shadow-[2px_3px_0_var(--color-forest-deep)] enabled:hover:shadow-[3px_4px_0_var(--color-forest-deep)]"
      : "border-ink-muted bg-sheet text-ink enabled:hover:shadow-[2px_3px_0_var(--color-pencil)]";
  return (
    <button
      type={type}
      className={`min-h-11 cursor-pointer rounded-sketch border-pen px-5 text-[15px] transition-[translate,box-shadow] duration-150 ease-out enabled:hover:-translate-x-px enabled:hover:-translate-y-px enabled:active:translate-x-0.5 enabled:active:translate-y-0.5 enabled:active:shadow-none disabled:cursor-default motion-reduce:transition-none ${look} ${className}`}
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
