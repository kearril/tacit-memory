import { type Period, periodOf } from "./today";

export type InkDropKind = "forest" | "amber" | "erase";

export interface ScreenPoint {
  readonly x: number;
  readonly y: number;
}

export interface PaperScene {
  /** Override daylight slot (`0` night/dawn, `1` morning, `2` afternoon, `3` evening), or `null` to follow real time. */
  readonly daySlotOverride: number | null;
  /** Aged-paper patina intensity (`0` fresh sheet .. `1` old sheet). */
  readonly age: number;
  /** Whether a memory search is currently rummaging. */
  readonly rummaging: boolean;
}

export type PaperEvent =
  | { readonly type: "scene"; readonly scene: PaperScene; readonly sweep?: boolean }
  | { readonly type: "ink"; readonly kind: InkDropKind; readonly point: ScreenPoint | null }
  | { readonly type: "ripple"; readonly point: ScreenPoint | null; readonly strength: number };

type Listener = (event: PaperEvent) => void;

const PERIOD_SLOT: Record<Period, number> = {
  night: 0,
  morning: 1,
  afternoon: 2,
  evening: 3,
};

export function slotOfPeriod(period: Period): number {
  return PERIOD_SLOT[period];
}

export function currentDaySlot(now: Date = new Date()): number {
  return PERIOD_SLOT[periodOf(now)];
}

/** Map days elapsed since a historical date into a smooth `0..1` patina level (caps at 21 days). */
export function patinaForDaysAgo(daysAgo: number): number {
  if (!Number.isFinite(daysAgo) || daysAgo <= 0) {
    return 0;
  }
  return Math.min(1, daysAgo / 21);
}

/** Centre of an element in viewport coordinates, for semantic ink drops triggered by a button. */
export function elementPoint(element: Element | null | undefined): ScreenPoint | null {
  if (!element) {
    return null;
  }
  const rect = element.getBoundingClientRect();
  if (rect.width === 0 && rect.height === 0) {
    return null;
  }
  return { x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 };
}

let scene: PaperScene = {
  daySlotOverride: null,
  age: 0,
  rummaging: false,
};

const listeners = new Set<Listener>();

function dispatch(event: PaperEvent): void {
  for (const listener of listeners) {
    listener(event);
  }
}

export function getPaperScene(): PaperScene {
  return scene;
}

export function subscribePaperWorld(listener: Listener): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function setPaperDayPeriod(period: Period | null): void {
  const nextSlot = period === null ? null : slotOfPeriod(period);
  if (scene.daySlotOverride === nextSlot) {
    return;
  }
  scene = { ...scene, daySlotOverride: nextSlot };
  dispatch({ type: "scene", scene });
}

export function setPaperAge(age: number, sweep = false): void {
  const clamped = Math.min(1, Math.max(0, Number.isFinite(age) ? age : 0));
  if (!sweep && Math.abs(scene.age - clamped) < 0.001) {
    return;
  }
  scene = { ...scene, age: clamped };
  dispatch({ type: "scene", scene, sweep });
}

export function setPaperRummaging(rummaging: boolean): void {
  if (scene.rummaging === rummaging) {
    return;
  }
  scene = { ...scene, rummaging };
  dispatch({ type: "scene", scene });
}

export function emitInkDrop(kind: InkDropKind, point: ScreenPoint | null = null): void {
  dispatch({ type: "ink", kind, point });
}

export function emitDotRipple(point: ScreenPoint | null = null, strength = 0.85): void {
  dispatch({ type: "ripple", point, strength });
}

/** Reset scene state (used by tests between runs). */
export function resetPaperScene(): void {
  scene = { daySlotOverride: null, age: 0, rummaging: false };
}

let webgl2Support: boolean | null = null;

/** Whether WebGL2 is available in this browser, cached once after first check. */
export function supportsWebGL2(): boolean {
  if (webgl2Support !== null) {
    return webgl2Support;
  }
  if (typeof document === "undefined") {
    return false;
  }
  try {
    const probe = document.createElement("canvas");
    webgl2Support = probe.getContext("webgl2") !== null;
    return webgl2Support;
  } catch {
    webgl2Support = false;
    return false;
  }
}

/** Reset cached probe result (for tests simulating WebGL2 availability). */
export function resetWebGL2Probe(): void {
  webgl2Support = null;
}
