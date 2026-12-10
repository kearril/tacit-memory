import { useId, type SVGProps } from "react";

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

/** Stacked forest-and-paper pages with a folded amber corner: the product mark in navbar form. */
export function BrandDoodle(props: DoodleProps) {
  const foldId = useId();
  return (
    <Doodle size={32} viewBox="0 0 32 32" {...props}>
      <defs>
        <linearGradient id={foldId} x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" stopColor="var(--color-amber-fill)" />
          <stop offset="100%" stopColor="var(--color-amber-line)" />
        </linearGradient>
      </defs>
      <rect
        className="fill-forest stroke-none"
        transform="rotate(-4.8 14 15)"
        x="4.2"
        y="3.8"
        width="17.8"
        height="20.4"
        rx="2.8"
      />
      <path
        className="fill-sheet stroke-forest-deep"
        strokeWidth={1.55}
        d="M10.4 7.4h10.2l6.4 6.4v11.8a2.5 2.5 0 0 1-2.5 2.5H10.4a2.5 2.5 0 0 1-2.5-2.5V9.9a2.5 2.5 0 0 1 2.5-2.5z"
      />
      <path
        fill={`url(#${foldId})`}
        className="stroke-amber"
        strokeWidth={1.15}
        d="M20.6 7.4v4.7c0 .9.8 1.7 1.7 1.7H27z"
      />
      <path className="stroke-forest" strokeWidth={1.8} d="M12.2 18.2h9.2" />
      <path className="stroke-pencil" strokeWidth={1.8} d="M12.2 22.4h5.3" />
      <circle className="fill-amber stroke-none" cx="20.8" cy="22.4" r="1.45" />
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

/** A small "i" in a wobbly ring: there is more to read here. */
export function InfoDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 18 18" strokeWidth={1.4} {...props}>
      <path d="M9 1.8c4-.2 7.4 3 7.2 7.2-.1 4-3.3 7.2-7.3 7.1-4-.1-7.1-3.4-7-7.3.1-3.8 3.2-6.9 7.1-7z" />
      <path d="M9 8.2v4.6M9 5.4v.2" strokeWidth={1.8} />
    </Doodle>
  );
}

/** A padlock: set elsewhere, not on this page. */
export function LockDoodle(props: DoodleProps) {
  return (
    <Doodle size={15} viewBox="0 0 16 16" {...props}>
      <path d="M4.6 7c-.1-2 1.4-3.6 3.4-3.6s3.4 1.6 3.4 3.6M3.6 7.1c2.9-.2 5.9-.2 8.8 0 .2 2 .2 4 0 6-2.9.2-5.9.2-8.8 0-.2-2-.2-4 0-6z" />
    </Doodle>
  );
}

/** Three dots: more to do with this. */
export function DotsDoodle(props: DoodleProps) {
  return (
    <Doodle size={20} stroke="none" fill="currentColor" {...props}>
      <circle cx="4.2" cy="10.3" r="1.7" />
      <circle cx="10" cy="9.8" r="1.7" />
      <circle cx="15.8" cy="10.2" r="1.7" />
    </Doodle>
  );
}

export function PlusDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 30 30" strokeWidth={2.4} {...props}>
      <path d="M15 6.2c.2 6 .1 11.8-.2 17.6M6.4 15.2c5.8-.3 11.6-.2 17.4.1" />
    </Doodle>
  );
}

export function MinusDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 30 30" strokeWidth={2.4} {...props}>
      <path d="M6.4 15.2c5.8-.3 11.6-.2 17.4.1" />
    </Doodle>
  );
}

/** A cross, for closing something or taking it away. */
export function CrossDoodle(props: DoodleProps) {
  return (
    <Doodle size={12} viewBox="0 0 16 16" strokeWidth={1.8} {...props}>
      <path d="M3.4 3.2l9.4 9.6M12.6 3.4l-9.2 9.4" />
    </Doodle>
  );
}

/** A heartbeat line: trying a connection. */
export function PulseDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 16 16" {...props}>
      <path d="M1.6 8.4c1.6-.2 2.4-3.6 3.6-3.6s1.8 6.8 3.2 6.8S10 3 11.4 3s1.4 5 2.8 5" />
    </Doodle>
  );
}

export function PencilDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 16 16" {...props}>
      <path d="M10.6 2.6l2.8 2.8-7.6 7.6-3.4.6.6-3.4z" />
    </Doodle>
  );
}

export function BinDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 16 16" {...props}>
      <path d="M3 4.6c3.4-.2 6.6-.2 10 0M6.4 4.4V3h3.2v1.4M4.4 4.8l.6 8.4h6l.6-8.4" />
    </Doodle>
  );
}

/** A key: a model's API key. */
export function KeyDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 16 16" {...props}>
      <path d="M5.4 6.2c1.6-.1 2.8 1.2 2.7 2.7 0 1.5-1.3 2.7-2.8 2.6-1.5 0-2.6-1.3-2.6-2.8.1-1.4 1.3-2.5 2.7-2.5zM7.8 7.6l5.6-.1M11.6 7.6v2M13.4 7.4v1.4" />
    </Doodle>
  );
}

/** A file with its corner folded: a context file. */
export function FileDoodle(props: DoodleProps) {
  return (
    <Doodle size={14} viewBox="0 0 16 16" {...props}>
      <path d="M4 2.4c2.6-.2 5.2-.1 7.6.1l1.6 1.6c.2 3.4.2 6.8-.1 10.2-3.1.2-6.2.2-9.2-.1-.2-3.9-.2-7.8.1-11.8z" />
    </Doodle>
  );
}

export function FolderDoodle(props: DoodleProps) {
  return (
    <Doodle size={14} viewBox="0 0 16 16" {...props}>
      <path d="M2 4.6c0-.8.6-1.4 1.4-1.4h3l1.4 1.6h4.8c.8 0 1.4.6 1.4 1.4v5.6c0 .8-.6 1.4-1.4 1.4H3.4c-.8 0-1.4-.6-1.4-1.4z" />
    </Doodle>
  );
}

/** A page with lines and a corner: the block tacit keeps in a client's context file. */
export function BlockDoodle(props: DoodleProps) {
  return (
    <Doodle size={20} viewBox="0 0 22 22" {...props}>
      <path d="M5 2.8c3.6-.3 7.4-.2 10.8.2l2 2.2c.3 4.6.3 9.4-.1 14-4.2.4-8.4.3-12.6-.1-.4-5.4-.4-10.8-.1-16.3z" />
      <path d="M8 9.2c2-.1 4-.1 6 0M8 12.4c1.4-.1 2.8-.1 4 0" />
    </Doodle>
  );
}

/** Conversations being kept, or, struck through, not kept. */
export function ArchiveDoodle({ off = false, ...props }: DoodleProps & { readonly off?: boolean }) {
  return (
    <Doodle size={20} viewBox="0 0 22 22" {...props}>
      <path d="M12.8 5C10.8 2.4 5.6 2.4 3.6 5.4 1.6 8.4 2.6 12.8 6.6 13.8c3.8 1 7.2-1.4 7.2-5" />
      <path d="M17.6 7.8c2.2 2.4 1.2 6.8-2.2 8-3.2 1.2-6.4-.2-7.2-3" />
      {off && <path d="M3 19L19 3" strokeWidth={1.6} />}
    </Doodle>
  );
}

/** A clock: how often something runs, or how long it waits. */
export function ClockDoodle(props: DoodleProps) {
  return (
    <Doodle size={20} viewBox="0 0 22 22" {...props}>
      <path d="M11 2.8c4.6-.2 8.3 3.5 8.1 8.1-.1 4.4-3.8 8-8.2 7.9C6.4 18.7 2.8 15 2.9 10.6 3 6.3 6.6 2.9 11 2.8zM11 6.4v4.8l3 1.8" />
    </Doodle>
  );
}

/** A cloud with an arrow down: fetching from the remote. */
export function PullDoodle(props: DoodleProps) {
  return (
    <Doodle size={20} viewBox="0 0 22 22" {...props}>
      <path d="M5 13.6c-2-.2-3-2.2-2.2-3.9.8-1.7 2.8-2.1 4.2-1.2.7-2.7 3.4-4.2 6.1-3.5 2.3.6 3.8 2.9 3.4 5.2 1.9-.1 3.4 1.4 3.2 3.3-.2 1.3-1.2 2.2-2.6 2.3" />
      <path d="M11 10v8.4M8.2 15.8l2.8 2.8 2.8-2.8" />
    </Doodle>
  );
}

/** A screen: this machine. */
export function ScreenDoodle(props: DoodleProps) {
  return (
    <Doodle size={18} viewBox="0 0 18 18" {...props}>
      <path d="M2.6 4c4.2-.3 8.6-.3 12.8 0 .2 2.8.2 5.6 0 8.4-4.2.3-8.6.3-12.8 0-.2-2.8-.2-5.6 0-8.4zM6 15.4c2-.1 4-.1 6 0M9 12.6v2.6" />
    </Doodle>
  );
}

/** A ring with a tick: set up and working. */
export function DoneDoodle({ drawn = false, ...props }: DoodleProps & { readonly drawn?: boolean }) {
  return (
    <Doodle size={22} viewBox="0 0 22 22" className={`text-forest ${drawn ? "pen-draw" : ""}`} {...props}>
      <path
        className="fill-forest-wash"
        d="M11 2.6c4.6-.2 8.4 3.4 8.3 8.2 0 4.6-3.8 8.4-8.4 8.2-4.6 0-8.2-3.8-8.1-8.3.1-4.4 3.7-8 8.2-8.1z"
      />
      <path d="M6.8 11.4c1.2.8 2.2 2 3 3.2 1.8-3.2 3.8-5.6 6-7.4" strokeWidth={1.9} pathLength={1} />
    </Doodle>
  );
}

/** A dashed ring with a mark: not set up yet. */
export function MissingDoodle(props: DoodleProps) {
  return (
    <Doodle size={22} viewBox="0 0 22 22" className="text-amber" {...props}>
      <path
        className="fill-amber-wash"
        strokeDasharray="3 3"
        d="M11 2.6c4.6-.2 8.4 3.4 8.3 8.2 0 4.6-3.8 8.4-8.4 8.2-4.6 0-8.2-3.8-8.1-8.3.1-4.4 3.7-8 8.2-8.1z"
      />
      <path d="M11 6.8v5.2M11 15.2v.2" strokeWidth={2} />
    </Doodle>
  );
}

/** A warning: a triangle with a mark. */
export function WarningDoodle(props: DoodleProps) {
  return (
    <Doodle size={18} viewBox="0 0 30 30" className="text-amber" strokeWidth={2.2} {...props}>
      <path
        className="fill-amber-fill"
        d="M14.4 4.6c.4-.6 1.2-.6 1.6 0l10 17.6c.3.6-.1 1.4-.8 1.4H5.4c-.7 0-1.1-.8-.8-1.4z"
      />
      <path d="M15.2 11v5.6M15.2 20.2v.2" />
    </Doodle>
  );
}

/** An error: a ring with a cross, a different shape from a warning so the two never rest on colour alone. */
export function ErrorDoodle(props: DoodleProps) {
  return (
    <Doodle size={18} viewBox="0 0 20 20" className="text-rust" strokeWidth={1.8} {...props}>
      <path
        className="fill-rust-wash"
        d="M10 2.4c4.4-.2 7.8 3.2 7.6 7.6-.1 4.2-3.5 7.6-7.7 7.5-4.2-.1-7.5-3.6-7.4-7.8.1-4 3.4-7.2 7.5-7.3z"
      />
      <path d="M7.2 7.2l5.6 5.6M12.8 7.2l-5.6 5.6" />
    </Doodle>
  );
}

/** A clock with an arrow round it: waiting for a restart. */
export function RestartDoodle(props: DoodleProps) {
  return (
    <Doodle size={28} viewBox="0 0 30 30" className="text-amber" strokeWidth={1.7} {...props}>
      <path
        className="fill-amber-fill"
        d="M15 4.5c6-.2 10.6 4.4 10.4 10.4-.2 5.8-4.8 10.2-10.6 10-5.8-.2-10.2-5-10-10.6"
      />
      <path d="M4.6 9.6l.4 4.8 4.6-1M15 9.5v6l3.6 2.2" />
    </Doodle>
  );
}

/** A pen stroke going round: something is on its way. */
export function SpinnerDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 26 26" className="pen-spin text-forest" strokeWidth={2.4} {...props}>
      <path d="M13 3.5c5.4-.2 9.6 4.2 9.4 9.6" />
      <path className="stroke-forest-mist" d="M22.4 13.1c-.2 5.2-4.6 9.4-9.8 9.2" />
    </Doodle>
  );
}

/** Two arrows going round: read it again. */
export function RefreshDoodle(props: DoodleProps) {
  return (
    <Doodle size={18} {...props}>
      <path d="M16 8.4C15 5.2 12 3.4 8.8 3.8 5.4 4.2 3 7.2 3.4 10.6s3.6 5.8 7 5.4c2.2-.2 4-1.6 4.8-3.6" />
      <path d="M16.4 3.6l-.2 4.8-4.6-.4" />
    </Doodle>
  );
}

/** Two sheets, one on the other: copy. */
export function CopyDoodle(props: DoodleProps) {
  return (
    <Doodle size={15} viewBox="0 0 16 16" strokeWidth={1.4} {...props}>
      <path d="M5.4 5.2c2.6-.2 5.4-.2 8 0 .2 2.6.2 5.4 0 8-2.6.2-5.4.2-8 0-.2-2.6-.2-5.4 0-8z" />
      <path d="M10.6 3V2.6c-2.4-.2-5-.2-7.6 0-.2 2.6-.2 5.2 0 7.6h.4" />
    </Doodle>
  );
}

/** GitHub mark for the project repository link. */
export function GitHubDoodle({ size = 18, ...rest }: DoodleProps) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 24 24" fill="currentColor" {...rest}>
      <path d="M12 .5a11.5 11.5 0 0 0-3.64 22.41c.58.1.79-.25.79-.56v-2.16c-3.2.7-3.88-1.36-3.88-1.36-.52-1.34-1.28-1.7-1.28-1.7-1.05-.72.08-.7.08-.7 1.16.08 1.77 1.2 1.77 1.2 1.03 1.76 2.7 1.25 3.36.96.1-.75.4-1.26.73-1.55-2.56-.29-5.25-1.28-5.25-5.7 0-1.26.45-2.29 1.19-3.1-.12-.29-.52-1.47.11-3.06 0 0 .97-.31 3.17 1.18a11 11 0 0 1 5.77 0c2.2-1.49 3.17-1.18 3.17-1.18.63 1.59.23 2.77.11 3.06.74.81 1.19 1.84 1.19 3.1 0 4.43-2.7 5.41-5.27 5.69.41.36.78 1.06.78 2.14v3.17c0 .31.21.67.8.56A11.5 11.5 0 0 0 12 .5z" />
    </svg>
  );
}

/** A hook pointing down: there is more below. */
export function ChevronDoodle(props: DoodleProps) {
  return (
    <Doodle size={16} viewBox="0 0 14 14" strokeWidth={1.6} {...props}>
      <path d="M3 5.2c1.4 1.3 2.6 2.6 4 4 1.3-1.5 2.6-2.8 4-4" />
    </Doodle>
  );
}

/** A small flag on a pole: a page that records a decision. */
export function DecisionDoodle(props: DoodleProps) {
  return (
    <Doodle size={18} className="text-forest" {...props}>
      <path d="M5 17.6V2.8" />
      <path
        className="fill-forest-wash"
        d="M5.2 3.2c3-1 5 1 8 .2 1-.2 1.8-.6 2.4-1-.2 2.6-.2 5 .2 7.4-3 1.6-5.4-.6-8.6.2-.8.2-1.4.4-2 .8"
      />
    </Doodle>
  );
}

/** A lit bulb: a page that keeps a lesson learned. */
export function LessonDoodle(props: DoodleProps) {
  return (
    <Doodle size={18} className="text-amber" {...props}>
      <path
        className="fill-amber-fill"
        d="M7.4 13.4c-.2-1.6-2.6-2.8-2.6-5.6.1-3 2.4-5.2 5.4-5.1 2.8.1 5 2.4 4.8 5.2-.1 2.6-2.4 3.8-2.6 5.4-1.6.3-3.4.3-5 .1z"
      />
      <path d="M7.6 15.6c1.6.3 3.2.3 4.8 0M8.4 17.6c1 .2 2.2.2 3.2 0M10 13.2v-3.4l-1.4-1.4M10 9.8l1.4-1.4" />
    </Doodle>
  );
}

/** A bookmark ribbon: a page kept for reference. */
export function ReferenceDoodle(props: DoodleProps) {
  return (
    <Doodle size={18} className="text-ink-muted" {...props}>
      <path
        className="fill-forest-wash"
        d="M5.4 2.6c3-.3 6-.2 9 .2.3 4.8.2 9.6 0 14.6l-4.6-3.6-4.4 3.6c-.4-5-.4-9.8 0-14.8z"
      />
    </Doodle>
  );
}

/** A magnifier passing over a small pile of notes: memory being searched. */
export function RummageDoodle(props: DoodleProps) {
  return (
    <Doodle size={72} viewBox="0 0 72 56" strokeWidth={1.6} {...props}>
      <path
        className="fill-sheet stroke-pencil"
        d="M8.4 22.6c9.6-2.4 19.6-3.6 29.4-4.4 1.6 8.4 2.8 17 3.4 25.6-9.6 1.4-19.6 2.6-29.4 3.6-1.6-8.2-2.6-16.6-3.4-24.8z"
      />
      <path
        className="fill-sheet stroke-pencil"
        d="M22.6 12.6c9.8-.6 19.8-.2 29.6.8.2 8.6 0 17.2-.6 25.8-9.8.4-19.8.2-29.6-.4-.2-8.8 0-17.4.6-26.2z"
      />
      <path
        className="stroke-pencil-soft"
        d="M28.4 20.4c6-.4 12-.2 18 .4M28.6 26c5 0 10 0 15 .4M28.6 31.4c6.2-.2 12.4 0 18.4.4"
      />
      <g className="pen-rummage text-forest">
        <path
          className="fill-forest-wash/70"
          d="M48 21.6c5.2-.2 9.4 4 9.2 9.2-.2 5-4.4 8.8-9.4 8.6-5-.2-8.8-4.4-8.6-9.4.2-4.6 4.2-8.4 8.8-8.4z"
        />
        <path d="M54.6 37.4l7.6 8.2" strokeWidth={2.6} />
      </g>
    </Doodle>
  );
}
