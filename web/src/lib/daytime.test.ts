import { describe, expect, it } from "vitest";
import { isDaytime } from "./daytime";

const at = (hour: number, minute = 0) => new Date(2026, 11, 7, hour, minute);

describe("isDaytime", () => {
  it("starts at six in the morning", () => {
    expect(isDaytime(at(5, 59))).toBe(false);
    expect(isDaytime(at(6))).toBe(true);
  });

  it("ends at six in the evening", () => {
    expect(isDaytime(at(17, 59))).toBe(true);
    expect(isDaytime(at(18))).toBe(false);
  });

  it("counts midnight as night", () => {
    expect(isDaytime(at(0))).toBe(false);
  });
});
