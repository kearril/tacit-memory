import { useEffect } from "react";
import { useLocation } from "react-router";
import { scrollBehavior } from "../lib/motion";

export function useScrollToHash(ready: boolean, block: ScrollLogicalPosition = "center") {
  const { hash } = useLocation();
  useEffect(() => {
    if (ready && hash !== "") {
      document.getElementById(decodeURIComponent(hash.slice(1)))?.scrollIntoView({ behavior: scrollBehavior(), block });
    }
  }, [ready, hash, block]);
}
