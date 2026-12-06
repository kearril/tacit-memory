using System.Text.RegularExpressions;
using TacitMemory.Core.Transcripts;

namespace TacitMemory.Core.Documents;

/// <summary>
/// The leading <c>{expr}</c> of a persona rule or candidate: commas join AND clauses, a bar joins OR options in a clause.
/// A rule applies when every clause names the current machine or client.
/// </summary>
internal sealed partial record ApplyTags(IReadOnlyList<IReadOnlyList<string>> Clauses)
{
    public static (ApplyTags? Tags, string Text) Split(string text)
    {
        var match = Prefix().Match(text);
        if (!match.Success)
            return (null, text);
        var clauses = match.Groups[1].Value.ToLowerInvariant().Split(',')
            .Select(clause => (IReadOnlyList<string>)clause.Split('|'))
            .ToList();
        return (new ApplyTags(clauses), text[match.Length..]);
    }

    /// <summary>An expression as written inside the braces, such as "workstation,claude|omp"; null when it is not one.</summary>
    public static ApplyTags? Parse(string expression) => Split("{" + expression.Trim() + "} ").Tags;

    public bool Matches(string machine, string client) =>
        Clauses.All(clause => clause.Any(tag => tag.Equals(machine, StringComparison.OrdinalIgnoreCase) || tag.Equals(client, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Whether some machine and client could have both rules apply. A rule without tags applies everywhere; rules that can
    /// never apply together, such as {workstation} and {server-box}, are not compared for duplicates. A tag naming one of
    /// the known clients is a client; any other tag is a machine.
    /// </summary>
    public static bool Overlap(ApplyTags? left, ApplyTags? right)
    {
        if (left is null || right is null)
            return true;
        var named = left.Clauses.Concat(right.Clauses).SelectMany(clause => clause).Distinct(StringComparer.Ordinal).ToList();
        // A name the tags do not mention behaves like any other, so "\0" stands for all of them.
        string[] machines = [.. named.Where(name => !Clients.Contains(name)), "\0"];
        string[] clients = [.. Clients, "\0"];
        return machines.Any(machine => clients.Any(client => left.Matches(machine, client) && right.Matches(machine, client)));
    }

    private static readonly string[] Clients = [SessionFormats.Claude, SessionFormats.Omp, SessionFormats.Antigravity];

    public override string ToString() => "{" + string.Join(',', Clauses.Select(clause => string.Join('|', clause))) + "}";

    // No spaces inside the braces, so JSON or template text such as {"foo": "bar"} stays part of the rule.
    [GeneratedRegex(@"^\{([a-z0-9-]+(?:[,|][a-z0-9-]+)*)\}\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Prefix();
}
