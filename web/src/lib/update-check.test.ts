import { describe, expect, it } from "vitest";
import { compareSemver, isNewerStableVersion, parseSemver } from "./update-check";

describe("parseSemver", () => {
  it("parses plain, v-prefixed, prerelease, and build-metadata versions", () => {
    expect(parseSemver("1.2.3")).toEqual({ major: 1, minor: 2, patch: 3, prerelease: [] });
    expect(parseSemver("v0.1.1-alpha.0.47+cd36d27")).toEqual({
      major: 0,
      minor: 1,
      patch: 1,
      prerelease: ["alpha", "0", "47"],
    });
  });

  it("rejects malformed versions", () => {
    expect(parseSemver("")).toBeNull();
    expect(parseSemver("1.2")).toBeNull();
    expect(parseSemver("1.2.3-")).toBeNull();
    expect(parseSemver("1.2.3-alpha..1")).toBeNull();
  });
});

describe("compareSemver", () => {
  it("orders major, minor, patch, and prerelease segments according to SemVer 2.0.0", () => {
    const cmp = (a: string, b: string) => Math.sign(compareSemver(parseSemver(a)!, parseSemver(b)!));
    expect(cmp("0.2.0", "0.1.9")).toBe(1);
    expect(cmp("0.1.1", "0.1.1-alpha.0.47")).toBe(1);
    expect(cmp("0.1.1-alpha.0.47", "0.1.1-alpha.0.9")).toBe(1);
    expect(cmp("0.1.1-beta.1", "0.1.1-alpha.9")).toBe(1);
    expect(cmp("1.0.0+abc", "1.0.0+def")).toBe(0);
  });
});

describe("isNewerStableVersion", () => {
  it("detects newer stable releases for both stable and prerelease installations", () => {
    expect(isNewerStableVersion("0.1.0", "0.2.0")).toBe(true);
    expect(isNewerStableVersion("0.1.1-alpha.0.47+abc", "0.1.1")).toBe(true);
    expect(isNewerStableVersion("0.1.1-alpha.0.47", "0.1.0")).toBe(false);
    expect(isNewerStableVersion("0.2.0", "0.2.0")).toBe(false);
  });

  it("ignores prerelease targets and development placeholder builds", () => {
    expect(isNewerStableVersion("0.1.0", "0.2.0-rc.1")).toBe(false);
    expect(isNewerStableVersion("0.0.0-alpha.0", "0.2.0")).toBe(false);
    expect(isNewerStableVersion("dev", "0.2.0")).toBe(false);
  });
});
