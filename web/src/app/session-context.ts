import { createContext, useContext } from "react";
import type { SessionStatus } from "../api/session";
import { type Dictionary, dictionaryFor } from "../i18n/messages";

export const SessionContext = createContext<SessionStatus | undefined>(undefined);

export function useSessionStatus(): SessionStatus {
  const session = useContext(SessionContext);
  if (session === undefined) {
    throw new Error("The session status is read only below the root layout, after the service has answered.");
  }
  return session;
}

export function useDictionary(): Dictionary {
  return dictionaryFor(useSessionStatus().language);
}
