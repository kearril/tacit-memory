import { api, call } from "./client";
import type { components } from "./schema";

export type SessionStatus = components["schemas"]["SessionStatus"];
export type AccessPasswordBody = components["schemas"]["AccessPasswordBody"];

export const SESSION_QUERY_KEY = ["session"] as const;

export function getSession(): Promise<SessionStatus> {
  return call(api.GET("/api/session"));
}

export function login(password: string): Promise<SessionStatus> {
  return call(api.POST("/api/session", { body: { password } }));
}

export function logout(): Promise<SessionStatus> {
  return call(api.DELETE("/api/session"));
}

export function setAccessPassword(body: AccessPasswordBody): Promise<SessionStatus> {
  return call(api.PUT("/api/access-password", { body }));
}

export function clearAccessPassword(): Promise<SessionStatus> {
  return call(api.DELETE("/api/access-password"));
}
