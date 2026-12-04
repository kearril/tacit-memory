using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Consolidation;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Maintenance;
using TacitMemory.Core.Pages;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Retrieval;
using TacitMemory.Core.Sync;
using TacitMemory.Core.Upkeep;

namespace TacitMemory.Core;

public sealed class ServiceTools
{
    private readonly TacitOptions _options;
    private readonly MaintenanceGate _gate;
    private readonly DerivedUpkeep _upkeep;
    private readonly ServiceLog _log;
    private readonly Func<ToolRuntime> _runtime;

    internal ServiceTools(TacitOptions options, MaintenanceGate gate, DerivedUpkeep upkeep, ServiceLog log, Func<ToolRuntime> runtime)
    {
        _options = options;
        _gate = gate;
        _upkeep = upkeep;
        _log = log;
        _runtime = runtime;
    }

    public async Task<string> ServerInstructionsAsync(CancellationToken cancellationToken = default)
    {
        using var hold = await _gate.ReadAsync(cancellationToken);
        return await _upkeep.InstructionsAsync(cancellationToken);
    }

    public async Task<string> ConsolidationReportAsync(CancellationToken cancellationToken = default)
    {
        using (await _gate.WriteAsync(cancellationToken))
            await _runtime().Sync.RunAsync(SyncTrigger.Report, cancellationToken);
        using var hold = await _gate.ReadAsync(cancellationToken);
        var runtime = _runtime();
        return await ConsolidationResource.RenderAsync(_options, runtime.Config, runtime.Consolidation, cancellationToken);
    }

    public Task<ToolResult> RecallAsync(RecallRequest request, CancellationToken cancellationToken = default) =>
        RecordToolCall("recall", null, Targets(request.Page), () => RecallCoreAsync(request, cancellationToken));

    private async Task<(ToolResult, string)> RecallCoreAsync(RecallRequest request, CancellationToken cancellationToken)
    {
        using var hold = await _gate.ReadAsync(cancellationToken);
        var runtime = _runtime();
        var (result, results) = await runtime.Recall.RunAsync(request, cancellationToken);
        return (result, RecallTool.LogDetails(request, results, runtime.Config.Language));
    }

    public Task<ToolResult> WritePageAsync(WritePageRequest request, CancellationToken cancellationToken = default) =>
        RecordToolCall("write_page", request.Op, Targets(request.Page, request.Hash), () => WritePageCoreAsync(request, cancellationToken));

    private async Task<ToolResult> WritePageCoreAsync(WritePageRequest request, CancellationToken cancellationToken)
    {
        using var hold = await WriteHoldAsync(cancellationToken);
        return await _runtime().Pages.WriteAsync(request, cancellationToken);
    }

    public Task<ToolResult> WriteRecentAsync(WriteRecentRequest request, CancellationToken cancellationToken = default) =>
        RecordToolCall("write_recent", null, Targets(request.Replaces), () => WriteRecentCoreAsync(request, cancellationToken));

    private async Task<ToolResult> WriteRecentCoreAsync(WriteRecentRequest request, CancellationToken cancellationToken)
    {
        using var hold = await WriteHoldAsync(cancellationToken);
        return await _runtime().Recent.WriteAsync(request, cancellationToken);
    }

    public Task<ToolResult> WritePersonaAsync(WritePersonaRequest request, CancellationToken cancellationToken = default) =>
        RecordToolCall("write_persona", request.Op, Targets(request.Hash), () => WritePersonaCoreAsync(request, cancellationToken));

    private async Task<ToolResult> WritePersonaCoreAsync(WritePersonaRequest request, CancellationToken cancellationToken)
    {
        using var hold = await WriteHoldAsync(cancellationToken);
        return await _runtime().Persona.WriteAsync(request, cancellationToken);
    }

    private async Task<Hold> WriteHoldAsync(CancellationToken cancellationToken)
    {
        var hold = await _gate.WriteAsync(cancellationToken);
        try
        {
            await _runtime().Sync.RunAsync(SyncTrigger.BeforeWrite, cancellationToken);
            return hold;
        }
        catch
        {
            hold.Dispose();
            throw;
        }
    }

    private Task<ToolResult> RecordToolCall(string tool, string? op, string targets, Func<Task<ToolResult>> call) =>
        RecordToolCall(tool, op, targets, async () => (await call(), ""));

    private async Task<ToolResult> RecordToolCall(string tool, string? op, string targets, Func<Task<(ToolResult Result, string Details)>> call)
    {
        var started = Stopwatch.GetTimestamp();
        (ToolResult Result, string Details)? done = null;
        try
        {
            done = await call();
            return done.Value.Result;
        }
        finally
        {
            var outcome = done is not { Result: var result } ? LogMessages.ToolAborted
                : result.IsError ? LogMessages.ToolRefused
                : result.Written ? LogMessages.ToolWritten
                : LogMessages.ToolDone;
            _log.Record(
                LogLevel.Information, LogMessages.ToolCall, tool, OpName(op), targets, done?.Details ?? "", outcome.In(_runtime().Config.Language),
                (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private static string Targets(params string?[] names)
    {
        var shown = new List<string>();
        foreach (var name in names)
        {
            if (name is null)
                continue;
            if (PageId.TryParse(name, out var id, out _))
                shown.Add(id.ToString());
            else if (ShortCode.LooksLike(name))
                shown.Add(name);
        }

        return shown.Count == 0 ? "-" : string.Join(' ', shown);
    }

    private static readonly Regex OpShape = new("^[a-z_]{1,32}$", RegexOptions.CultureInvariant);

    private static string OpName(string? op) => op is not null && OpShape.IsMatch(op) ? op : "-";
}

internal sealed record ToolRuntime(
    TacitConfig Config, RecallTool Recall, PageTools Pages, RecentTools Recent, PersonaTools Persona, ConsolidationServices Consolidation,
    MemorySync Sync);
