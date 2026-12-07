import { useState } from "react";
import {
  BlobDoodle,
  BrandDoodle,
  BubblesDoodle,
  GearDoodle,
  MoonDoodle,
  NotebookDoodle,
  SearchDoodle,
  StarDoodle,
  StrikeDoodle,
  SunDoodle,
  TeacupDoodle,
  TickDoodle,
  WaveDoodle,
} from "../components/doodles";
import { CardHeading, EmptyState, Encircle, PaperCard, SketchButton, Tag } from "../components/pen";
import { useDocumentTitle } from "../app/use-document-title";
import { copy } from "../copy";

const text = copy.kit;

/** Every hand-drawn piece on one sheet, to check them by eye. Only routed in development builds. */
export function Kit() {
  useDocumentTitle(text.title);
  // Bumped to redraw the animated marks.
  const [round, setRound] = useState(0);

  return (
    <>
      <h1 className="m-0 font-serif text-3xl font-semibold">{text.heading}</h1>
      <p className="mt-3 max-w-prose text-ink-soft">{text.intro}</p>
      <div className="mt-10 grid gap-10 desk:grid-cols-2">
        <PaperCard>
          <CardHeading>{text.card}</CardHeading>
          <p className="m-0 text-ink-soft">{text.cardBody}</p>
        </PaperCard>
        <PaperCard tone="warn" tape="right">
          <CardHeading tone="warn">{text.warnCard}</CardHeading>
          <p className="m-0 text-amber-ink">{text.warnBody}</p>
        </PaperCard>
        <PaperCard tape="left">
          <CardHeading>{text.tags}</CardHeading>
          <p className="m-0">
            <Tag>Must</Tag> <Tag tone="forest">Defaults</Tag> <Tag>Lesson</Tag>
          </p>
        </PaperCard>
        <PaperCard>
          <CardHeading>{text.marks}</CardHeading>
          <ul key={round} className="m-0 flex list-none flex-col gap-3 p-0">
            <li className="flex items-center gap-2">
              <TickDoodle drawn /> {text.kept}
            </li>
            <li className="flex items-center gap-2 text-ink-muted">
              <StrikeDoodle drawn /> {text.dropped}
            </li>
            <li className="relative w-fit px-1 text-lg">
              18
              <Encircle />
            </li>
          </ul>
          <SketchButton variant="secondary" className="mt-4" onClick={() => setRound(round + 1)}>
            {text.redraw}
          </SketchButton>
        </PaperCard>
        <PaperCard tape="right">
          <CardHeading>{text.buttons}</CardHeading>
          <div className="flex gap-3">
            <SketchButton>{text.primary}</SketchButton>
            <SketchButton variant="secondary">{text.secondary}</SketchButton>
          </div>
        </PaperCard>
        <PaperCard>
          <CardHeading>{text.icons}</CardHeading>
          <div className="flex flex-wrap items-center gap-4 text-ink">
            <BrandDoodle />
            <SunDoodle />
            <MoonDoodle />
            <NotebookDoodle />
            <GearDoodle />
            <SearchDoodle />
            <StarDoodle sway />
            <BlobDoodle />
            <BubblesDoodle />
            <WaveDoodle />
          </div>
        </PaperCard>
      </div>
      <h2 className="mt-14 font-serif text-xl font-semibold">{text.empty}</h2>
      <EmptyState picture={<TeacupDoodle />} message={text.emptyBody} />
      <p className="mt-10 font-hand text-4xl text-forest">{text.handwriting}</p>
    </>
  );
}
