using System.Globalization;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Consolidation;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Models;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Status;
using TacitMemory.Core.Updates;
using TacitMemory.Core.Upkeep;

namespace TacitMemory.Core;

public sealed class ServiceReports
{
    private readonly TacitOptions _options;
    private readonly DateTimeOffset _startedAt;
    private readonly DerivedUpkeep _upkeep;
    private readonly Func<ReportRuntime> _runtime;
    private readonly Func<ExtraListenerStatus?> _extraListener;
    private readonly ReleaseCheck _releases;

    internal ServiceReports(
        TacitOptions options, DateTimeOffset startedAt, DerivedUpkeep upkeep, Func<ReportRuntime> runtime, Func<ExtraListenerStatus?> extraListener,
        ReleaseCheck releases)
    {
        _releases = releases;
        _options = options;
        _startedAt = startedAt;
        _upkeep = upkeep;
        _runtime = runtime;
        _extraListener = extraListener;
    }

    private MemoryLanguage Language => _runtime().Config.Language;

    public Task<StatusReport> StatusAsync(Uri endpoint, CancellationToken cancellationToken = default)
    {
        var runtime = _runtime();
        var uptime = _options.Time.GetUtcNow() - _startedAt;
        return StatusReporter.RunningAsync(
            _options, runtime.Config, endpoint, ProductVersion.Current, uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime, runtime.Models.Statuses,
            _extraListener(), PromptProblems(), cancellationToken);
    }

    private IReadOnlyList<PromptProblem> PromptProblems()
    {
        var problems = _upkeep.PromptState.Problems;
        return [.. Enum.GetValues<PromptName>().Where(problems.ContainsKey).Select(name => new PromptProblem(name, problems[name]))];
    }

    public Task<ActivityReport> ActivityAsync(CancellationToken cancellationToken = default) =>
        ActivityCounts.ReadAsync(_runtime().Config, _options.Today, cancellationToken);

    public async Task<ConsolidationDue> ConsolidationDueAsync(CancellationToken cancellationToken = default)
    {
        var config = _runtime().Config;
        var summary = await ConsolidationSummary.ReadAsync(config, _options.Today, cancellationToken);
        return new ConsolidationDue(summary.IsDue(config.Consolidation));
    }

    /// <summary>
    /// The latest stable release on GitHub, kept for five hours. <paramref name="refresh"/> asks GitHub now and fails with
    /// the reason when that fails; otherwise a failure answers the last release found, if there is one.
    /// </summary>
    public Task<LatestRelease> LatestReleaseAsync(bool refresh = false, CancellationToken cancellationToken = default) =>
        _releases.LatestAsync(refresh, Language, cancellationToken);

    public ServiceLogDays LogDays() => new(_options.Today, ServiceLogReader.Days(_options.TacitHome));

    public ServiceLogDay ServiceLog(string date, string? after = null)
    {
        var language = Language;
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            throw new TacitException(TacitError.RequestInvalid, RequestMessages.LogDateInvalid.Format(language, date));
        var skip = 0;
        if (after is not null && !int.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out skip))
            throw new TacitException(TacitError.RequestInvalid, RequestMessages.LogAfterInvalid.Format(language, after));
        var today = _options.Today;
        var entries = ServiceLogReader.Read(_options.TacitHome, day)
            ?? (day == today ? [] : throw new TacitException(TacitError.LogDateNotFound, RequestMessages.LogDateNotFound.Format(language, date)));
        return new ServiceLogDay(day, today, [.. entries.Skip(skip)], entries.Count);
    }

    public async Task<ProbeReport> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var config = ConfigLoader.Read(_options);
        var results = await ModelProbe.RunAsync(config, [.. ModelRoles.All], _options.ModelClock, cancellationToken);
        return new ProbeReport(results, ProbeLines.Build(config.Language, results, explicitTargets: false));
    }
}

internal sealed record ReportRuntime(TacitConfig Config, AuxiliaryModels Models);
