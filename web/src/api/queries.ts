import { useQuery } from "@tanstack/react-query";
import { api, call } from "./client";

// Queries about the service as a whole, read across the interface.

/** The service's health: repositories, models, clients and whether saved settings wait for a restart. */
export function useStatus() {
  return useQuery({ queryKey: ["status"], queryFn: () => call(api.GET("/api/status")) });
}

/** The latest release, from the service's cached check; a failed check simply shows nothing. */
export function useLatestRelease() {
  return useQuery({ queryKey: ["update-check"], queryFn: () => call(api.GET("/api/update-check")), retry: false });
}
