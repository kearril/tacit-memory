import { copy } from "../../copy";

/** A client as people know it, or its configured name when the copy has none. */
export function clientName(client: string): string {
  return copy.clients.names[client] ?? client;
}
