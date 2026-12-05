import { ApiError } from "../api/client";

type QueryState<T> =
  | { readonly kind: "loading" }
  | { readonly kind: "ready"; readonly data: T }
  | { readonly kind: "missing"; readonly error: ApiError }
  | { readonly kind: "failed"; readonly error: Error };

export function queryStateOf<T>(query: { readonly data: T | undefined; readonly error: Error | null }): QueryState<T> {
  if (query.data !== undefined) {
    return { kind: "ready", data: query.data };
  }
  if (query.error === null) {
    return { kind: "loading" };
  }
  if (query.error instanceof ApiError && query.error.status === 404) {
    return { kind: "missing", error: query.error };
  }
  return { kind: "failed", error: query.error };
}
