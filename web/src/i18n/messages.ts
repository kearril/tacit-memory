import { ApiError } from "../api/client";
import type { components } from "../api/schema";
import { en } from "./en";
import { zh } from "./zh";

export interface Explained {
  readonly label: string;
  readonly help: string;
}

export type Dictionary = typeof zh;

export type MemoryLanguage = components["schemas"]["MemoryLanguage"];

const dictionaries: Record<MemoryLanguage, Dictionary> = { zh, en };

export function dictionaryFor(language: MemoryLanguage | undefined): Dictionary {
  if (language !== undefined) {
    return dictionaries[language];
  }
  return navigator.language.toLowerCase().startsWith("zh") ? zh : en;
}

export function errorTextOf(error: unknown, dictionary: Dictionary): string {
  if (error instanceof ApiError) {
    return error.message === "" ? dictionary.unexpectedAnswer : error.message;
  }
  return dictionary.unreachable;
}
