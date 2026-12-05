import { describe, expect, it } from "vitest";
import { ApiError } from "../api/client";
import { en } from "../i18n/en";
import { zh } from "../i18n/zh";
import { compareSemver, isNewerStableVersion, parseSemver, updateFailureText } from "./update-check";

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

describe("updateFailureText", () => {
  function failure(error: ApiError["error"]): ApiError {
    return new ApiError(502, error === null ? { error: null, message: "" } : { error, message: "x" });
  }

  it("names each reason the service gives in both languages", () => {
    for (const text of [zh.dashboard.service, en.dashboard.service]) {
      const shown = [
        updateFailureText(text, failure("UpdateCheckUnreachable")),
        updateFailureText(text, failure("UpdateCheckRefused")),
        updateFailureText(text, failure("UpdateCheckUnrecognized")),
      ];
      expect(shown).toEqual([text.checkUpdateUnreachable, text.checkUpdateRefused, text.checkUpdateUnrecognized]);
      expect(new Set(shown).size).toBe(3);
    }
  });

  it("falls back to the general failure for anything else", () => {
    const text = zh.dashboard.service;
    expect(updateFailureText(text, failure("InternalFailure"))).toBe(text.checkUpdateFailed);
    expect(updateFailureText(text, new TypeError("Failed to fetch"))).toBe(text.checkUpdateFailed);
  });
});
