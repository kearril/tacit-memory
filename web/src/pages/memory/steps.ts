import { useLocation } from "react-router";

/**
 * The state a list's links give what they open: how many steps back in history the list is. One from the list on its
 * own; one more from beside what is already open, as a wide screen keeps the list there; unknown (nothing) when what
 * is open was not reached from the list.
 */
export function useStepsToList(picked: boolean): number | undefined {
  const { state } = useLocation();
  if (!picked) {
    return 1;
  }
  return typeof state === "number" ? state + 1 : undefined;
}
