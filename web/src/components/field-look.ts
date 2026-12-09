const FIELD =
  "min-h-10.5 min-w-0 rounded-sketch-soft border-pen bg-sheet px-3 text-[15px] text-ink transition-[border-color,box-shadow] duration-150 outline-none placeholder:text-ink-muted/70 focus:border-forest focus:shadow-[0_0_0_3px_color-mix(in_srgb,var(--color-forest)_14%,transparent)] motion-reduce:transition-none";

/** The look of a text field, for inputs and selects that are laid out by hand. */
export function fieldLook(problem: boolean): string {
  return `${FIELD} ${problem ? "border-rust bg-rust-wash/40" : "border-pencil"}`;
}
