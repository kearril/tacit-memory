namespace TacitMemory.Core;

public sealed record SourceView(string? Date, string? Quote);

public sealed record SourceCommentView(string Comment, SourceView Source);
