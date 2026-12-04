using TacitMemory.Core.Index;
using TacitMemory.Core.Maintenance;
using TacitMemory.Core.Pages;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Retrieval;
using TacitMemory.Core.Workstreams;

namespace TacitMemory.Core;

public sealed class MemoryBrowser
{
    private readonly MaintenanceGate _gate;
    private readonly Func<BrowseRuntime> _runtime;
    private readonly Func<DateOnly> _today;

    internal MemoryBrowser(MaintenanceGate gate, Func<BrowseRuntime> runtime, Func<DateOnly> today)
    {
        _gate = gate;
        _runtime = runtime;
        _today = today;
    }

    public Task<PersonaReport> PersonaAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(memory => PersonaBrowse.Read(memory.Config), cancellationToken);

    public Task<WorkstreamList> WorkstreamsAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(memory => WorkstreamBrowse.List(memory.Config), cancellationToken);

    public Task<WorkstreamBriefView> WorkstreamBriefAsync(string workstream, CancellationToken cancellationToken = default) =>
        ReadAsync(memory => WorkstreamBrowse.Brief(memory.Config, memory.Reader, workstream), cancellationToken);

    public Task<ActivityMonths> ActivityMonthsAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(memory => ActivityBrowse.Months(memory.Config.MemoryPath, _today()), cancellationToken);

    public Task<ActivityMonthView> ActivityMonthAsync(string month, CancellationToken cancellationToken = default) =>
        ReadAsync(memory => ActivityBrowse.Month(memory.Config, memory.Index, _today(), month), cancellationToken);

    public Task<PageList> PagesAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(memory => PageBrowse.List(memory.Config, memory.Index), cancellationToken);

    public Task<PageView> PageAsync(string workstream, string slug, CancellationToken cancellationToken = default) =>
        ReadAsync(memory => PageBrowse.Read(memory.Config, memory.Index, memory.Reader, workstream, slug), cancellationToken);

    public async Task<RecallTraceReport> TraceRecallAsync(RecallTraceRequest request, CancellationToken cancellationToken = default)
    {
        var search = RecallTraceRun.Check(request, _runtime().Config.Language);
        using var hold = await _gate.ReadAsync(cancellationToken);
        var memory = _runtime();
        var trace = await memory.Reader.SearchAsync(search, Usage.NotCounted, cancellationToken);
        return RecallTraceRun.Report(trace, memory.Config);
    }

    private async Task<T> ReadAsync<T>(Func<BrowseRuntime, T> read, CancellationToken cancellationToken)
    {
        using var hold = await _gate.ReadAsync(cancellationToken);
        return read(_runtime());
    }
}

internal sealed record BrowseRuntime(TacitConfig Config, MemoryIndex Index, MemoryReader Reader);
