import type { ReactNode } from "react";
import { Tip } from "../../components/popover";

/** A group's heading on the settings page, with what the group is about behind an i when it needs saying. */
export function SectionHeading({
  id,
  about,
  children,
  aside,
}: {
  readonly id: string;
  readonly about?: string;
  readonly children: string;
  readonly aside?: ReactNode;
}) {
  return (
    <div className="mb-4.5 flex flex-wrap items-center gap-x-2.5 gap-y-1">
      <h2 id={id} className="m-0 font-serif text-2xl font-semibold">
        {children}
      </h2>
      {about && <Tip text={about} name={children} />}
      {aside}
    </div>
  );
}
