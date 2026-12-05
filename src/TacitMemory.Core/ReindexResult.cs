namespace TacitMemory.Core;

public sealed record ReindexResult(
    int Files,
    int Units,
    int Vectors,
    IReadOnlyList<string> SkippedFiles,
    bool VectorsPending,
    long ElapsedMilliseconds,
    string Report);
