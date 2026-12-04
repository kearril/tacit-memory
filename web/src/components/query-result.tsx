import type { UseQueryResult } from "@tanstack/react-query";
import { RefreshCw } from "lucide-react";
import type { ReactNode } from "react";
import type { ApiError } from "../api/client";
import { useDictionary } from "../app/session-context";
import { errorTextOf } from "../i18n/messages";
import { queryStateOf } from "./query-state";
import { Alert, AlertDescription, AlertTitle } from "./ui/alert";
import { BusyIcon } from "./ui/busy-icon";
import { Button } from "./ui/button";

export interface Retry {
  readonly busy: boolean;
  readonly run: () => void;
}

export function QueryResult<T>({
  query,
  title,
  skeleton = <div aria-busy="true" />,
  missing,
  failure,
  children,
}: {
  readonly query: UseQueryResult<T>;
  readonly title: string;
  readonly skeleton?: ReactNode;
  readonly missing?: string | ((error: ApiError) => ReactNode);
  readonly failure?: (error: Error, retry: Retry) => ReactNode;
  readonly children: (data: T) => ReactNode;
}) {
  const dictionary = useDictionary();
  const state = queryStateOf(query);
  const retry: Retry = { busy: query.isFetching, run: () => void query.refetch() };

  switch (state.kind) {
    case "loading":
      return skeleton;
    case "ready":
      return children(state.data);
    case "missing":
      if (typeof missing === "function") {
        return missing(state.error);
      }
      if (missing !== undefined) {
        return (
          <Alert tone="warning">
            <AlertTitle>{missing}</AlertTitle>
            <AlertDescription>{errorTextOf(state.error, dictionary)}</AlertDescription>
          </Alert>
        );
      }
      break;
    case "failed":
      break;
  }
  return failure === undefined ? (
    <QueryFailed title={title} error={state.error} retry={retry} />
  ) : (
    failure(state.error, retry)
  );
}

export function QueryFailed({
  title,
  error,
  retry,
  children,
}: {
  readonly title: string;
  readonly error: Error;
  readonly retry: Retry;
  readonly children?: ReactNode;
}) {
  const dictionary = useDictionary();
  return (
    <Alert tone="danger">
      <AlertTitle>{title}</AlertTitle>
      <AlertDescription className="grid gap-sm">
        {children ?? <p>{errorTextOf(error, dictionary)}</p>}
        <div>
          <Button type="button" variant="outline" disabled={retry.busy} onClick={retry.run}>
            <BusyIcon busy={retry.busy} icon={RefreshCw} />
            {dictionary.readAgain}
          </Button>
        </div>
      </AlertDescription>
    </Alert>
  );
}
