import type { PromptMeasure } from "../../api/prompts";
import type { Dictionary } from "../../i18n/messages";

interface MeasureLine {
  readonly text: string;
  readonly over: boolean;
}

export function measureLines(measure: PromptMeasure, words: Dictionary["prompts"]["measure"]): readonly MeasureLine[] {
  const over = measure.length > measure.limit;
  if (measure.activityRoom === null) {
    return [{ text: words.characters(measure.length, measure.limit), over }];
  }

  const room = measure.activityRoom;
  const lines: MeasureLine[] = [
    { text: words.fixedPart(measure.length, measure.limit), over },
    room >= 0 ? { text: words.activityRoom(room), over: false } : { text: words.noActivityRoom(-room), over: true },
  ];
  const items = measure.items;
  if (items !== null) {
    lines.push(
      {
        text: words.items(words.worthRecording, items.worthRecording, items.limit),
        over: items.worthRecording > items.limit,
      },
      { text: words.items(words.notRecorded, items.notRecorded, items.limit), over: items.notRecorded > items.limit },
    );
  }
  return lines;
}
