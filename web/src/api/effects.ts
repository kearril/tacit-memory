import type { QueryClient, QueryKey } from "@tanstack/react-query";

export type Affects = readonly QueryKey[] | "everything";

export async function afterCommand(client: QueryClient, affects: Affects): Promise<void> {
  if (affects === "everything") {
    await client.invalidateQueries();
    return;
  }
  await Promise.all(affects.map((queryKey) => client.invalidateQueries({ queryKey })));
}
