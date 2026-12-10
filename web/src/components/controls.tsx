import { AnimatePresence, motion } from "motion/react";
import { type InputHTMLAttributes, type ReactNode, useId } from "react";
import { MinusDoodle, PlusDoodle } from "./doodles";
import { fieldLook } from "./field-look";

// The notebook's form controls, drawn with the same pen as the rest: a switch, a choice of a few, a slider, a field
// with its label and its problem, a number stepped up and down, and a note that floats at the foot of the page.

/** An on/off switch whose knob springs across. */
export function Switch({
  checked,
  onChange,
  label,
  disabled = false,
}: {
  readonly checked: boolean;
  readonly onChange: (checked: boolean) => void;
  readonly label: string;
  readonly disabled?: boolean;
}) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={`relative h-6.5 w-11.5 flex-none cursor-pointer rounded-[14px_12px_15px_11px] border-pen transition-colors duration-200 disabled:cursor-not-allowed disabled:opacity-50 motion-reduce:transition-none ${checked ? "border-forest-deep bg-forest" : "border-pencil bg-forest-wash"}`}
    >
      <span
        className={`absolute top-[3px] left-[3px] size-4.5 rounded-full border-pen bg-sheet transition-transform duration-300 ease-[cubic-bezier(.3,1.5,.5,1)] motion-reduce:transition-none ${checked ? "translate-x-5 border-forest-deep" : "border-ink-muted"}`}
      />
    </button>
  );
}

/** A choice of a few, side by side; the picked one sits on a pill that slides to it. */
export function Segmented<T extends string>({
  value,
  options,
  onChange,
  label,
}: {
  readonly value: T | undefined;
  readonly options: readonly { readonly value: T; readonly label: string }[];
  readonly onChange: (value: T) => void;
  readonly label: string;
}) {
  const pill = useId();
  const hasPicked = options.some((option) => option.value === value);
  return (
    <div
      role="radiogroup"
      aria-label={label}
      className="inline-flex self-start rounded-sketch border-pen border-pencil bg-sheet p-[3px]"
    >
      {options.map((option, i) => {
        const picked = option.value === value;
        return (
          <button
            key={option.value}
            type="button"
            role="radio"
            aria-checked={picked}
            // As a radio group: one stop for Tab, the arrow keys move the choice.
            tabIndex={picked || (!hasPicked && i === 0) ? 0 : -1}
            onClick={() => onChange(option.value)}
            onKeyDown={(event) => {
              const step = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key];
              if (step === undefined) {
                return;
              }
              event.preventDefault();
              const next = (i + step + options.length) % options.length;
              const option = options[next];
              if (option) {
                onChange(option.value);
                event.currentTarget.parentElement?.querySelectorAll("button")[next]?.focus();
              }
            }}
            className={`relative cursor-pointer px-3.5 py-1.5 text-sm transition-colors duration-200 motion-reduce:transition-none ${picked ? "text-ink-on-forest" : "text-ink-soft"}`}
          >
            {picked && (
              <motion.span
                layoutId={pill}
                transition={{ type: "spring", stiffness: 500, damping: 32 }}
                className="absolute inset-0 rounded-sketch bg-forest"
              />
            )}
            <span className="relative">{option.label}</span>
          </button>
        );
      })}
    </div>
  );
}

/** A slider with words at both ends; `mark` pencils in one value under it, such as the default. */
export function Slider({
  value,
  onChange,
  label,
  low,
  high,
  mark,
  min = 0,
  max = 1,
  step = 0.01,
  disabled = false,
  format = (n) => n.toFixed(2),
}: {
  readonly value: number;
  readonly onChange: (value: number) => void;
  readonly label: string;
  readonly low: string;
  readonly high: string;
  readonly mark?: { readonly value: number; readonly label: string };
  readonly min?: number;
  readonly max?: number;
  readonly step?: number;
  readonly disabled?: boolean;
  readonly format?: (value: number) => string;
}) {
  const markRatio = mark && max > min ? (mark.value - min) / (max - min) : 0;
  return (
    <div className="flex flex-col gap-1.5">
      <input
        type="range"
        min={min}
        max={max}
        step={step}
        value={value}
        disabled={disabled}
        aria-label={label}
        aria-valuetext={format(value)}
        onChange={(event) => onChange(Number(event.currentTarget.value))}
        className="w-full cursor-pointer accent-forest disabled:cursor-not-allowed"
      />
      {mark && (
        // The thumb's centre runs from half a thumb in at one end to half a thumb in at the other: 16px wide.
        <span
          aria-hidden="true"
          style={{ left: `calc(8px + ${markRatio} * (100% - 16px))` }}
          className="relative -mt-1 flex w-fit -translate-x-1/2 flex-col items-center text-[11px] leading-none text-ink-muted"
        >
          <span className="h-1.5 w-px bg-ink-muted" />
          <span className="mt-0.5">{mark.label}</span>
        </span>
      )}
      <div aria-hidden="true" className="flex justify-between text-[13px] text-ink-muted">
        <span>{low}</span>
        <span>{high}</span>
      </div>
    </div>
  );
}

/** What is wrong with a field, under it; shaken once as it appears. */
export function FieldProblem({ id, children }: { readonly id: string; readonly children: ReactNode }) {
  return (
    <span id={id} className="pen-shake flex items-start gap-1.5 text-[13px] text-rust">
      {children}
    </span>
  );
}

/** A labelled text field with what is wrong with it, if anything, beneath. */
export function TextField({
  label,
  problem,
  className = "",
  ...input
}: InputHTMLAttributes<HTMLInputElement> & {
  readonly label: ReactNode;
  readonly problem?: string | null;
}) {
  const id = useId();
  return (
    <div className={`flex min-w-0 flex-col gap-1.5 text-sm text-ink-soft ${className}`}>
      <label htmlFor={`${id}-field`}>{label}</label>
      <input
        {...input}
        id={`${id}-field`}
        aria-invalid={problem ? true : undefined}
        aria-describedby={problem ? `${id}-problem` : undefined}
        className={fieldLook(Boolean(problem))}
      />
      {problem && <FieldProblem id={`${id}-problem`}>{problem}</FieldProblem>}
    </div>
  );
}

/** A whole number stepped down and up between two bounds. */
export function Stepper({
  value,
  min,
  max,
  onChange,
  label,
  less,
  more,
}: {
  readonly value: number;
  readonly min: number;
  readonly max: number;
  readonly onChange: (value: number) => void;
  readonly label: string;
  readonly less: string;
  readonly more: string;
}) {
  const step =
    "grid size-9 cursor-pointer place-items-center rounded-full text-forest transition-[background-color,scale] duration-150 enabled:hover:bg-forest-wash enabled:active:scale-90 disabled:cursor-default disabled:text-pencil-soft motion-reduce:transition-none";
  return (
    <div role="group" aria-label={label} className="flex items-center rounded-sketch border-pen border-pencil bg-sheet">
      <button
        type="button"
        aria-label={less}
        disabled={value <= min}
        onClick={() => onChange(value - 1)}
        className={step}
      >
        <MinusDoodle />
      </button>
      <span aria-live="polite" className="w-9 text-center text-[17px] font-semibold tabular-nums">
        {value}
      </span>
      <button
        type="button"
        aria-label={more}
        disabled={value >= max}
        onClick={() => onChange(value + 1)}
        className={step}
      >
        <PlusDoodle />
      </button>
    </div>
  );
}

/**
 * A note that rises from the foot of the window while `shown`, such as unsaved changes waiting for a decision. On a
 * phone it sits above the bar of pages.
 */
export function FloatingNote({
  shown,
  label,
  children,
}: {
  readonly shown: boolean;
  readonly label: string;
  readonly children: ReactNode;
}) {
  return (
    <AnimatePresence>
      {shown && (
        <motion.div
          role="region"
          aria-label={label}
          initial={{ opacity: 0, y: 32, rotate: -1 }}
          animate={{ opacity: 1, y: 0, rotate: 0 }}
          exit={{ opacity: 0, y: 32 }}
          transition={{ type: "spring", stiffness: 420, damping: 30 }}
          className="fixed inset-x-3 bottom-20 z-30 mx-auto max-w-xl desk:bottom-7"
        >
          <div className="flex flex-wrap items-center gap-x-3.5 gap-y-2 rounded-sketch-soft border-pen border-ink-muted bg-note px-4.5 py-3 shadow-[4px_6px_0_var(--color-pencil-soft)]">
            {children}
          </div>
        </motion.div>
      )}
    </AnimatePresence>
  );
}
