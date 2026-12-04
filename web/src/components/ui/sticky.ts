import { type RefObject, useEffect } from "react";
import { scrollBehavior } from "../../lib/motion";

// --sticky-bar-bottom defaults in CSS to a single-row bar height until a mounted StickyBar measures itself.
export const BELOW_BARS = "scroll-mt-(--sticky-bar-bottom)";

export const UNDER_BAR = "top-(--sticky-bar-bottom)";

const listeners = new Set<() => void>();

let barGap = 0;

export function publishBarBottom(bottom: number | null, gap = 0) {
  const root = document.documentElement.style;
  barGap = bottom === null ? 0 : gap;
  if (bottom === null) {
    root.removeProperty("--sticky-bar-bottom");
  } else {
    root.setProperty("--sticky-bar-bottom", `${bottom}px`);
  }
  for (const listener of listeners) {
    listener();
  }
}

export function barBottom(): number {
  return parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--sticky-bar-bottom")) || 0;
}

export function scrollUnderBar(element: HTMLElement) {
  window.scrollTo({
    top: element.getBoundingClientRect().top + window.scrollY - barBottom(),
    behavior: scrollBehavior(),
  });
}

// Clamps top so an element taller than the remaining viewport keeps its bottom above the window bottom.
export function useStickUnderBar(element: RefObject<HTMLElement | null>, enabled: boolean) {
  useEffect(() => {
    const target = element.current;
    if (!enabled || target === null) {
      return;
    }
    const place = () => {
      target.style.setProperty("top", `${Math.min(barBottom(), window.innerHeight - target.offsetHeight - barGap)}px`);
    };
    place();
    const observer = new ResizeObserver(place);
    observer.observe(target);
    listeners.add(place);
    window.addEventListener("resize", place);
    return () => {
      observer.disconnect();
      listeners.delete(place);
      window.removeEventListener("resize", place);
      target.style.removeProperty("top");
    };
  }, [element, enabled]);
}
