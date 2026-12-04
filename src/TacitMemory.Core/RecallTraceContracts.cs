using TacitMemory.Core.Index;
using TacitMemory.Core.Retrieval;

namespace TacitMemory.Core;

public sealed record RecallTraceRequest(
    string? Query,
    string? Workstream = null,
    string? From = null,
    string? To = null,
    string? Kind = null,
    double? MinRerankScore = null,
    int? TopK = null,
    int? Candidates = null);

public sealed record RecallTraceReport(
    TraceSettings Settings,
    FullTextMethod FullText,
    TraceModel Embedding,
    TraceModel Reranker,
    TraceCounts Counts,
    IReadOnlyList<TraceResult> Results,
    string Text,
    IReadOnlyList<string> Notes,
    IReadOnlyList<TraceUnit> Units);

public sealed record TraceSettings(TraceSetting MinRerankScore, TraceSetting TopK, TraceSetting Candidates);

public sealed record TraceSetting(double Value, double Configured);

public sealed record TraceModel(bool Configured, bool Answered, bool CoolingDown, double? Milliseconds);

public sealed record TraceCounts(int FullText, int Vector, int Fused, int Reranked, int Passed, int Results);

public sealed record TraceResult(
    int Number,
    string Kind,
    string? Page,
    string? Title,
    string? Date,
    string? Code,
    string? Period,
    string Workstream,
    IReadOnlyList<TraceSection> Sections,
    string? Text,
    PageType? PageType = null,
    bool Overturned = false,
    IReadOnlyList<string>? SupersededBy = null);

public sealed record TraceSection(string Name, RecognizedSection? Recognized);

public sealed record TraceUnit(
    string Kind,
    string Source,
    string? Section,
    string? Code,
    string? Date,
    string Workstream,
    string Text,
    int? FullTextRank,
    double? Bm25,
    int? VectorRank,
    double? Distance,
    double Rrf,
    int FusedRank,
    double? RerankScore,
    UnitFate Fate,
    int? Result,
    GraphOrigin GraphOrigin = GraphOrigin.None,
    double? FinalScore = null,
    bool Overturned = false);
