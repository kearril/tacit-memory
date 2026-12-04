using TacitMemory.Core.Index;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Retrieval;

internal enum Usage
{
    Counted,
    NotCounted,
}

internal sealed record PageReading(PageDocument? Document, ToolResult? Refusal);

internal sealed record BriefReading(WorkstreamBrief.Parts Parts, string Text);

internal sealed class MemoryReader(MemoryIndex index, PageTools pages, RecallPipeline pipeline, WorkstreamBrief brief)
{
    public async Task<RecallTrace> SearchAsync(RecallSearch search, Usage usage, CancellationToken cancellationToken)
    {
        index.SyncAllIfStale();
        var trace = await pipeline.RunAsync(search, cancellationToken);
        if (usage == Usage.Counted)
            index.RecordReturns([.. trace.Returned.Select(hit => hit.Id)]);
        return trace;
    }

    public PageReading Page(PageId id, Usage usage)
    {
        var (document, refusal) = pages.Load(id);
        if (document is null)
            return new PageReading(null, refusal);
        index.SyncPage(id);
        if (usage == Usage.Counted)
            index.RecordPageRead(id);
        return new PageReading(document, null);
    }

    public BriefReading? Brief(string workstream, DateOnly? from, DateOnly? to, Usage usage)
    {
        if (brief.Gather(workstream, from, to) is not { } parts)
            return null;
        var (text, listed) = brief.Compose(parts);
        if (usage == Usage.Counted)
            index.RecordPagesListed(listed);
        return new BriefReading(parts, text);
    }
}
