import { ApiError, type TacitError } from "../api/client";
import type { ConfigProblem } from "../api/config";

export type CommandFailure =
  | { readonly kind: "rejected"; readonly problems: readonly ConfigProblem[]; readonly error: ApiError }
  | { readonly kind: "changed"; readonly error: ApiError }
  | { readonly kind: "failed"; readonly error: ApiError }
  | { readonly kind: "unreachable"; readonly error: Error };

export interface TitledFailure {
  readonly title: string;
  readonly failure: CommandFailure;
}

const CHANGED: readonly TacitError[] = ["ConfigChanged", "PromptChanged"];

export function classifyFailure(error: Error): CommandFailure {
  if (!(error instanceof ApiError)) {
    return { kind: "unreachable", error };
  }
  if (error.problems.length > 0) {
    return { kind: "rejected", problems: error.problems, error };
  }
  if (error.error !== null && CHANGED.includes(error.error)) {
    return { kind: "changed", error };
  }
  return { kind: "failed", error };
}
