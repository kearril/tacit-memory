import type { SVGProps } from "react";

// The hand-drawn icons, all with the one pen: round caps, the same stroke width, ink, forest or amber. Every one is
// decorative; the control or text beside it carries the meaning.

type DoodleProps = SVGProps<SVGSVGElement> & { readonly size?: number };

function Doodle({ size = 18, viewBox = "0 0 20 20", children, ...rest }: DoodleProps) {
  return (
    <svg
      aria-hidden="true"
      width={size}
      height={size}
      viewBox={viewBox}
      fill="none"
      stroke="currentColor"
      strokeWidth={1.5}
      strokeLinecap="round"
      strokeLinejoin="round"
      {...rest}
    >
      {children}
    </svg>
  );
}

export function SunDoodle(props: DoodleProps) {
  return (
    <Doodle className="text-amber" {...props}>
      <path
        className="fill-amber-fill"
        d="M10 6.2c2.2-.1 3.9 1.6 3.8 3.8-.1 2.1-1.8 3.7-3.9 3.6-2-.1-3.6-1.8-3.5-3.8.1-2 1.6-3.5 3.6-3.6z"
      />
      <path d="M10 1.8v2M10 16.3v2M1.9 10h2M16.2 10h2M4.3 4.4l1.4 1.4M14.4 14.3l1.3 1.4M4.3 15.7l1.4-1.4M14.3 5.7l1.4-1.4" />
    </Doodle>
  );
}

export function MoonDoodle(props: DoodleProps) {
  return (
    <Doodle className="text-forest" {...props}>
      <path
        className="fill-forest-wash"
        d="M11.5 2.5c-4 .8-6.6 4.8-5.4 8.8 1.2 4 5.6 6 9.4 4.2.8-.4 1.6-1 2.2-1.6-3.8.6-7.2-2-7.6-5.8-.2-2.1.4-4.1 1.4-5.6z"
      />
    </Doodle>
  );
}

export function NotebookDoodle(props: DoodleProps) {
  return (
    <Doodle {...props}>
      <path d="M5.2 2.6c3.4-.3 7-.2 10.4.2.3 4.8.4 9.7 0 14.6-3.4.3-7 .3-10.4 0-.4-4.9-.4-9.9 0-14.8z" />
      <path d="M3 5.5h3.6M3 10h3.6M3 14.5h3.6M9.5 7c1.8-.1 3.2 0 4.4.1" />
    </Doodle>
  );
}

export function GearDoodle(props: DoodleProps) {
  return (
    <Doodle viewBox="-1 -1 22 22" {...props}>
      <path d="M8.6 2.4h2.9l.5 2.3 1.6.8 2-1.2 2 2.1-1.2 2 .7 1.6 2.3.6v2.9l-2.3.5-.7 1.6 1.2 2-2.1 2-2-1.2-1.6.7-.5 2.3H8.5l-.5-2.3-1.6-.7-2 1.2-2-2.1 1.2-2-.7-1.6-2.3-.5V8.6l2.3-.6.7-1.6-1.2-2 2.1-2 2 1.2 1.6-.8z" />
      <path d="M10.1 7.4c1.5 0 2.6 1.2 2.6 2.7 0 1.4-1.2 2.5-2.7 2.5-1.4 0-2.6-1.2-2.5-2.6 0-1.5 1.2-2.6 2.6-2.6z" />
    </Doodle>
  );
}

export function SearchDoodle(props: DoodleProps) {
  return (
    <Doodle {...props}>
      <path d="M8.6 3.2c3-.1 5.4 2.3 5.3 5.3 0 2.9-2.4 5.2-5.4 5.1-2.9 0-5.2-2.4-5.1-5.3.1-2.8 2.3-5 5.2-5.1zM12.6 12.8l4.4 4.3" />
    </Doodle>
  );
}

/** Stacked pages with a folded corner: a hand-drawn draft of the product's mark. */
export function BrandDoodle(props: DoodleProps) {
  return (
    <Doodle size={34} viewBox="0 0 34 34" {...props}>
      <path
        className="fill-forest-wash stroke-forest"
        transform="rotate(-7 17 16)"
        d="M9.5 5.6c5.4-.5 10.6-.4 15.8.1.5 6.6.6 13.4.1 20.2-5.3.4-10.6.3-15.9-.1-.4-6.7-.4-13.5 0-20.2z"
      />
      <path
        className="fill-sheet stroke-forest"
        d="M7.6 8.4c5.2-.4 10-.3 14.4 0l4.6 4.6c.3 5.6.3 11.4-.1 17.2-6.2.5-12.5.4-18.8-.1-.5-7.2-.5-14.4-.1-21.7z"
      />
      <path className="fill-amber-fill stroke-amber" d="M22 8.4c-.2 1.6-.1 3.2.2 4.8 1.5.2 3 .1 4.4-.2" />
      <path className="stroke-forest" d="M11.4 17.2c3.4-.2 7-.2 10.4 0M11.4 21.4c2.4-.1 4.8-.1 7.2.1" />
    </Doodle>
  );
}

/** A rule waiting for you: an amber star. */
export function StarDoodle({ sway = false, ...props }: DoodleProps & { readonly sway?: boolean }) {
  return (
    <Doodle
      size={18}
      viewBox="0 0 16 16"
      className={`text-amber ${sway ? "pen-sway" : ""}`}
      strokeWidth={1.2}
      {...props}
    >
      <path
        className="fill-amber-fill"
        d="M8 1.6c.5 1.6 1 3 1.6 4.1 1.6.1 3.2.2 4.6.6-1.2 1-2.4 1.8-3.4 2.8.4 1.5.9 3 1.1 4.4-1.4-.8-2.6-1.7-3.9-2.4-1.3.8-2.6 1.7-4 2.3.4-1.5.9-2.9 1.3-4.4-1.1-.9-2.3-1.9-3.4-2.9 1.5-.2 3-.3 4.5-.4.6-1.4 1.1-2.8 1.6-4.1z"
      />
    </Doodle>
  );
}

/** Something written down: a filled forest blob. */
export function BlobDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 16 16" stroke="none" {...props}>
      <path
        className="fill-forest"
        d="M8.2 2.1c3.4-.3 5.6 2.4 5.3 5.6-.3 3.4-3 5.4-5.9 5.1-3.2-.3-5.2-2.8-4.9-5.6.3-2.9 2.6-4.9 5.5-5.1z"
      />
    </Doodle>
  );
}

/** Conversations: two loops drawn in one go. */
export function BubblesDoodle(props: DoodleProps) {
  return (
    <Doodle size={18} viewBox="0 0 18 16" className="text-pencil" strokeWidth={1.3} {...props}>
      <path d="M10.6 4C9 1.8 4.8 1.8 3 4.2c-1.7 2.4-.8 6 2.4 6.8 3.1.8 5.8-1.2 5.8-4" />
      <path d="M14.6 6.4c1.8 2 1 5.6-1.8 6.6-2.6 1-5.2-.2-5.9-2.4" />
    </Doodle>
  );
}

/** A small tick, drawn in one stroke when `drawn` asks for it. */
export function TickDoodle({ drawn = false, ...props }: DoodleProps & { readonly drawn?: boolean }) {
  return (
    <Doodle
      size={20}
      viewBox="0 0 22 18"
      className={`text-forest ${drawn ? "pen-draw" : ""}`}
      strokeWidth={2.2}
      {...props}
    >
      <path d="M2 10c2 1.6 3.6 3.6 5 6 3-5.6 7.4-10.4 13-14" pathLength={1} />
    </Doodle>
  );
}

/** A line through something dropped. */
export function StrikeDoodle({ drawn = false, ...props }: DoodleProps & { readonly drawn?: boolean }) {
  return (
    <Doodle
      size={22}
      viewBox="0 0 22 14"
      className={`text-pencil ${drawn ? "pen-draw" : ""}`}
      strokeWidth={2}
      {...props}
    >
      <path d="M2 8c5-2 11-3.4 18-2.6" pathLength={1} />
    </Doodle>
  );
}

/** A small amber wave: something to keep an eye on. */
export function WaveDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 16 14" className="text-amber" strokeWidth={1.8} {...props}>
      <path d="M1.5 7.5c2-3 3.6-3 5.4 0s3.6 3 5.6 0" />
    </Doodle>
  );
}

/** A cup of tea, steaming: the picture for a quiet or empty page. */
export function TeacupDoodle(props: DoodleProps) {
  return (
    <Doodle size={150} viewBox="0 0 150 120" className="text-forest" strokeWidth={1.8} {...props}>
      <path className="fill-forest-wash" d="M34 52c18-1.6 44-1.8 64-.4-1 20-6 38-30 40-22 1.6-32-16-34-39.6z" />
      <path d="M97 58c10-3 16 4 12 11-3 6-10 7-15 6" />
      <path d="M26 98c28 4 62 4 92-1" />
      <path className="stroke-forest-mist" d="M54 40c-5-6 5-10 0-17M68 38c-5-7 6-11 0-19M82 40c-5-6 5-10 0-17" />
      <path className="stroke-amber" d="M120 22v6M117 25h6" />
    </Doodle>
  );
}
