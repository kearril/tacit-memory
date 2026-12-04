using System.Text.Json.Serialization;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core;

public sealed record StatusReport
{
    public ConfigStatus? Config { get; init; }

    public ServiceStatus? Service { get; init; }

    public ModelsStatus? Models { get; init; }

    public ClientsStatus? Clients { get; init; }

    public BindingsStatus? Bindings { get; init; }

    public PromptsStatus? Prompts { get; init; }

    public ConsolidationStatus? Consolidation { get; init; }

    public PendingStatus? Pending { get; init; }

    public BackupsStatus? Backups { get; init; }

    public SyncStatus? Sync { get; init; }

    public LogsStatus? Logs { get; init; }

    public SecretsStatus? Secrets { get; init; }

    [JsonIgnore]
    public IReadOnlyList<IStatusColumn> Columns =>
        new IStatusColumn?[] { Config, Service, Models, Clients, Bindings, Prompts, Consolidation, Pending, Backups, Sync, Logs, Secrets }.OfType<IStatusColumn>().ToList();
}

public enum StatusLevel
{
    Ok,
    Attention,
    Problem,
}

public interface IStatusColumn
{
    string Title { get; }

    IReadOnlyList<string> Lines { get; }

    IReadOnlyList<StatusLevel?> LineLevels() => new StatusLevel?[Lines.Count];
}

public sealed record ConfigStatus(string Title, IReadOnlyList<string> Lines) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels() => Lines.Select(_ => (StatusLevel?)StatusLevel.Problem).ToList();
}

public sealed record ServiceStatus(
    string Title,
    IReadOnlyList<string> Lines,
    bool Running,
    Uri? Endpoint,
    string? Version,
    long? UptimeSeconds,
    bool OtherProgramAnswered,
    Uri WebAddress,
    ExtraListenerStatus? ExtraListener) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels()
    {
        var levels = Lines.Select(_ => (StatusLevel?)(Running ? StatusLevel.Ok : StatusLevel.Attention)).ToList();
        var webIndex = Lines.Count - (ExtraListener is null ? 1 : 2);
        if (webIndex >= 0 && webIndex < levels.Count)
            levels[webIndex] = null;
        if (ExtraListener is not null && levels.Count > 0)
            levels[^1] = !Running ? null : ExtraListener.FailureReason is null ? StatusLevel.Ok : StatusLevel.Problem;
        return levels;
    }
}

public sealed record ExtraListenerStatus(Uri Address, string? FailureReason)
{
    public string Line(MemoryLanguage language) => FailureReason is null
        ? StatusMessages.ExtraListenerAddress.Format(language, StatusMessages.ExtraListenerName(Address, language))
        : StatusMessages.ExtraListenerFailed.Format(language, StatusMessages.ExtraListenerName(Address, language), FailureReason);

    internal static Uri AddressOf(System.Net.IPAddress address, int port) =>
        new($"http://{(address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString())}:{port}/");
}

public sealed record ModelsStatus(string Title, IReadOnlyList<string> Lines, IReadOnlyList<ModelStatus> Items) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels() => Lines.Select((_, index) => index < Items.Count ? LevelOf(Items[index].State) : null).ToList();

    private static StatusLevel? LevelOf(ModelState state) => state switch
    {
        ModelState.Available => StatusLevel.Ok,
        ModelState.CoolingDown => StatusLevel.Attention,
        _ => null,
    };
}

public sealed record ModelStatus(string Role, ModelState State, int? CoolingSeconds);

public enum ModelState
{
    Available,

    CoolingDown,

    Unconfigured,
}

public sealed record BindingsStatus(string Title, IReadOnlyList<string> Lines, IReadOnlyList<BindingCheck> Items) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels() => Lines.Select((_, index) => index < Items.Count
        ? (StatusLevel?)(Items[index].Problem is null ? StatusLevel.Ok : StatusLevel.Problem)
        : null).ToList();
}

public sealed record BindingCheck(
    string Client,
    string ContextFile,
    string SkillsFolder,
    BindingProblem? Problem,
    string? SkillLink,
    IReadOnlyList<string> SharedWith);

public enum BindingProblem
{
    ContextFileMissing,

    ContextFileNotUtf8,

    ContextFileUnreadable,

    MarkersIncomplete,

    SkillLinkNotTacit,
}

public sealed record PromptsStatus(string Title, IReadOnlyList<string> Lines, IReadOnlyList<PromptProblem> Items) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels() => Lines.Select(_ => (StatusLevel?)StatusLevel.Attention).ToList();
}

public sealed record PromptProblem(PromptName Name, string Problem);

public sealed record ConsolidationStatus(string Title, IReadOnlyList<string> Lines, DateOnly? LastConsolidationDay, int? DaysSince) : IStatusColumn;

public sealed record PendingStatus(string Title, IReadOnlyList<string> Lines, int? Candidates, int? FormatProblems, bool? WorkstreamEmpty, int? UnsummarizedWeeks = null) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels() =>
        new StatusLevel?[] { CountLevel(Candidates), CountLevel(FormatProblems), WorkstreamLevel(WorkstreamEmpty), CountLevel(UnsummarizedWeeks) }.Take(Lines.Count).ToList();

    private static StatusLevel CountLevel(int? count) => count is null ? StatusLevel.Problem : count > 0 ? StatusLevel.Attention : StatusLevel.Ok;

    private static StatusLevel WorkstreamLevel(bool? empty) => empty is null ? StatusLevel.Problem : empty.Value ? StatusLevel.Attention : StatusLevel.Ok;
}

public sealed record BackupsStatus(string Title, IReadOnlyList<string> Lines, string? Latest, DateTimeOffset? LatestAt, CloudBackupRecord? LastRemote) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels() => Lines.Select((_, index) => index == 1 && LastRemote is { } last
        ? (StatusLevel?)(last.Succeeded ? StatusLevel.Ok : StatusLevel.Problem)
        : null).ToList();
}

public sealed record SyncStatus(string Title, IReadOnlyList<string> Lines, string? Remote, SyncRecord? Last, int? Unpushed) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels() => Lines.Select((_, index) => index switch
    {
        1 when Last is { } last => (StatusLevel?)(last.Outcome switch
        {
            SyncOutcome.Synced => StatusLevel.Ok,
            SyncOutcome.Failed => StatusLevel.Problem,
            _ => StatusLevel.Attention,
        }),
        3 => StatusLevel.Attention,
        _ => null,
    }).ToList();
}

public sealed record SecretsStatus(string Title, IReadOnlyList<string> Lines, IReadOnlyList<SecretStatus> Items) : IStatusColumn;

public sealed record SecretStatus(string Key, string Variable, SecretSource? Source, bool Overridden);

public sealed record LogsStatus(string Title, IReadOnlyList<string> Lines, string Directory, int? Warnings, int? Errors) : IStatusColumn
{
    public IReadOnlyList<StatusLevel?> LineLevels()
    {
        var levels = new StatusLevel?[Lines.Count];
        levels[^1] = Errors is null or > 0 ? StatusLevel.Problem : Warnings > 0 ? StatusLevel.Attention : null;
        return levels;
    }
}

public sealed record ClientsStatus(string Title, IReadOnlyList<string> Lines, IReadOnlyList<ClientStatus> Items) : IStatusColumn;

public sealed record ClientStatus(
    string Name,
    DateOnly LastSeen,
    string ProtocolVersion,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<string> Extensions);
