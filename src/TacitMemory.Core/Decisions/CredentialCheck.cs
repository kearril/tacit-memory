using System.Text.RegularExpressions;
using TacitMemory.Core.Tools;

namespace TacitMemory.Core.Decisions;

internal sealed record WrittenText(string Where, string Text);

// Local regex checks only so candidate text never leaves the machine.
internal static partial class CredentialCheck
{
    private const int ShownLength = 6;

    private static readonly (string Kind, Regex Pattern)[] Patterns =
    [
        ("API key", ApiKey()),
        ("GitHub token", GitHubToken()),
        ("AWS access key", AwsKey()),
        ("service token", ServiceToken()),
        ("JWT", Jwt()),
        ("private key", PrivateKey()),
        ("credentials in a URL", UrlCredentials()),
        ("bearer token", Bearer()),
        ("password", Password()),
        ("assigned secret", AssignedSecret()),
        ("long base64 value", Base64()),
    ];

    public static ToolResult? Run(IReadOnlyList<WrittenText> texts, string call)
    {
        var found = Find(texts);
        return found.Count == 0
            ? null
            : ToolText.Refuse(
                found,
                "Remove the secret and write again. If it is not a real secret (a placeholder, an example, a hash), make sure "
                + $"with the user, then call {call} again with confirm_no_secret=true.");
    }

    internal static List<string> Find(IReadOnlyList<WrittenText> texts)
    {
        var found = new List<string>();
        foreach (var text in texts)
        {
            var covered = new List<(int Start, int End)>();
            foreach (var (kind, pattern) in Patterns)
            {
                foreach (Match match in pattern.Matches(text.Text))
                {
                    var end = match.Index + match.Length;
                    if (covered.Any(span => match.Index < span.End && span.Start < end))
                        continue;
                    covered.Add((match.Index, end));
                    var line = $"Possible {kind} in {text.Where}: {Mask(match.Value)}";
                    if (!found.Contains(line))
                        found.Add(line);
                }
            }
        }

        return found;
    }

    private static string Mask(string fragment) =>
        $"{fragment[..Math.Min(ShownLength, fragment.Length)]}… ({fragment.Length} characters)";

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_-]{20,}")]
    private static partial Regex ApiKey();

    [GeneratedRegex(@"\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,})")]
    private static partial Regex GitHubToken();

    [GeneratedRegex(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b")]
    private static partial Regex AwsKey();

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"\b(?:xox[abprs]-[A-Za-z0-9-]{10,}|glpat-[A-Za-z0-9_-]{20,}|AIza[A-Za-z0-9_-]{35}|LTAI[A-Za-z0-9]{12,}|SG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}|dckr_pat_[A-Za-z0-9_-]{20,}|secret_[A-Za-z0-9]{30,}|[rs]k_live_[A-Za-z0-9]{20,})")]
    private static partial Regex ServiceToken();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\b[A-Za-z][A-Za-z0-9+.-]*://[^\s:/@]+:(?![<{$%*])[^\s/@]+@")]
    private static partial Regex UrlCredentials();

    [GeneratedRegex(@"(?i)\bbearer[\s:：]+(?![<{$%*])(?=[A-Za-z0-9._~+/=-]*\d)[A-Za-z0-9._~+/=-]{8,}")]
    private static partial Regex Bearer();

    [GeneratedRegex(@"(?i)\b(?:password|passwd|pwd)\s*=\s*['""]?(?![<{$%*])[^\s'""]+")]
    private static partial Regex Password();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:[A-Za-z0-9]+[_.-])*(?:[A-Za-z0-9]*[a-z](?=[A-Z]))?(?i:password|passwd|pass|pwd|token|secret|api[_-]?key|access[_-]?key|session)['""]?\s*[=:：]\s*['""]?(?![<{$%*]|(?i:x{4}|your))(?=[^\s'""`;,，。]*\d)[^\s'""`;,，。]{6,}")]
    private static partial Regex AssignedSecret();

    [GeneratedRegex(@"(?<![A-Za-z0-9+/_-])(?=(?:[A-Za-z0-9+/_-]*[A-Z]){3})(?=(?:[A-Za-z0-9+/_-]*[a-z]){3})(?=(?:[A-Za-z0-9+/_-]*[0-9]){3})[A-Za-z0-9+/_-]{40,}={0,2}")]
    private static partial Regex Base64();
}
