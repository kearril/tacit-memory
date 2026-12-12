using TacitMemory.Core.Decisions;
using TacitMemory.Core.Documents;
using TacitMemory.Core.Git;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Search;

namespace TacitMemory.Core.Writing;

internal enum WriteStatus
{
    Written,

    /// <summary>The request cannot be done as asked: bad input, a missing or existing target, a secret, a broken file.</summary>
    Refused,

    /// <summary>The gatekeeper found likely duplicates; nothing was written.</summary>
    Blocked,

    /// <summary>The decision model did not answer, so the duplicate check could not run; nothing was written.</summary>
    DecisionDown,
}

internal sealed record WriteResult(WriteStatus Status, string Message, IReadOnlyList<SimilarEntry> Similar)
{
    public static WriteResult Done(string message) => new(WriteStatus.Written, message, []);

    public static WriteResult Refuse(string message) => new(WriteStatus.Refused, message, []);
}

internal sealed record PageInput(
    string Slug,
    string? Title = null,
    string? Type = null,
    string? Body = null,
    IReadOnlyList<string>? Tags = null,
    IReadOnlyList<string>? Sources = null,
    string? Section = null,
    bool Append = false,
    bool Force = false,
    bool ConfirmNoSecret = false);

/// <summary>
/// One write as the main session asked it. Writes are recorded so that, when a pull conflicts with commits not yet
/// pushed, the commits can be dropped and the writes done again on top of the remote.
/// </summary>
internal sealed record WriteOp(
    string Kind,
    PageInput? Page = null,
    string? OldSlug = null,
    IReadOnlyList<string>? Sources = null,
    string? Name = null,
    string? Section = null,
    string? Content = null,
    string? Summary = null,
    string? Status = null,
    bool ConfirmNoSecret = false,
    DateOnly? Date = null,
    string? Id = null)
{
    /// <summary>Git commit trailer carrying <see cref="Id"/> so rebase or amend never triggers a duplicate replay.</summary>
    public const string Trailer = "Tacit-Op";

    public const string PageNew = "page-new";
    public const string PageUpdate = "page-update";
    public const string PageCorroborate = "page-corroborate";
    public const string PageSupersede = "page-supersede";
    public const string WorkstreamSet = "ws-set";
    public const string WorkstreamLog = "ws-log";
    public const string WorkstreamStatus = "ws-status";

    // Retired write kinds kept for skipping old journal entries on replay and rendering historical activity commits.
    public const string RuleAdd = "rule-add";
    public const string ReviewApprove = "review-approve";
    public const string ReviewReject = "review-reject";
}

/// <summary>
/// What the service does around each write: <see cref="AroundAsync"/> runs the write under the sync lock of memory/,
/// after a pull (a failed pull must not stop the write), so no sync or replay interleaves with it;
/// <see cref="Committed"/> learns the commit of a written op, to queue it for push and replay.
/// </summary>
internal sealed record WriteHooks(Func<Func<Task<WriteResult>>, CancellationToken, Task<WriteResult>> AroundAsync, Action<WriteOp> Committed);

/// <summary>
/// The v2 writes of the main session to memory/: pages and workstreams. Each write is checked for secrets, then
/// (page new) by the gatekeeper, and lands as one commit. Nothing here deletes a file or rewrites what the user did not
/// ask for; a file the parser reports problems in is refused rather than re-rendered.
/// </summary>
internal sealed class MemoryWrites(string memoryPath, string machine, TimeProvider time, SearchIndex index, Gatekeeper gatekeeper, WriteHooks? hooks = null)
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    // Set under the lock by the write being run: its op id and resulting commit.
    private string? _currentOpId;
    private string? _lastCommit;

    public Task<WriteResult> NewPageAsync(PageInput input, CancellationToken cancellationToken) =>
        RunAsync(new WriteOp(WriteOp.PageNew, Page: input), cancellationToken);

    /// <summary>Replaces the body (or one section) of a page, or appends to it; tags and sources are added, verified is today.</summary>
    public Task<WriteResult> UpdatePageAsync(PageInput input, CancellationToken cancellationToken) =>
        RunAsync(new WriteOp(WriteOp.PageUpdate, Page: input), cancellationToken);

    /// <summary>Confirms a page still holds: adds sources and sets verified to today, without touching the body.</summary>
    public Task<WriteResult> CorroboratePageAsync(string slug, IReadOnlyList<string> sources, bool confirmNoSecret, CancellationToken cancellationToken) =>
        RunAsync(new WriteOp(WriteOp.PageCorroborate, Page: new PageInput(slug), Sources: sources, ConfirmNoSecret: confirmNoSecret), cancellationToken);

    /// <summary>
    /// Writes the new page (created, or updated when it exists) with supersedes naming the old one, and marks the old page
    /// deprecated, in one commit. The old page must exist; nothing is deleted.
    /// </summary>
    public Task<WriteResult> SupersedePageAsync(PageInput input, string oldSlug, CancellationToken cancellationToken) =>
        RunAsync(new WriteOp(WriteOp.PageSupersede, Page: input, OldSlug: oldSlug), cancellationToken);

    /// <summary>Replaces one section of a workstream, creating the workstream from the template when it does not exist.</summary>
    public Task<WriteResult> SetWorkstreamAsync(string name, string section, string content, string? summary, bool confirmNoSecret, CancellationToken cancellationToken) =>
        RunAsync(new WriteOp(WriteOp.WorkstreamSet, Name: name, Section: section, Content: content, Summary: summary, ConfirmNoSecret: confirmNoSecret), cancellationToken);

    /// <summary>Appends handoff lines to the Log of a workstream, dated and signed by this machine, keeping the latest ten.</summary>
    public Task<WriteResult> LogWorkstreamAsync(string name, string content, bool confirmNoSecret, CancellationToken cancellationToken) =>
        RunAsync(new WriteOp(WriteOp.WorkstreamLog, Name: name, Content: content, ConfirmNoSecret: confirmNoSecret), cancellationToken);

    public Task<WriteResult> SetWorkstreamStatusAsync(string name, string status, string? summary, CancellationToken cancellationToken) =>
        RunAsync(new WriteOp(WriteOp.WorkstreamStatus, Name: name, Status: status, Summary: summary), cancellationToken);

    /// <summary>
    /// Does a recorded write again after its commit was dropped, without the gatekeeper (it passed it once) but with the
    /// secret check, and dated as first written. Returns the new commit, or null when the write no longer applies or
    /// changed nothing. Only for the memory sync, which holds the lock every write runs under.
    /// </summary>
    public async Task<(WriteResult Result, string? Commit)> ReplayAsync(WriteOp op, CancellationToken cancellationToken)
    {
        if (op.Kind is WriteOp.RuleAdd or WriteOp.ReviewApprove or WriteOp.ReviewReject)
            return (WriteResult.Done($"Skipped retired write: {op.Kind}."), null);

        var replayed = op with { Page = op.Page is null ? null : op.Page with { Force = true } };
        _currentOpId = replayed.Id;
        _lastCommit = null;
        try
        {
            var result = await DispatchAsync(replayed, cancellationToken);
            return (result, result.Status == WriteStatus.Written ? _lastCommit : null);
        }
        finally
        {
            _currentOpId = null;
        }
    }

    private async Task<WriteResult> RunAsync(WriteOp op, CancellationToken cancellationToken)
    {
        op = op with { Id = op.Id ?? Guid.NewGuid().ToString("N"), Date = Today };
        async Task<WriteResult> Write()
        {
            _currentOpId = op.Id;
            _lastCommit = null;
            try
            {
                var result = await DispatchAsync(op, cancellationToken);
                if (result.Status == WriteStatus.Written && _lastCommit is not null)
                    hooks?.Committed(op);
                return result;
            }
            finally
            {
                _currentOpId = null;
            }
        }

        if (hooks is not null)
            return await hooks.AroundAsync(Write, cancellationToken);

        await _lock.WaitAsync(cancellationToken);
        try
        {
            return await Write();
        }
        finally
        {
            _lock.Release();
        }
    }

    private Task<WriteResult> DispatchAsync(WriteOp op, CancellationToken cancellationToken) => op.Kind switch
    {
        WriteOp.PageNew when op.Page is { } page => DoNewPageAsync(page, cancellationToken),
        WriteOp.PageUpdate when op.Page is { } page => DoUpdatePageAsync(page, cancellationToken),
        WriteOp.PageCorroborate when op.Page is { } page => DoCorroboratePageAsync(page.Slug, op.Sources ?? [], op.ConfirmNoSecret, cancellationToken),
        WriteOp.PageSupersede when op.Page is { } page && op.OldSlug is { } old => DoSupersedePageAsync(page, old, cancellationToken),
        WriteOp.WorkstreamSet when op.Name is not null => DoSetWorkstreamAsync(op, cancellationToken),
        WriteOp.WorkstreamLog when op.Name is not null => DoLogWorkstreamAsync(op, cancellationToken),
        WriteOp.WorkstreamStatus when op.Name is not null => DoSetWorkstreamStatusAsync(op, cancellationToken),
        _ => Task.FromResult(WriteResult.Refuse($"Not a write: {op.Kind}.")),
    };

    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    private string PagePath(string slug) => Path.Combine(memoryPath, "pages", slug + ".md");

    private string WorkstreamPath(string name) => Path.Combine(memoryPath, "workstreams", name + ".md");

    private async Task<WriteResult> DoNewPageAsync(PageInput input, CancellationToken cancellationToken)
    {
        if (!Markdown.IsSlug(input.Slug))
            return WriteResult.Refuse($"\"{input.Slug}\" is not a page slug: use a-z, 0-9 and '-'.");
        if (File.Exists(PagePath(input.Slug)))
            return WriteResult.Refuse($"Page {input.Slug} exists. Use page update, page corroborate or page supersede instead.");
        if (string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Body))
            return WriteResult.Refuse("A new page needs a title and a body.");
        if (input.Type is null || !PageText.Types.Contains(input.Type))
            return WriteResult.Refuse($"A new page needs a type: one of {string.Join(", ", PageText.Types)}.");
        if (Secrets(input) is { } secret)
            return secret;

        if (!input.Force)
        {
            var gate = await gatekeeper.CheckPageAsync(input.Slug, input.Title, input.Body, cancellationToken);
            if (Stopped(gate) is { } stopped)
                return stopped;
        }

        var body = PageEdit.AddSources(MarkdownEdit.Lines(input.Body), input.Sources ?? []);
        var fields = new PageFields(input.Title.Trim(), input.Type, Distinct(input.Tags), Today, [], false);
        var note = await WriteAsync([(PagePath(input.Slug), PageEdit.Compose(fields, body))], $"page: new {input.Slug}", cancellationToken);
        index.SyncPage(input.Slug);
        return WriteResult.Done($"Created page {input.Slug}.{note}");
    }

    private async Task<WriteResult> DoUpdatePageAsync(PageInput input, CancellationToken cancellationToken)
    {
        if (input.Section is { } heading && Heading(heading) is { } badHeading)
            return badHeading;
        if (ReadPage(input.Slug) is not ({ } text, { } page))
            return Missing(input.Slug);
        if (Broken(page.Problems, $"pages/{input.Slug}.md") is { } broken)
            return broken;
        if (Secrets(input) is { } secret)
            return secret;

        var body = MarkdownEdit.Body(text);
        if (input.Body is { } content && content.Trim().Length > 0)
            body = input.Section is { } name ? WithSection(body, page, name, content, input.Append) : WithBody(body, content, input.Append);
        body = PageEdit.AddSources(body, input.Sources ?? []);
        if (input.Type is { } type && !PageText.Types.Contains(type))
            return WriteResult.Refuse($"Type must be one of {string.Join(", ", PageText.Types)}.");
        var current = PageFields.Of(page, Today);
        var fields = current with
        {
            Title = string.IsNullOrWhiteSpace(input.Title) ? current.Title : input.Title.Trim(),
            Type = input.Type ?? current.Type,
            Tags = Distinct([.. page.Tags, .. input.Tags ?? []]),
            Verified = Today,
        };
        var note = await WriteAsync([(PagePath(input.Slug), PageEdit.Compose(fields, body))], $"page: update {input.Slug}", cancellationToken);
        index.SyncPage(input.Slug);
        return WriteResult.Done($"Updated page {input.Slug}.{note}");
    }

    private async Task<WriteResult> DoCorroboratePageAsync(string slug, IReadOnlyList<string> sources, bool confirmNoSecret, CancellationToken cancellationToken)
    {
        if (ReadPage(slug) is not ({ } text, { } page))
            return Missing(slug);
        if (Broken(page.Problems, $"pages/{slug}.md") is { } broken)
            return broken;
        if (!confirmNoSecret && Secrets([new WrittenText("sources", string.Join('\n', sources))]) is { } secret)
            return secret;

        var body = PageEdit.AddSources(MarkdownEdit.Body(text), sources);
        var fields = PageFields.Of(page, Today) with { Verified = Today };
        var note = await WriteAsync([(PagePath(slug), PageEdit.Compose(fields, body))], $"page: corroborate {slug}", cancellationToken);
        index.SyncPage(slug);
        return WriteResult.Done($"Corroborated page {slug}.{note}");
    }

    private async Task<WriteResult> DoSupersedePageAsync(PageInput input, string oldSlug, CancellationToken cancellationToken)
    {
        if (input.Slug == oldSlug)
            return WriteResult.Refuse("A page cannot supersede itself.");
        if (ReadPage(oldSlug) is not ({ } oldText, { } oldPage))
            return Missing(oldSlug);
        if (Broken(oldPage.Problems, $"pages/{oldSlug}.md") is { } oldBroken)
            return oldBroken;
        if (Secrets(input) is { } secret)
            return secret;

        string newText;
        if (ReadPage(input.Slug) is ({ } existingText, { } existing))
        {
            if (Broken(existing.Problems, $"pages/{input.Slug}.md") is { } broken)
                return broken;
            var body = MarkdownEdit.Body(existingText);
            if (input.Body is { } content && content.Trim().Length > 0)
                body = WithBody(body, content, append: input.Append);
            var fields = PageFields.Of(existing, Today) with
            {
                Tags = Distinct([.. existing.Tags, .. input.Tags ?? []]),
                Verified = Today,
                Supersedes = Distinct([.. existing.Supersedes, oldSlug]),
                Deprecated = false,
            };
            newText = PageEdit.Compose(fields, PageEdit.AddSources(body, input.Sources ?? []));
        }
        else
        {
            if (!Markdown.IsSlug(input.Slug))
                return WriteResult.Refuse($"\"{input.Slug}\" is not a page slug: use a-z, 0-9 and '-'.");
            if (string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Body) || input.Type is null || !PageText.Types.Contains(input.Type))
                return WriteResult.Refuse($"Page {input.Slug} does not exist yet, so it needs a title, a body and a type ({string.Join(", ", PageText.Types)}).");
            var fields = new PageFields(input.Title.Trim(), input.Type, Distinct(input.Tags), Today, [oldSlug], false);
            newText = PageEdit.Compose(fields, PageEdit.AddSources(MarkdownEdit.Lines(input.Body), input.Sources ?? []));
        }

        // Reverting a decision (b superseded a, now a supersedes b) must not leave the two pages superseding each other.
        var oldFields = PageFields.Of(oldPage, Today) with { Deprecated = true, Supersedes = oldPage.Supersedes.Where(slug => slug != input.Slug).ToList() };
        var note = await WriteAsync(
            [(PagePath(input.Slug), newText), (PagePath(oldSlug), PageEdit.Compose(oldFields, MarkdownEdit.Body(oldText)))],
            $"page: supersede {oldSlug} with {input.Slug}",
            cancellationToken);
        index.SyncPage(input.Slug);
        index.SyncPage(oldSlug);
        return WriteResult.Done($"Page {input.Slug} supersedes {oldSlug}, which is now deprecated.{note}");
    }

    private Task<WriteResult> DoSetWorkstreamAsync(WriteOp op, CancellationToken cancellationToken)
    {
        var section = op.Section ?? "";
        var content = op.Content ?? "";
        return Heading(section) is { } refused
            ? Task.FromResult(refused)
            : EditWorkstreamAsync(op.Name!, op.ConfirmNoSecret ? null : section + "\n" + content + "\n" + op.Summary, $"ws: set {op.Name} {section.Trim()}",
                body => MarkdownEdit.SetSection(body, section.Trim(), content), op.Summary, null, cancellationToken);
    }

    private Task<WriteResult> DoLogWorkstreamAsync(WriteOp op, CancellationToken cancellationToken) =>
        EditWorkstreamAsync(op.Name!, op.ConfirmNoSecret ? null : op.Content, $"ws: log {op.Name}",
            body => WorkstreamEdit.AppendLog(body, op.Content ?? "", op.Date ?? Today, machine), null, null, cancellationToken);

    private Task<WriteResult> DoSetWorkstreamStatusAsync(WriteOp op, CancellationToken cancellationToken) =>
        op.Status is { } status && WorkstreamText.Statuses.Contains(status)
            ? EditWorkstreamAsync(op.Name!, op.Summary, $"ws: status {op.Name} {status}", body => body, op.Summary, status, cancellationToken)
            : Task.FromResult(WriteResult.Refuse($"Status must be one of {string.Join(", ", WorkstreamText.Statuses)}."));

    private async Task<WriteResult> EditWorkstreamAsync(
        string name, string? checkedText, string message, Func<List<string>, List<string>> edit, string? newSummary, string? status,
        CancellationToken cancellationToken)
    {
        if (newSummary?.Contains('\n') == true)
            return WriteResult.Refuse("A summary is one line.");
        if (!Markdown.IsSlug(name))
            return WriteResult.Refuse($"\"{name}\" is not a workstream name: use a-z, 0-9 and '-'.");
        if (checkedText is not null && Secrets([new WrittenText("text", checkedText)]) is { } secret)
            return secret;
        var path = WorkstreamPath(name);
        if ((File.Exists(path) ? Read(path) : WorkstreamEdit.Skeleton()) is not { } text)
            return Unreadable($"workstreams/{name}.md");
        var workstream = WorkstreamText.Parse(text);
        if (Broken(workstream.Problems, $"workstreams/{name}.md") is { } broken)
            return broken;

        var body = edit(MarkdownEdit.Body(text));
        var lines = Markdown.Lines(text);
        var summary = newSummary?.Trim() ?? Markdown.ReadFrontMatter(lines).Scalar("summary")?.Trim();
        var note = await WriteAsync([(path, WorkstreamEdit.Compose(status ?? workstream.Status ?? "active", summary, body))], message, cancellationToken);
        return WriteResult.Done($"Updated workstream {name}.{note}");
    }

    private static WriteResult? Stopped(GateResult gate) => gate.Verdict switch
    {
        GateVerdict.Similar => new WriteResult(WriteStatus.Blocked,
            "Not written: this looks like an existing entry. Update or corroborate it, supersede it, or add --force if it is a separate matter.",
            gate.Similar),
        GateVerdict.DecisionDown => new WriteResult(WriteStatus.DecisionDown,
            "Not written: the decision model did not answer, so duplicates could not be checked. Try again later, or check yourself and add --force.",
            []),
        _ => null,
    };

    private static WriteResult? Secrets(PageInput input) =>
        input.ConfirmNoSecret
            ? null
            : Secrets([
                new WrittenText("title", input.Title ?? ""),
                new WrittenText("body", input.Body ?? ""),
                new WrittenText("tags", string.Join(' ', input.Tags ?? [])),
                new WrittenText("sources", string.Join('\n', input.Sources ?? [])),
                new WrittenText("section", input.Section ?? ""),
            ]);

    private static WriteResult? Heading(string name) =>
        name.Trim().Length == 0 || name.Contains('\n') ? WriteResult.Refuse("A section name is one non-empty line.") : null;

    private static WriteResult? Secrets(IReadOnlyList<WrittenText> texts) =>
        CredentialCheck.Find(texts) is { Count: > 0 } found
            ? WriteResult.Refuse(string.Join('\n', found)
                + "\nRemove the secret and write again. If it is not a real secret (an example, a hash), add --confirm-no-secret.")
            : null;

    private static WriteResult? Broken(IReadOnlyList<Formats.FormatIssue> problems, string file) =>
        problems.Count == 0
            ? null
            : WriteResult.Refuse($"{file} has format problems; fix them first:\n" + string.Join('\n', problems.Select(problem => $"- {problem.Location}: {problem.Description}")));

    private static WriteResult Missing(string slug) => WriteResult.Refuse($"Page {slug} does not exist.");

    private (string Text, PageText Page)? ReadPage(string slug) =>
        Markdown.IsSlug(slug) && File.Exists(PagePath(slug)) && Read(PagePath(slug)) is { } text ? (text, PageText.Parse(text)) : null;

    private static List<string> WithBody(List<string> body, string content, bool append)
    {
        var (others, sources) = PageEdit.SplitSources(body);
        var replaced = append ? [.. TrimmedEnd(others), "", .. MarkdownEdit.Lines(content)] : MarkdownEdit.Lines(content);
        return sources is null ? replaced : MarkdownEdit.SetSection(replaced, PageEdit.SourcesSection, sources);
    }

    private static List<string> WithSection(List<string> body, PageText page, string name, string content, bool append)
    {
        var existing = page.Sections.FirstOrDefault(section => string.Equals(section.Name, name, StringComparison.OrdinalIgnoreCase));
        var text = append && existing is { Body.Length: > 0 } ? existing.Body + "\n\n" + content.Trim() : content;
        return MarkdownEdit.SetSection(body, existing?.Name ?? name, text);
    }

    private static List<string> TrimmedEnd(List<string> lines)
    {
        var copy = lines.ToList();
        MarkdownEdit.TrimEnd(copy);
        return copy;
    }

    private static List<string> Distinct(IEnumerable<string>? items) =>
        (items ?? []).Select(item => item.Trim()).Where(item => item.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    // "" for a file that does not exist yet; null for one that is not valid UTF-8, which must not be rewritten from nothing.
    private static string? Read(string path) => !File.Exists(path) ? "" : TextFile.Read(path)?.Text;

    private static WriteResult Unreadable(string file) =>
        WriteResult.Refuse($"{file} is not valid UTF-8; save it as UTF-8 first.");

    /// <summary>
    /// Writes the files that change and commits them. A failed commit leaves the files saved and says so: they are
    /// committed with the next write to them.
    /// </summary>
    private async Task<string> WriteAsync(IReadOnlyList<(string Path, string Text)> files, string message, CancellationToken cancellationToken)
    {
        var changed = files.Where(file => !File.Exists(file.Path) || TextFile.Read(file.Path) is not { } current || current.Text != file.Text).ToList();
        if (changed.Count == 0)
            return " Nothing changed.";
        foreach (var (path, text) in changed)
            TextFile.Write(path, text, hasBom: false);
        var git = new GitCli(memoryPath);
        if (!git.IsRepositoryRoot())
            return "";
        var paths = changed.Select(file => Path.GetRelativePath(memoryPath, file.Path).Replace('\\', '/')).ToArray();
        try
        {
            // Once files are on disk, finish the local commit without cancellation so a killed git never leaves index.lock behind.
            await git.RunAsync(CancellationToken.None, ["add", "--", .. paths]);
            string[] commitArgs = _currentOpId is { Length: > 0 } opId
                ? ["commit", "--quiet", "-m", message, "-m", $"{WriteOp.Trailer}: {opId}", "--", .. paths]
                : ["commit", "--quiet", "-m", message, "--", .. paths];
            await git.RunAsync(CancellationToken.None, commitArgs);
            _lastCommit = (await git.RunAsync(CancellationToken.None, "rev-parse", "HEAD")).Trim();
            return "";
        }
        catch (TacitException exception) when (exception.Error == TacitError.GitFailed)
        {
            return $" Not committed: the file is saved, but git failed ({exception.Message}). It is committed with the next write to it.";
        }
    }
}
