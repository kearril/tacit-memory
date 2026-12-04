using TacitMemory.Core.Persona;

namespace TacitMemory.Core.Consolidation;

internal static class DomainHygiene
{
    public static IReadOnlyList<string> Findings(TacitConfig config)
    {
        var persona = PersonaDocument.Read(MemoryLayout.Full(config.MemoryPath, MemoryLayout.Persona));
        if (persona is null)
            return [];
        return persona.Blocks
            .Where(block => block.Scope.Kind == PersonaScopeKind.Domain && block.Entries.Count == 1)
            .Select(block => $"- {block.Scope} has only 1 entry.")
            .ToList();
    }
}
