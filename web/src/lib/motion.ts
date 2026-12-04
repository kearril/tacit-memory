export function scrollBehavior(preferred: "smooth" | "instant" = "smooth"): ScrollBehavior {
  if (preferred === "instant") {
    return "instant";
  }
  return window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth";
}
