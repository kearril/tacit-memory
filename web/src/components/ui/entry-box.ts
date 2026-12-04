import { cva } from "class-variance-authority";

const entryBox = cva("rounded-md border-(length:--tk-border-thin) border-dashed px-md py-sm", {
  variants: {
    tone: {
      quiet: "border-ink-muted/40",
      lit: "border-accent bg-accent-soft/40",
      warning: "border-warning bg-warning-soft",
      accent: "border-accent/50",
    },
  },
  defaultVariants: {
    tone: "quiet",
  },
});

export { entryBox };
