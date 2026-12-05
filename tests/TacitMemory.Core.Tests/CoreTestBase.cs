using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace TacitMemory.Core.Tests;

public abstract class CoreTestBase : IDisposable
{
    private protected TestHome Home { get; } = new();

    protected ConcurrentQueue<string> Notices { get; } = new();

    private ModelDouble? _models;
    private MemoryService? _service;

    private protected ModelDouble Models => _models ??= new ModelDouble();

    protected MemoryService Service => _service ??= Home.Tacit().OpenService(Notices.Enqueue, NullLoggerFactory.Instance);

    protected string Memory => Home.DefaultMemory;

    protected string PagePath(string page) => Path.Combine(Memory, "pages", page + ".md");

    protected string Git(params string[] args) => TestHome.Git(Memory, args);

    protected void InitReady(string extraConfig = "", bool withModels = false, MemoryLanguage language = MemoryLanguage.Zh) =>
        Home.InitReady(extraConfig, withModels ? Models : null, language);

    protected MemoryService OpenService(ILoggerFactory? loggerFactory = null)
    {
        _service?.Dispose();
        _service = Home.Tacit().OpenService(Notices.Enqueue, loggerFactory ?? NullLoggerFactory.Instance);
        return _service;
    }

    protected void CloseService()
    {
        _service?.Dispose();
        _service = null;
    }

    protected void WriteMemoryFile(string relativePath, string content)
    {
        var full = Path.Combine(Memory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content.ReplaceLineEndings("\n"));
    }

    protected void CommitAll(string message)
    {
        Git("add", "-A");
        Git("commit", "--allow-empty", "-m", message);
    }

    protected static WritePageRequest PageRequest(
        string page,
        string title = "数据库升级后扩展丢失",
        string type = ToolValues.PageTypes.Incident,
        string[]? aliases = null,
        PageSectionInput[]? sections = null,
        string[]? related = null,
        string[]? supersedes = null) => new()
        {
            Op = "create",
            Page = page,
            Title = title,
            Type = type,
            Aliases = aliases ?? ["全文检索插件失效", "升级后搜索不到中文"],
            Sections = sections ?? [new("现象", "升级后中文搜索没有结果。"), new("根因", "PGroonga 扩展没有随升级重装。")],
            Related = related,
            Supersedes = supersedes,
        };

    protected Task<ToolResult> CreatePageAsync(
        string page,
        string title = "数据库升级后扩展丢失",
        string? body = null,
        string type = ToolValues.PageTypes.Work,
        string[]? aliases = null,
        PageSectionInput[]? sections = null,
        string[]? related = null,
        string[]? supersedes = null) => Service.Tools.WritePageAsync(PageRequest(
            page,
            title,
            type,
            aliases ?? [title + "的坑", title + "问题"],
            sections ?? [new("现象", body ?? "升级后中文搜索没有结果。")],
            related,
            supersedes));

    protected Task<ToolResult> RecallAsync(
        string? query = null,
        string? page = null,
        string? workstream = null,
        string? kind = null,
        string? domain = null,
        string? from = null,
        string? to = null) => Service.Tools.RecallAsync(new RecallRequest
        {
            Query = query,
            Page = page,
            Workstream = workstream,
            Kind = kind,
            Domain = domain,
            From = from,
            To = to,
        });

    protected static string ReportSection(string report, string title)
    {
        var heading = $"### {title}\n";
        var start = report.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing report section '{title}' in:\n{report}");
        var bodyStart = start + heading.Length;
        var next = report.IndexOf("\n### ", bodyStart, StringComparison.Ordinal);
        var nextPart = report.IndexOf("\n## ", bodyStart, StringComparison.Ordinal);
        var end = (next, nextPart) switch
        {
            ( >= 0, >= 0) => Math.Min(next, nextPart),
            ( >= 0, _) => next,
            (_, >= 0) => nextPart,
            _ => report.Length,
        };
        return report[bodyStart..end].TrimEnd();
    }

    protected static Dictionary<string, double> PickOption(
        IReadOnlyDictionary<string, string> options,
        Func<string, bool> match,
        double probability)
    {
        var none = options.Keys.Last();
        var picked = options.FirstOrDefault(pair => pair.Key != none && match(pair.Value)).Key;
        var rest = picked is null ? 0d : 1d - probability;
        return options.Keys.ToDictionary(key => key, key =>
        {
            if (picked is null)
                return key == none ? 1d : 0d;
            if (key == picked)
                return probability;
            return key == none ? rest : 0d;
        });
    }

    protected virtual void DisposeResources()
    {
    }

    public void Dispose()
    {
        _models?.ReleaseDecisions();
        _models?.ReleaseEmbeddings();
        _service?.Dispose();
        DisposeResources();
        _models?.Dispose();
        Home.Dispose();
    }
}
