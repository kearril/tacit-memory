using System.Text.Json.Serialization;

namespace TacitMemory.Core;

public enum ModelRole
{
    Embedding,
    Reranker,
    Decision,
}

public enum ProbeOutcome
{
    Succeeded,

    Unconfigured,

    Failed,
}

public enum ProbeFailure
{
    HttpStatus,

    WrongFormat,

    Network,

    Timeout,
}

public sealed record ProbeResult(
    ModelRole Role,
    ProbeOutcome Outcome,
    ProbeFailure? Failure,
    int? StatusCode,
    string? ResponseBody,
    [property: JsonIgnore] TimeSpan Elapsed)
{
    public long ElapsedMilliseconds => (long)Math.Round(Elapsed.TotalMilliseconds);
}

public sealed record ProbeReport(IReadOnlyList<ProbeResult> Results, IReadOnlyList<ProbeReportLine> Lines);

public sealed record ProbeReportLine(string Text, StatusLevel? Level);
