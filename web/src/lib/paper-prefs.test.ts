import { describe, expect, it } from "vitest";
import {
  DEFAULT_PAPER_PREFS,
  hasActivePaperEffect,
  LIGHT_INTENSITY,
  PAPER_INTENSITY_MAX,
  PAPER_INTENSITY_MIN,
  parsePaperPrefs,
  presetOf,
  presetPrefs,
  RICH_INTENSITY,
} from "./paper-prefs";
import { currentDaySlot, patinaForDaysAgo, slotOfPeriod } from "./paper-world";

describe("paper preferences", () => {
  it("defaults to the light preset with all five effects enabled and breath dot style", () => {
    expect(DEFAULT_PAPER_PREFS).toEqual({
      enabled: true,
      intensity: LIGHT_INTENSITY,
      dotStyle: "breath",
      effects: { dots: true, daylight: true, ink: true, patina: true, rummage: true },
    });
    expect(presetOf(DEFAULT_PAPER_PREFS)).toBe("light");
    expect(hasActivePaperEffect(DEFAULT_PAPER_PREFS)).toBe(true);
  });

  it("classifies off, light, rich and custom presets accurately", () => {
    expect(presetOf(presetPrefs("off"))).toBe("off");
    expect(hasActivePaperEffect(presetPrefs("off"))).toBe(false);
    expect(presetOf(presetPrefs("rich"))).toBe("rich");
    expect(presetPrefs("rich").intensity).toBe(RICH_INTENSITY);

    expect(presetOf({ ...DEFAULT_PAPER_PREFS, dotStyle: "repel" })).toBe("custom");
    expect(presetOf({ ...DEFAULT_PAPER_PREFS, intensity: 0.9 })).toBe("custom");
    expect(presetOf({ ...DEFAULT_PAPER_PREFS, effects: { ...DEFAULT_PAPER_PREFS.effects, ink: false } })).toBe(
      "custom",
    );
    expect(
      hasActivePaperEffect({
        ...DEFAULT_PAPER_PREFS,
        effects: { dots: false, daylight: false, ink: false, patina: false, rummage: false },
      }),
    ).toBe(false);
  });

  it("recovers safely from corrupt JSON, wrong types and out-of-range values", () => {
    expect(parsePaperPrefs(null)).toEqual(DEFAULT_PAPER_PREFS);
    expect(parsePaperPrefs("{not-json")).toEqual(DEFAULT_PAPER_PREFS);
    expect(parsePaperPrefs("[]")).toEqual(DEFAULT_PAPER_PREFS);
    expect(parsePaperPrefs("123")).toEqual(DEFAULT_PAPER_PREFS);

    const low = parsePaperPrefs(JSON.stringify({ enabled: true, intensity: -1, dotStyle: "unknown" }));
    expect(low.intensity).toBe(PAPER_INTENSITY_MIN);
    expect(low.dotStyle).toBe("breath");
    expect(low.effects).toEqual(DEFAULT_PAPER_PREFS.effects);

    const high = parsePaperPrefs(
      JSON.stringify({ enabled: true, intensity: 99, effects: { ink: false, dots: "yes" } }),
    );
    expect(high.intensity).toBe(PAPER_INTENSITY_MAX);
    expect(high.effects.ink).toBe(false);
    expect(high.effects.dots).toBe(true);

    const nanVal = parsePaperPrefs(JSON.stringify({ intensity: "bad" }));
    expect(nanVal.intensity).toBe(LIGHT_INTENSITY);
  });

  it("maps day periods, wall-clock hours and elapsed days cleanly", () => {
    expect(slotOfPeriod("night")).toBe(0);
    expect(slotOfPeriod("morning")).toBe(1);
    expect(slotOfPeriod("afternoon")).toBe(2);
    expect(slotOfPeriod("evening")).toBe(3);

    expect(currentDaySlot(new Date(2026, 11, 10, 2, 0))).toBe(0);
    expect(currentDaySlot(new Date(2026, 11, 10, 9, 0))).toBe(1);
    expect(currentDaySlot(new Date(2026, 11, 10, 15, 0))).toBe(2);
    expect(currentDaySlot(new Date(2026, 11, 10, 21, 0))).toBe(3);

    expect(patinaForDaysAgo(0)).toBe(0);
    expect(patinaForDaysAgo(-3)).toBe(0);
    expect(patinaForDaysAgo(7)).toBeCloseTo(1 / 3);
    expect(patinaForDaysAgo(60)).toBe(1);
  });
});
