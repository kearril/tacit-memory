/** What a card says by its colour: plain paper, something to see to, something that failed, or good news. */
export type Tone = "plain" | "warn" | "danger" | "ok";

/** The ink of a title written on a card of each tone. */
export const titleInk: Record<Tone, string> = {
  plain: "",
  warn: "text-amber-ink",
  danger: "text-rust",
  ok: "text-forest-deep",
};
