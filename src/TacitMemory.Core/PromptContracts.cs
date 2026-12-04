using System.Text.Json.Serialization;
using TacitMemory.Core.Configuration;

namespace TacitMemory.Core;

public enum PromptName
{
    Instructions,

    Rules,

    Resident,

    Skill,
}

public sealed record PromptDocumentView(PromptName Name, string Text, bool BuiltIn, string? Hash, PromptMeasure Measure, string? Problem);

public sealed record PromptMeasure(int Length, int Limit, int? ActivityRoom, PromptItems? Items);

public sealed record PromptItems(int WorthRecording, int NotRecorded, int Limit);

public sealed record PromptCheck(PromptMeasure Measure, IReadOnlyList<string> Problems);

public sealed record PromptDraft(string Text);

public sealed record PromptSaved(PromptDocumentView Document, IReadOnlyList<string> Notices);

public sealed record PromptSave(string? Hash, string Text);

public sealed record PromptList(IReadOnlyList<PromptDocumentView> Documents, IReadOnlyList<ResidentPart> ResidentSections);

public enum ResidentPart
{
    [JsonStringEnumMemberName(ToolValues.PersonaSections.RedLines)]
    RedLines,

    [JsonStringEnumMemberName(ToolValues.PersonaSections.WorkingRules)]
    WorkingRules,

    [JsonStringEnumMemberName(ToolValues.PersonaSections.Preferences)]
    Preferences,

    [JsonStringEnumMemberName(ToolValues.PersonaSections.Profile)]
    Profile,

    [JsonStringEnumMemberName(ResidentFile.SituationalRulesName)]
    SituationalRules,

    [JsonStringEnumMemberName(ResidentFile.WorkstreamsName)]
    Workstreams,
}
