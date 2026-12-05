using System.Globalization;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;

namespace TacitMemory.Core.Consolidation;

internal static class LengthHints
{
    public static async Task<ConsolidationSection> ProduceAsync(ConsolidationContext context, CancellationToken cancellationToken)
    {
        var config = context.Config;
        var entryLimit = config.Consolidation.HintEntryLength;
        var findings = new List<string>();

        var persona = PersonaDocument.Read(MemoryLayout.Full(config.MemoryPath, MemoryLayout.Persona));
        if (persona is not null)
        {
            foreach (var entry in persona.KnownEntries())
            {
                var length = TextLength(entry.Entry.Text);
                if (length > entryLimit)
                    findings.Add($"- {MemoryLayout.Persona}, line {entry.Entry.Line + 1}: {length} characters (hint length {entryLimit}).");
            }

            var residentLimit = config.Consolidation.HintResidentLength;
            var block = ResidentBlock.Render(ResidentContent.Read(config, context.Today, persona), config.Prompts.Resident);
            if (block.Length > residentLimit)
                findings.Add($"- The resident block is {block.Length} characters, over the hint length of {residentLimit}.");
        }

        var activities = new List<string>();
        foreach (var (activity, _) in await context.NewActivitiesAsync(cancellationToken))
        {
            var length = TextLength(activity.Body);
            if (length > entryLimit)
                activities.Add($"- {MemoryLayout.RecentMonth(activity.Day)}, line {activity.Line + 1}: {length} characters (hint length {entryLimit}).");
        }

        return new ConsolidationSection(ConsolidationTitles.LengthHints, findings, Increments: activities);
    }

    private static int TextLength(string text) => new StringInfo(text).LengthInTextElements;
}
