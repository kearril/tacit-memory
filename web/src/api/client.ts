import createClient from "openapi-fetch";
import type { components, paths } from "./schema";

type Failure = components["schemas"]["ApiFailure"];

export type TacitError = components["schemas"]["TacitError"];

/**
 * A request the service answered with a failure: an ApiFailure carries an error name and a message, a refused write
 * (a WriteResult) only its message.
 */
export class ApiError extends Error {
  readonly status: number;
  readonly error: TacitError | null;

  constructor(status: number, body: unknown) {
    const failure = failureOf(body);
    super(failure?.message ?? "");
    this.name = "ApiError";
    this.status = status;
    this.error = failure?.error ?? null;
  }
}

/** The one client of the service's API. */
export const api = createClient<paths>({
  baseUrl: location.origin,
  // Looked up on each call rather than captured at import time, so a stubbed global fetch is used.
  fetch: (request) => fetch(request),
});

api.use({
  // The service refuses POST/PUT without application/json, even with no body.
  onRequest({ request }) {
    if ((request.method === "POST" || request.method === "PUT") && !request.headers.has("Content-Type")) {
      request.headers.set("Content-Type", "application/json");
    }
    return request;
  },
});

/** Awaits a request and returns its body, or throws an ApiError when the service answered with a failure. */
export async function call<D>(pending: Promise<{ data?: D; error?: unknown; response: Response }>): Promise<D> {
  const { data, error, response } = await pending;
  if (!response.ok) {
    throw new ApiError(response.status, error);
  }
  return data as D;
}

function failureOf(body: unknown): { readonly message: string; readonly error: TacitError | null } | null {
  let value = body;
  if (typeof value === "string") {
    try {
      value = JSON.parse(value);
    } catch {
      return null;
    }
  }
  if (typeof value !== "object" || value === null || !("message" in value) || typeof value.message !== "string") {
    return null;
  }
  return "error" in value && typeof value.error === "string"
    ? { message: value.message, error: (value as Failure).error }
    : { message: value.message, error: null };
}

/**
 * Whether a failed read is worth asking again. A request the service turned down (a missing page, a bad query, a
 * config.yaml that does not load) gets the same answer again; a failure on the way, or of the service itself, may not.
 */
export function worthRetrying(failures: number, error: unknown): boolean {
  return !(error instanceof ApiError && error.status < 500) && failures < 3;
}
