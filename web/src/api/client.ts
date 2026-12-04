import createClient from "openapi-fetch";
import type { components, paths } from "./schema";

type ErrorBody = components["schemas"]["ApiError"];
type ConfigProblem = components["schemas"]["ConfigProblem"];

export type TacitError = components["schemas"]["TacitError"];

type ReadErrorBody = ErrorBody | { readonly error: null; readonly message: "" };

export class ApiError extends Error {
  readonly status: number;
  readonly error: TacitError | null;
  readonly problems: readonly ConfigProblem[];

  constructor(status: number, body: ReadErrorBody) {
    super(body.message);
    this.name = "ApiError";
    this.status = status;
    this.error = body.error;
    this.problems = ("problems" in body ? body.problems : null) ?? [];
  }
}

type UnauthorizedListener = (error: ApiError) => void;

const SESSION_MISSING: TacitError = "ApiUnauthorized";

const unauthorizedListeners = new Set<UnauthorizedListener>();

// Fires only for ApiUnauthorized; other 401s (e.g. wrong current password) belong to the caller.
export function onUnauthorized(listener: UnauthorizedListener): () => void {
  unauthorizedListeners.add(listener);
  return () => {
    unauthorizedListeners.delete(listener);
  };
}

export const api = createClient<paths>({
  baseUrl: location.origin,
  credentials: "include",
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
  async onResponse({ response }) {
    if (response.status === 401) {
      const error = new ApiError(response.status, errorBodyOf(await response.clone().text()));
      if (error.error === SESSION_MISSING) {
        for (const listener of unauthorizedListeners) {
          listener(error);
        }
      }
    }
    return response;
  },
});

export async function call<D>(pending: Promise<{ data?: D; error?: unknown; response: Response }>): Promise<D> {
  const { data, error, response } = await pending;
  if (!response.ok) {
    throw new ApiError(response.status, errorBodyOf(error));
  }
  return data as D;
}

function errorBodyOf(body: unknown): ReadErrorBody {
  let value = body;
  if (typeof value === "string") {
    try {
      value = JSON.parse(value);
    } catch {
      // Non-JSON response falls through to an unnamed error body.
    }
  }
  return isErrorBody(value) ? value : { error: null, message: "" };
}

function isErrorBody(value: unknown): value is ErrorBody {
  return (
    typeof value === "object" &&
    value !== null &&
    "error" in value &&
    typeof value.error === "string" &&
    "message" in value &&
    typeof value.message === "string"
  );
}
