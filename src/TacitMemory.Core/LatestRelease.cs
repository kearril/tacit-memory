namespace TacitMemory.Core;

public sealed record LatestRelease(string LatestVersion, string ReleaseUrl, DateTimeOffset CheckedAt);
