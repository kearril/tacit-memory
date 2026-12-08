import { useState } from "react";
import { FloatingNote, Segmented, Slider, Stepper, Switch, TextField } from "../components/controls";
import {
  ArchiveDoodle,
  BinDoodle,
  BlobDoodle,
  BlockDoodle,
  BrandDoodle,
  BubblesDoodle,
  ClockDoodle,
  DoneDoodle,
  ErrorDoodle,
  GearDoodle,
  KeyDoodle,
  LockDoodle,
  MissingDoodle,
  MoonDoodle,
  NotebookDoodle,
  PencilDoodle,
  PullDoodle,
  PulseDoodle,
  RestartDoodle,
  SearchDoodle,
  SpinnerDoodle,
  StarDoodle,
  StrikeDoodle,
  SunDoodle,
  TeacupDoodle,
  TickDoodle,
  WarningDoodle,
  WaveDoodle,
} from "../components/doodles";
import { CardHeading, EmptyState, Encircle, PaperCard, PathText, SketchButton, Tag } from "../components/pen";
import { Bubble, MoreMenu, Tip } from "../components/popover";
import { useDocumentTitle } from "../app/use-document-title";
import { copy } from "../copy";

const text = copy.kit;

/** Every hand-drawn piece on one sheet, to check them by eye. Only routed in development builds. */
export function Kit() {
  useDocumentTitle(text.title);
  // Bumped to redraw the animated marks.
  const [round, setRound] = useState(0);
  const [on, setOn] = useState(true);
  const [segment, setSegment] = useState<"generic" | "cloudflare">("generic");
  const [level, setLevel] = useState(0.8);
  const [count, setCount] = useState(5);
  const [note, setNote] = useState(false);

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
        <PaperCard tape="left">
          <CardHeading>{text.marks2}</CardHeading>
          <div className="flex flex-wrap items-center gap-4">
            <DoneDoodle drawn />
            <MissingDoodle />
            <WarningDoodle />
            <ErrorDoodle />
            <RestartDoodle />
            <SpinnerDoodle />
            <span className="text-forest">
              <BlockDoodle />
            </span>
            <span className="text-pencil">
              <ArchiveDoodle off />
            </span>
            <ClockDoodle />
            <PullDoodle />
            <KeyDoodle />
            <LockDoodle />
            <PulseDoodle />
            <PencilDoodle />
            <BinDoodle />
          </div>
        </PaperCard>
        <PaperCard tape="right">
          <CardHeading>{text.popovers}</CardHeading>
          <div className="flex flex-wrap items-center gap-4">
            <span className="flex items-center gap-1.5">
              {text.tip}
              <Tip text={text.tip} name={text.popovers} />
            </span>
            <Bubble
              label={text.bubble}
              buttonClassName="cursor-pointer rounded-sketch border-pen border-ink-muted bg-sheet px-3 py-1 text-sm"
              className="w-64"
            >
              {(close) => (
                <div className="flex flex-col gap-3 text-sm">
                  <p className="m-0">{text.bubbleBody}</p>
                  <SketchButton className="min-h-9 self-end px-4 text-sm" onClick={close}>
                    {text.bubbleDone}
                  </SketchButton>
                </div>
              )}
            </Bubble>
            <MoreMenu
              label={text.more}
              items={[
                { label: text.edit, icon: <PencilDoodle className="text-forest" />, onSelect: () => undefined },
                { label: text.remove, icon: <BinDoodle />, tone: "danger", onSelect: () => undefined },
              ]}
            />
          </div>
        </PaperCard>
        <PaperCard>
          <CardHeading>{text.controls}</CardHeading>
          <div className="flex flex-col gap-4">
            <div className="flex flex-wrap items-center gap-4">
              <Switch checked={on} label={text.switchLabel} onChange={setOn} />
              <Segmented
                label={text.segmentLabel}
                value={segment}
                options={[
                  { value: "generic", label: text.segments.generic },
                  { value: "cloudflare", label: text.segments.cloudflare },
                ]}
                onChange={setSegment}
              />
              <Stepper
                value={count}
                min={1}
                max={16}
                label={text.stepper}
                less={text.fewer}
                more={text.moreOne}
                onChange={setCount}
              />
            </div>
            <Slider
              value={level}
              label={text.sliderLabel}
              low={text.sliderLow}
              high={text.sliderHigh}
              onChange={setLevel}
            />
            <TextField label={text.field} placeholder={text.fieldHint} problem={text.fieldProblem} />
            <PathText path={text.path} className="max-w-60" />
          </div>
        </PaperCard>
        <PaperCard tape="right">
          <CardHeading>{text.note}</CardHeading>
          <SketchButton variant="secondary" onClick={() => setNote(!note)}>
            {note ? text.noteHide : text.noteShow}
          </SketchButton>
        </PaperCard>
      </div>
      <FloatingNote shown={note} label={text.noteLabel}>
        <PencilDoodle className="pen-sway text-amber" />
        <span className="flex-1 text-[15px]">{text.noteBody}</span>
        <SketchButton className="min-h-9 px-3.5 text-sm" onClick={() => setNote(false)}>
          {text.noteHide}
        </SketchButton>
      </FloatingNote>
      <h2 className="mt-14 font-serif text-xl font-semibold">{text.empty}</h2>
      <EmptyState picture={<TeacupDoodle />} message={text.emptyBody} />
      <p className="mt-10 font-hand text-4xl text-forest">{text.handwriting}</p>
    </>
  );
}
