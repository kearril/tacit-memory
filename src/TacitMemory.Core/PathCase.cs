namespace TacitMemory.Core;

// Uses platform default (case-insensitive on Windows/macOS, case-sensitive on Linux) without probing individual volumes.
internal static class PathCase
{
    public static readonly bool Ignored = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    public static StringComparer Comparer => Ignored ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static StringComparison Comparison => Ignored ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
