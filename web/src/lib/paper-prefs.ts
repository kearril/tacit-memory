import { useSyncExternalStore } from "react";

/** Preset levels offered in Appearance settings; custom is entered whenever a user tweaks individual values. */
export type PaperPreset = "off" | "light" | "rich" | "custom";

/** Interactive dot-matrix feel: ink breath + trail + click ripple (default), indentation repel, or calm click ripple. */
export type DotStyle = "breath" | "repel" | "ripple";

export interface PaperEffects {
  readonly dots: boolean;
  readonly daylight: boolean;
  readonly ink: boolean;
  readonly patina: boolean;
  readonly rummage: boolean;
}

export interface PaperPrefs {
  readonly enabled: boolean;
  readonly intensity: number;
  readonly dotStyle: DotStyle;
  readonly effects: PaperEffects;
}

export const PAPER_STORAGE_KEY = "tacit.paper.v1";
export const PAPER_INTENSITY_MIN = 0.2;
export const PAPER_INTENSITY_MAX = 1.4;
export const LIGHT_INTENSITY = 0.65;
export const RICH_INTENSITY = 1.15;

const ALL_ON: PaperEffects = { dots: true, daylight: true, ink: true, patina: true, rummage: true };

export function presetPrefs(preset: "off" | "light" | "rich"): PaperPrefs {
  if (preset === "off") {
    return { enabled: false, intensity: LIGHT_INTENSITY, dotStyle: "breath", effects: { ...ALL_ON } };
  }
  return {
    enabled: true,
    intensity: preset === "rich" ? RICH_INTENSITY : LIGHT_INTENSITY,
    dotStyle: "breath",
    effects: { ...ALL_ON },
  };
}

export const DEFAULT_PAPER_PREFS: PaperPrefs = presetPrefs("light");

/** Whether all five effects are currently enabled. */
function allEffectsOn(effects: PaperEffects): boolean {
  return effects.dots && effects.daylight && effects.ink && effects.patina && effects.rummage;
}

/** Whether at least one shader layer is active. */
export function hasActivePaperEffect(prefs: PaperPrefs): boolean {
  if (!prefs.enabled) {
    return false;
  }
  const { dots, daylight, ink, patina, rummage } = prefs.effects;
  return dots || daylight || ink || patina || rummage;
}

/** Identify which built-in preset matches `prefs`, or `"custom"` if individual controls were tuned. */
export function presetOf(prefs: PaperPrefs): PaperPreset {
  if (!prefs.enabled) {
    return "off";
  }
  if (allEffectsOn(prefs.effects) && prefs.dotStyle === "breath") {
    if (Math.abs(prefs.intensity - LIGHT_INTENSITY) < 0.005) {
      return "light";
    }
    if (Math.abs(prefs.intensity - RICH_INTENSITY) < 0.005) {
      return "rich";
    }
  }
  return "custom";
}

function clampIntensity(value: unknown, fallback: number): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    return fallback;
  }
  return Math.round(Math.min(PAPER_INTENSITY_MAX, Math.max(PAPER_INTENSITY_MIN, value)) * 100) / 100;
}

function parseDotStyle(value: unknown): DotStyle {
  return value === "breath" || value === "repel" || value === "ripple" ? value : DEFAULT_PAPER_PREFS.dotStyle;
}

function parseBool(value: unknown, fallback: boolean): boolean {
  return typeof value === "boolean" ? value : fallback;
}

/** Parse persisted JSON defensively; corrupt, missing or out-of-range values fall back safely to the light preset. */
export function parsePaperPrefs(raw: string | null): PaperPrefs {
  if (!raw) {
    return DEFAULT_PAPER_PREFS;
  }
  try {
    const parsed: unknown = JSON.parse(raw);
    if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) {
      return DEFAULT_PAPER_PREFS;
    }
    const obj = parsed as Record<string, unknown>;
    const rawEffects =
      typeof obj.effects === "object" && obj.effects !== null && !Array.isArray(obj.effects)
        ? (obj.effects as Record<string, unknown>)
        : {};
    return {
      enabled: parseBool(obj.enabled, DEFAULT_PAPER_PREFS.enabled),
      intensity: clampIntensity(obj.intensity, DEFAULT_PAPER_PREFS.intensity),
      dotStyle: parseDotStyle(obj.dotStyle),
      effects: {
        dots: parseBool(rawEffects.dots, true),
        daylight: parseBool(rawEffects.daylight, true),
        ink: parseBool(rawEffects.ink, true),
        patina: parseBool(rawEffects.patina, true),
        rummage: parseBool(rawEffects.rummage, true),
      },
    };
  } catch {
    return DEFAULT_PAPER_PREFS;
  }
}

const listeners = new Set<() => void>();
let cachedRaw: string | null | undefined;
let cachedPrefs: PaperPrefs = DEFAULT_PAPER_PREFS;
let memoryOnly = false;
let storageBound = false;

function readStorageRaw(): string | null {
  try {
    return typeof window === "undefined" ? null : window.localStorage.getItem(PAPER_STORAGE_KEY);
  } catch {
    return null;
  }
}

export function readPaperPrefs(): PaperPrefs {
  if (memoryOnly) {
    return cachedPrefs;
  }
  const raw = readStorageRaw();
  if (raw !== cachedRaw) {
    cachedRaw = raw;
    cachedPrefs = parsePaperPrefs(raw);
  }
  return cachedPrefs;
}

function notify(): void {
  for (const listener of listeners) {
    listener();
  }
}

export function writePaperPrefs(next: PaperPrefs): void {
  const normalized: PaperPrefs = {
    enabled: next.enabled,
    intensity: clampIntensity(next.intensity, DEFAULT_PAPER_PREFS.intensity),
    dotStyle: parseDotStyle(next.dotStyle),
    effects: {
      dots: Boolean(next.effects.dots),
      daylight: Boolean(next.effects.daylight),
      ink: Boolean(next.effects.ink),
      patina: Boolean(next.effects.patina),
      rummage: Boolean(next.effects.rummage),
    },
  };
  const serialized = JSON.stringify(normalized);
  cachedRaw = serialized;
  cachedPrefs = normalized;
  memoryOnly = false;
  try {
    if (typeof window !== "undefined") {
      window.localStorage.setItem(PAPER_STORAGE_KEY, serialized);
    }
  } catch {
    // Keep the update alive in memory when storage is unavailable or full.
    memoryOnly = true;
  }
  notify();
}

export function resetPaperPrefs(): void {
  cachedRaw = null;
  cachedPrefs = DEFAULT_PAPER_PREFS;
  memoryOnly = false;
  try {
    if (typeof window !== "undefined") {
      window.localStorage.removeItem(PAPER_STORAGE_KEY);
    }
  } catch {
    memoryOnly = true;
  }
  notify();
}

function ensureStorageListener(): void {
  if (storageBound || typeof window === "undefined") {
    return;
  }
  storageBound = true;
  window.addEventListener("storage", (event) => {
    if (event.key === null || event.key === PAPER_STORAGE_KEY) {
      memoryOnly = false;
      cachedRaw = undefined;
      notify();
    }
  });
}

function subscribe(listener: () => void): () => void {
  ensureStorageListener();
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Reactive hook for browser-local paper shader preferences. */
export function usePaperPrefs(): PaperPrefs {
  return useSyncExternalStore(subscribe, readPaperPrefs, () => DEFAULT_PAPER_PREFS);
}
