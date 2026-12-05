using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TacitMemory.Core.Pages;

internal static class ShortCode
{
    public const int Length = 6;

    internal static bool LooksLike(string? text) => text is not null && Shape.IsMatch(text);

    private static readonly Regex Shape = new("^[0-9a-f]{6}(-[0-9]+)?$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> For(IEnumerable<string> texts)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var codes = new List<string>();
        foreach (var text in texts)
        {
            var code = Of(text);
            var count = seen[code] = seen.GetValueOrDefault(code) + 1;
            codes.Add(count == 1 ? code : $"{code}-{count}");
        }

        return codes;
    }

    public static string SectionText(string name, string body) => name.Trim() + "\n" + Normalize(body);

    public static string Normalize(string text) => text.ReplaceLineEndings("\n").Trim();

    internal static string Of(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..Length];
}
