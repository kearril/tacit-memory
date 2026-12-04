import { Bot, Check } from "lucide-react";
import type { AgentIcon } from "../lib/agents";

export function AgentLogo({
  icon,
  sound,
  tileClassName = "size-(--tk-size-control) rounded-md",
  glyphClassName = "size-(--tk-font-size-xl)",
}: {
  readonly icon: AgentIcon | null;
  readonly sound?: boolean;
  readonly tileClassName?: string;
  readonly glyphClassName?: string;
}) {
  const glyph = glyphClassName;
  return (
    <span className={`relative grid shrink-0 place-items-center bg-surface-raised text-ink ${tileClassName}`}>
      {icon === null ? (
        <Bot aria-hidden className={glyph} />
      ) : icon.monochrome ? (
        <span
          aria-hidden
          className={`${glyph} bg-current`}
          style={{ mask: `url("${icon.url}") center / contain no-repeat` }}
        />
      ) : (
        <img alt="" src={icon.url} className={glyph} />
      )}
      {sound === undefined ? null : (
        <span
          aria-hidden
          className={`absolute -right-xs -bottom-xs grid size-(--tk-space-md) place-items-center rounded-full border-(length:--tk-border-thick) border-surface text-on-accent ${
            sound ? "bg-success" : "bg-danger"
          }`}
        >
          {sound ? (
            <Check className="size-(--tk-space-sm)" strokeWidth={4} />
          ) : (
            <svg
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth={4}
              strokeLinecap="round"
              className="size-(--tk-space-sm)"
            >
              <path d="M12 5v8M12 19h.01" />
            </svg>
          )}
        </span>
      )}
    </span>
  );
}
