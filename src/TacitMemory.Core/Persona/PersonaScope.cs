using TacitMemory.Core.Localization;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Persona;

internal enum PersonaScopeKind
{
    Global,
    Workstream,
    Domain,
}

internal sealed record PersonaScope(PersonaScopeKind Kind, string Name)
{
    public static readonly PersonaScope Global = new(PersonaScopeKind.Global, "");

    public bool IsGlobal => Kind == PersonaScopeKind.Global;

    public override string ToString() => Kind switch
    {
        PersonaScopeKind.Workstream => "workstream:" + Name,
        PersonaScopeKind.Domain => "domain:" + Name,
        _ => "global",
    };

    public static int Compare(PersonaScope left, PersonaScope right)
    {
        var byKind = Rank(left.Kind).CompareTo(Rank(right.Kind));
        return byKind != 0 ? byKind : string.CompareOrdinal(left.Name, right.Name);
    }

    public static bool TryParse(string text, out PersonaScope scope)
    {
        scope = Global;
        if (string.Equals(text, "global", StringComparison.OrdinalIgnoreCase))
            return true;

        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
            return false;
        var keyword = text[..colon];
        var name = text[(colon + 1)..];
        if (!IsValidName(name))
            return false;

        if (string.Equals(keyword, "workstream", StringComparison.OrdinalIgnoreCase))
            scope = new PersonaScope(PersonaScopeKind.Workstream, name);
        else if (string.Equals(keyword, "domain", StringComparison.OrdinalIgnoreCase))
            scope = new PersonaScope(PersonaScopeKind.Domain, name);
        else
            return false;
        return true;
    }

    public static bool IsValidName(string name) => PageId.IsWorkstreamName(name);

    // Read back without re-validating names so invalid file-authored names round-trip for format checks.
    internal static PersonaScope Stored(string text)
    {
        if (text.StartsWith("workstream:", StringComparison.Ordinal))
            return new PersonaScope(PersonaScopeKind.Workstream, text["workstream:".Length..]);
        if (text.StartsWith("domain:", StringComparison.Ordinal))
            return new PersonaScope(PersonaScopeKind.Domain, text["domain:".Length..]);
        return Global;
    }

    public string Heading => Word + StructureWords.Separator + Name;

    public string? Word => Kind switch
    {
        PersonaScopeKind.Workstream => StructureWords.Workstream,
        PersonaScopeKind.Domain => StructureWords.Domain,
        _ => null,
    };

    internal static PersonaScope? OfHeading(string heading)
    {
        if (StructureWords.After(heading, StructureWords.Domain) is { } domain)
            return new PersonaScope(PersonaScopeKind.Domain, domain);
        if (StructureWords.After(heading, StructureWords.Workstream) is { } workstream)
            return new PersonaScope(PersonaScopeKind.Workstream, workstream);
        return null;
    }

    private static int Rank(PersonaScopeKind kind) => kind switch
    {
        PersonaScopeKind.Domain => 0,
        PersonaScopeKind.Workstream => 1,
        _ => 2,
    };
}
