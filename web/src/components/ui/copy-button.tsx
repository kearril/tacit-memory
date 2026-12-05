import { cn } from "cn";
import { Check, Copy } from "lucide-react";
import { useCopy } from "./copy-text";

function CopyButton({
  value,
  label,
  copiedMessage,
  className,
}: {
  value: string;
  label: string;
  copiedMessage: string;
  className?: string;
}) {
  const { copied, copy } = useCopy();
  const Icon = copied ? Check : Copy;
  return (
    <button
      type="button"
      aria-label={label}
      title={label}
      onClick={() => void copy(value, copiedMessage)}
      className={cn(
        "grid size-(--tk-size-icon-tile) shrink-0 cursor-pointer place-items-center rounded-sm text-ink-muted outline-none hover:bg-surface-raised hover:text-ink focus-visible:ring-(length:--tk-border-thick) focus-visible:ring-accent",
        copied && "text-success hover:text-success",
        className,
      )}
    >
      <Icon aria-hidden className="size-(--tk-font-size-sm)" />
    </button>
  );
}

export { CopyButton };
