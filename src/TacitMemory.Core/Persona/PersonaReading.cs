using System.Text;

namespace TacitMemory.Core.Persona;

internal static class PersonaReading
{
    public static string? Whole(PersonaDocument persona)
    {
        if (persona.KnownEntries().Count == 0)
            return null;

        var codes = persona.CodesByLine();
        var sections = Enum.GetValues<PersonaSection>().Select(kind => GlobalSection(persona, kind, codes));
        var blocks = persona.Blocks
            .OrderBy(block => block.Scope, Comparer<PersonaScope>.Create(PersonaScope.Compare))
            .Select(block => Block(block, codes));
        return string.Join("\n\n", sections.Concat(blocks));
    }

    public static string? Domains(PersonaDocument persona, IReadOnlyList<PersonaBlock> domains)
    {
        if (domains.All(block => block.Entries.Count == 0))
            return null;

        var codes = persona.CodesByLine();
        return string.Join("\n\n", domains.Select(block => Block(block, codes)));
    }

    private static string GlobalSection(PersonaDocument persona, PersonaSection kind, IReadOnlyDictionary<int, string> codes)
    {
        var entries = persona.Entries(kind);
        return Lines($"{PersonaDocument.HeadingOf(kind)}, {Count(entries.Count)}:", entries, codes);
    }

    private static string Block(PersonaBlock block, IReadOnlyDictionary<int, string> codes)
    {
        var count = block.Entries.Count;
        var heading = block.Scope.Kind == PersonaScopeKind.Domain
            ? $"Domain {block.Scope.Name}, {Count(count)}. Trigger: {TriggerText(block.Trigger)}"
            : $"Workstream {block.Scope.Name}, {Count(count)}:";

        var text = new StringBuilder(heading);
        foreach (var kind in Enum.GetValues<PersonaSection>())
        {
            var entries = block.EntriesOf(kind);
            if (entries.Count > 0)
                text.Append('\n').Append(Lines($"{PersonaDocument.HeadingOf(kind)}:", entries, codes));
        }

        return text.ToString();
    }

    private static string Lines(string heading, IEnumerable<PersonaEntry> entries, IReadOnlyDictionary<int, string> codes)
    {
        var lines = new List<string> { heading };
        foreach (var entry in entries)
        {
            lines.Add($"- [{codes[entry.Line]}] {entry.Text}");
            lines.AddRange(entry.ContinuationWithoutComments);
        }

        return string.Join("\n", lines);
    }

    private static string TriggerText(string? trigger) => string.IsNullOrWhiteSpace(trigger) ? "none" : trigger;

    private static string Count(int count) => count == 1 ? "1 entry" : $"{count} entries";
}
