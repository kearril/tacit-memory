import { useSyncExternalStore } from "react";
import { flushSync } from "react-dom";

type ColorScheme = "light" | "dark";

export const PALETTES = ["default", "catppuccin", "nord", "everforest", "rosepine"] as const;
export type Palette = (typeof PALETTES)[number];

export const PALETTE_NAMES: Readonly<Record<Palette, string>> = {
  default: "Default",
  catppuccin: "Catppuccin",
  nord: "Nord",
  everforest: "Everforest",
  rosepine: "Rosé Pine",
};

export interface Appearance {
  readonly override: ColorScheme | null;
  readonly system: ColorScheme;
  readonly shown: ColorScheme;
  readonly palette: Palette;
}

interface Origin {
  readonly x: number;
  readonly y: number;
}

// Keys must stay in sync with the pre-paint inline script in index.html.
const SCHEME_KEY = "tacit.colorScheme";
const PALETTE_KEY = "tacit.palette";
const SCHEME_META = 'meta[name="color-scheme"]';

const darkQuery = () => window.matchMedia("(prefers-color-scheme: dark)");

function isColorScheme(value: string | null | undefined): value is ColorScheme {
  return value === "light" || value === "dark";
}

function isPalette(value: string | null | undefined): value is Palette {
  return (PALETTES as readonly (string | null | undefined)[]).includes(value);
}

function read(): Appearance {
  const content = document.querySelector<HTMLMetaElement>(SCHEME_META)?.content;
  const override = isColorScheme(content) ? content : null;
  const system: ColorScheme = darkQuery().matches ? "dark" : "light";
  const palette = document.documentElement.dataset.palette;
  return { override, system, shown: override ?? system, palette: isPalette(palette) ? palette : "default" };
}

function apply(override: ColorScheme | null, palette: Palette) {
  const meta = document.querySelector<HTMLMetaElement>(SCHEME_META);
  if (meta !== null) {
    meta.content = override ?? "light dark";
  }
  document.documentElement.dataset.palette = palette;
}

function store(key: string, value: string | null) {
  try {
    if (value === null) {
      localStorage.removeItem(key);
    } else {
      localStorage.setItem(key, value);
    }
  } catch {
    // Storage may be disabled; keep the change for the current session only.
  }
}

let snapshot: Appearance | undefined;
const listeners = new Set<() => void>();

function refresh() {
  snapshot = read();
  for (const listener of listeners) {
    listener();
  }
}

function onStorage(event: StorageEvent) {
  if (event.key !== null && event.key !== SCHEME_KEY && event.key !== PALETTE_KEY) {
    return;
  }
  const scheme = event.storageArea?.getItem(SCHEME_KEY) ?? null;
  const palette = event.storageArea?.getItem(PALETTE_KEY) ?? null;
  apply(isColorScheme(scheme) ? scheme : null, isPalette(palette) ? palette : "default");
  refresh();
}

function subscribe(listener: () => void) {
  if (listeners.size === 0) {
    darkQuery().addEventListener("change", refresh);
    window.addEventListener("storage", onStorage);
  }
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
    if (listeners.size === 0) {
      darkQuery().removeEventListener("change", refresh);
      window.removeEventListener("storage", onStorage);
    }
  };
}

function getSnapshot(): Appearance {
  snapshot ??= read();
  return snapshot;
}

export function useAppearance(): Appearance {
  return useSyncExternalStore(subscribe, getSnapshot);
}

function reveal(origin: Origin, change: () => void) {
  const run = () => {
    change();
    flushSync(refresh);
  };
  if (typeof document.startViewTransition !== "function") {
    run();
    return;
  }

  const root = document.documentElement;
  const { x, y } = origin;
  const radius = Math.hypot(Math.max(x, window.innerWidth - x), Math.max(y, window.innerHeight - y));
  root.style.setProperty("--reveal-x", `${x}px`);
  root.style.setProperty("--reveal-y", `${y}px`);
  root.style.setProperty("--reveal-radius", `${radius}px`);
  root.classList.add("appearance-reveal");
  void document.startViewTransition(run).finished.finally(() => {
    root.classList.remove("appearance-reveal");
    for (const name of ["--reveal-x", "--reveal-y", "--reveal-radius"]) {
      root.style.removeProperty(name);
    }
  });
}

// Toggling back to the system's scheme clears the override instead of pinning it.
export function toggledOverride(shown: ColorScheme, system: ColorScheme): ColorScheme | null {
  const target: ColorScheme = shown === "dark" ? "light" : "dark";
  return target === system ? null : target;
}

export function setColorScheme(override: ColorScheme | null, origin: Origin) {
  store(SCHEME_KEY, override);
  reveal(origin, () => apply(override, read().palette));
}

export function toggleColorScheme(origin: Origin) {
  const now = read();
  setColorScheme(toggledOverride(now.shown, now.system), origin);
}

export function setPalette(palette: Palette, origin: Origin) {
  if (read().palette === palette) {
    return;
  }
  store(PALETTE_KEY, palette === "default" ? null : palette);
  reveal(origin, () => apply(read().override, palette));
}

export function originOf(
  element: Element,
  pointer?: { readonly clientX: number; readonly clientY: number; readonly detail: number },
): Origin {
  // Keyboard/menu clicks fire with detail === 0 and no pointer coordinates; fall back to element center.
  if (pointer !== undefined && pointer.detail > 0) {
    return { x: pointer.clientX, y: pointer.clientY };
  }
  const rect = element.getBoundingClientRect();
  return { x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 };
}
