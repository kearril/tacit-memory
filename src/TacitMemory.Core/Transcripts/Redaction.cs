using System.Text.RegularExpressions;

namespace TacitMemory.Core.Transcripts;

/// <summary>
/// Masks credentials before a transcript reaches the raw repository. There is deliberately no generic long-base64 rule:
/// it would also mask commit hashes, long paths and ordinary IDs.
/// </summary>
internal static partial class Redaction
{
    public const string Mask = "[REDACTED]";

    public static string Apply(string text, ref int count)
    {
        var hits = 0;
        text = PemKey().Replace(text, _ => Hit(ref hits, Mask));
        text = AuthHeader().Replace(text, match => Hit(ref hits, match.Groups[1].Value + " " + Mask));
        text = UrlCredentials().Replace(text, match => Hit(ref hits, match.Groups[1].Value + Mask + "@"));
        text = Jwt().Replace(text, _ => Hit(ref hits, Mask));
        text = KeyPrefix().Replace(text, _ => Hit(ref hits, Mask));
        text = Assignment().Replace(text, match => Hit(ref hits, match.Groups["head"].Value + Mask));
        count += hits;
        return text;
    }

    private static string Hit(ref int hits, string replacement)
    {
        hits++;
        return replacement;
    }

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|$)")]
    private static partial Regex PemKey();

    [GeneratedRegex(@"\b(Bearer|Basic)\s+[A-Za-z0-9._~+/=-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex AuthHeader();

    [GeneratedRegex(@"\b([a-z][a-z0-9+.-]*://)[^\s/:@]+:[^\s/@]+@", RegexOptions.IgnoreCase)]
    private static partial Regex UrlCredentials();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\b(?:sk-[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AIza[0-9A-Za-z_-]{35,}|AKIA[0-9A-Z]{16}|xox[baprs]-[A-Za-z0-9-]{10,}|glpat-[A-Za-z0-9_-]{20,})")]
    private static partial Regex KeyPrefix();

    // The key must end in the keyword, so max_tokens=4096 or token_count: 12 stay as they are.
    [GeneratedRegex(@"(?<head>\b[A-Za-z0-9_.-]*(?:PASSWORD|PASSWD|TOKEN|SECRET|API_KEY|APIKEY)\b[""']?\s*[:=]\s*[""']?)(?!\[REDACTED\])[^\s""'`,;]{4,}", RegexOptions.IgnoreCase)]
    private static partial Regex Assignment();
}
