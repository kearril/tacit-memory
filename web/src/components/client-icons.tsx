import { type ReactNode, useId } from "react";
import { marks } from "./client-marks";
import { PencilDoodle } from "./doodles";

// The clients' own marks. In their brand colours they sit in hand-drawn sticker frames; in the timeline they are drawn
// in the text's colour, small, so they read as labels rather than logos.

type Tone = "brand" | "mono";
// Oh My Pi has no mark in the icon set; this one is drawn here.
const OMP = "M3 4.5h18v3.5h-4.5V21H13V8H9.5v9H6V8H3z";

function OmpIcon({ tone, size }: { readonly tone: Tone; readonly size: number }) {
  const gradient = useId();
  const mono = tone === "mono";
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 24 24" className="flex-none">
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
    </svg>
  );
}

/** A client's mark, or `fallback` (nothing by default) for a client without one: the name beside it is enough. */
export function ClientIcon({
  client,
  tone,
  size = 16,
  fallback = null,
}: {
  readonly client: string;
  readonly tone: Tone;
  readonly size?: number;
  readonly fallback?: ReactNode;
}) {
  if (client === "omp") {
    return <OmpIcon tone={tone} size={size} />;
  }
  const mark = marks[client];
  if (mark === undefined) {
    return fallback;
  }
  if (tone === "brand") {
    return <img src={mark} alt="" width={size} height={size} draggable={false} className="flex-none" />;
  }
  // The mark's shape, filled with the text's colour.
  return (
    <span
      aria-hidden="true"
      className="inline-block flex-none bg-current mask-contain mask-center mask-no-repeat"
      style={{ width: size, height: size, maskImage: `url("${mark}")` }}
    />
  );
}

/** A client's mark in a small hand-drawn frame, as it stands in lists of clients; a pencil for one without a mark. */
export function ClientSticker({ client, size = 18 }: { readonly client: string; readonly size?: number }) {
  return (
    <span className="grid size-8.5 flex-none place-items-center rounded-sketch border-pen border-pencil bg-sheet text-forest">
      <ClientIcon client={client} tone="brand" size={size} fallback={<PencilDoodle />} />
    </span>
  );
}
