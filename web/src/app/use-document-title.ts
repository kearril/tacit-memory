import { useEffect } from "react";
import { copy } from "../copy";

/** Names the browser tab after the page shown. */
export function useDocumentTitle(page: string): void {
  useEffect(() => {
    document.title = copy.documentTitle(page);
  }, [page]);
}
