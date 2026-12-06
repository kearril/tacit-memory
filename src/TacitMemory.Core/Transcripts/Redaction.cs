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

    // Case-sensitive scheme and a long token with a digit, so prose such as "a basic understanding" stays.
    [GeneratedRegex(@"\b(Bearer|Basic) +(?=[A-Za-z0-9._~+/=-]*\d)[A-Za-z0-9._~+/=-]{16,}")]
    private static partial Regex AuthHeader();

    // The password may itself hold an '@': the match runs to the last one before the host.
    [GeneratedRegex(@"\b([a-z][a-z0-9+.-]*://)[^\s/:@]+:[^\s/]+@", RegexOptions.IgnoreCase)]
    private static partial Regex UrlCredentials();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"(?<![\w-])(?:sk-[A-Za-z0-9_-]{16,}|sk_(?:live|test)_[A-Za-z0-9]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AIza[0-9A-Za-z_-]{35,}|AKIA[0-9A-Z]{16}|xox[baprs]-[A-Za-z0-9-]{10,}|glpat-[A-Za-z0-9_-]{20,})")]
    private static partial Regex KeyPrefix();

    // A key that names a secret (DB_PASSWORD, x-api-key, aws_secret_access_key) assigned a value with a digit or at least
    // 12 characters; max_tokens=4096 (key does not end in the keyword) and token: string (a type in code) stay as they are.
    [GeneratedRegex(@"(?<head>\b[A-Za-z0-9_.-]*?(?:PASSWORD|PASSWD|TOKEN|SECRET|API[_-]?KEY|ACCESS[_-]?KEY|PRIVATE[_-]?KEY)(?:[_-][A-Za-z0-9]+)*\b[""']?\s*[:=]\s*[""']?)(?!\[REDACTED\])(?=[^\s""'`,;(){}\[\]<>]*\d|[^\s""'`,;(){}\[\]<>.]{12,})[^\s""'`,;(){}\[\]<>]{4,}", RegexOptions.IgnoreCase)]
    private static partial Regex Assignment();
}
