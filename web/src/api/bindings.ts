import { useQuery } from "@tanstack/react-query";
import { api, call } from "./client";
import type { Affects } from "./effects";
import { STATUS_QUERY_KEY } from "./status";
import type { components } from "./schema";

export type McpServer = components["schemas"]["McpServer"];
export type BindingCheck = components["schemas"]["BindingCheck"];
export type BindingDone = components["schemas"]["BindingDone"];
export type ConnectRequest = components["schemas"]["ConnectRequest"];

export const BINDINGS_QUERY_KEY = ["bindings"] as const;

export function useBindings() {
  return useQuery({
    queryKey: BINDINGS_QUERY_KEY,
    queryFn: () => call(api.GET("/api/bindings")),
  });
}

export function connectClient(request: ConnectRequest): Promise<BindingDone> {
  return call(api.POST("/api/bindings", { body: request }));
}

export function disconnectClient(client: string): Promise<BindingDone> {
  return call(api.DELETE("/api/bindings/{client}", { params: { path: { client } } }));
}

export const BIND_AFFECTS: Affects = [BINDINGS_QUERY_KEY, STATUS_QUERY_KEY];
