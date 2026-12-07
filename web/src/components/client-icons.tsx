import { useId, type ReactNode } from "react";

// The clients' own marks. In their brand colours they sit in the clients card, each in a hand-drawn sticker frame; in
// the timeline they are drawn in the text's colour, small, so they read as labels rather than logos.

type Tone = "brand" | "mono";

const CLAUDE =
  "M20.998 10.949H24v3.102h-3v3.028h-1.487V20H18v-2.921h-1.487V20H15v-2.921H9V20H7.488v-2.921H6V20H4.487v-2.921H3V14.05H0V10.95h3V5h17.998v5.949zM6 10.949h1.488V8.102H6v2.847zm10.51 0H18V8.102h-1.49v2.847z";
const OMP = "M3 4.5h18v3.5h-4.5V21H13V8H9.5v9H6V8H3z";
const ANTIGRAVITY =
  "M21.751 22.607c1.34 1.005 3.35.335 1.508-1.508C17.73 15.74 18.904 1 12.037 1 5.17 1 6.342 15.74.815 21.1c-2.01 2.009.167 2.511 1.507 1.506 5.192-3.517 4.857-9.714 9.715-9.714 4.857 0 4.522 6.197 9.714 9.715z";

/** A client's mark, or null for a client without one: the name beside it is enough. */
export function ClientIcon({
  client,
  tone,
  size = 16,
}: {
  readonly client: string;
  readonly tone: Tone;
  readonly size?: number;
}) {
  const gradient = useId();
  const mono = tone === "mono";
  const svg = (children: ReactNode) => (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 24 24" className="flex-none">
      {children}
    </svg>
  );
  switch (client) {
    case "claude":
      return svg(<path fillRule="evenodd" d={CLAUDE} className={mono ? "fill-current" : "fill-brand-claude"} />);
    case "omp":
      return svg(
        <>
          {!mono && (
            <defs>
              <linearGradient id={gradient} x1="0" y1="0" x2="1" y2="1">
                <stop offset="0" stopColor="var(--color-brand-omp-start)" />
                <stop offset=".5" stopColor="var(--color-brand-omp-middle)" />
                <stop offset="1" stopColor="var(--color-brand-omp-end)" />
              </linearGradient>
            </defs>
          )}
          <path d={OMP} fill={mono ? "currentColor" : `url(#${gradient})`} />
        </>,
      );
    case "agy":
    case "antigravity":
      return svg(<path d={ANTIGRAVITY} className={mono ? "fill-current" : "fill-brand-antigravity"} />);
    default:
      return null;
  }
}
