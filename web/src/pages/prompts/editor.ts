import type { PromptDocument } from "../../api/prompts";

export interface EditorState {
  readonly readOnly: boolean;
  readonly dirty: boolean;
  readonly canSave: boolean;
  readonly canRestore: boolean;
  readonly invalid: boolean;
}

export function stateOf(document: PromptDocument, customizing: boolean, draft: string): EditorState {
  const readOnly = document.builtIn && document.name !== "skill" && !customizing;
  const dirty = lf(draft) !== lf(document.text);
  return {
    readOnly,
    dirty,
    canSave: !readOnly && (dirty || (document.builtIn && customizing)),
    canRestore: !document.builtIn,
    invalid: document.problem !== null,
  };
}

export function lf(text: string): string {
  return text.replace(/\r\n?/g, "\n");
}
