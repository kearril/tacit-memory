using System.Globalization;
using System.Text;
using ConsoleAppFramework;
using TacitMemory.Core.Search;
using TacitMemory.Core.Service;
using TacitMemory.Host.Api;

namespace TacitMemory.Cli;

/// <summary>Reading and writing memory through the running service: search, pages, workstreams, rules, transcripts and review.</summary>
internal sealed class MemoryCommands(CommandRunner run)
{
    /// <summary>Search pages and transcripts.</summary>
    /// <param name="query">What to look for.</param>
    /// <param name="tag">Only pages with this tag.</param>
    /// <param name="type">Only pages of this type: decision, lesson or reference.</param>
    /// <param name="scope">all, pages or raw.</param>
    /// <param name="limit">How many results, at most.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("search")]
    public Task<int> Search([Argument] string query, string? tag = null, string? type = null, string scope = "all", int? limit = null, bool json = false,
        CancellationToken cancellationToken = default) => run.WithService(async api =>
    {
        var parsed = Enum.TryParse<SearchScope>(scope, ignoreCase: true, out var value) && Enum.IsDefined(value)
            ? value
            : throw new UsageException($"Invalid --scope '{scope}'. Valid values: all, pages, raw.");
        return run.Print<SearchReply>(await api.SendAsync(HttpMethod.Post, "search", new SearchBody(query, parsed, tag, type, limit), cancellationToken), json, reply => reply.Text);
    });

    /// <summary>Print a page.</summary>
    /// <param name="slug">The page's slug.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("page get")]
    public Task<int> PageGet([Argument] string slug, bool json = false, CancellationToken cancellationToken = default) => run.WithService(async api =>
        run.Print<PageDocument>(await api.GetAsync($"pages/{Segment(slug)}", cancellationToken), json, page => page.Text));

    /// <summary>Write a new page. The text comes from --body, --file or standard input; the duplicate check runs first.</summary>
    /// <param name="slug">The new page's slug: lowercase letters, digits and hyphens.</param>
    /// <param name="type">decision, lesson or reference.</param>
    /// <param name="title">The page's title.</param>
    /// <param name="tags">Comma-separated tags.</param>
    /// <param name="sources">Comma-separated sources, such as raw:workstation/claude/2026-12/s1#L4-9.</param>
    /// <param name="body">The page's text.</param>
    /// <param name="file">A UTF-8 file holding the text; on Windows, prefer it to --body for non-English text.</param>
    /// <param name="force">Write even when the duplicate check finds a likely duplicate.</param>
    /// <param name="confirmNoSecret">The text only looks like a secret: write it.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("page new")]
    public Task<int> PageNew([Argument] string slug, string? type = null, string? title = null, string? tags = null, string? sources = null,
        string? body = null, string? file = null, bool force = false, bool confirmNoSecret = false, bool json = false,
        CancellationToken cancellationToken = default) => run.WithService(async api =>
    {
        Require(("--type", type), ("--title", title));
        var page = new PageBody(slug, title, type, run.Body(body, file), CommandRunner.List(tags), CommandRunner.List(sources), Force: force, ConfirmNoSecret: confirmNoSecret);
        return run.Written(await api.SendAsync(HttpMethod.Post, "pages", page, cancellationToken), json);
    });

    /// <summary>Change a page: its text or one section (replaced, or with --append added to), and any header field. Refreshes verified.</summary>
    /// <param name="slug">The page's slug.</param>
    /// <param name="section">Change only this section of the text.</param>
    /// <param name="append">Add the text after the text or section instead of replacing it.</param>
    /// <param name="title">A new title.</param>
    /// <param name="type">A new type: decision, lesson or reference.</param>
    /// <param name="tags">Comma-separated tags to add to the page (union).</param>
    /// <param name="sources">Comma-separated sources to add.</param>
    /// <param name="body">The text.</param>
    /// <param name="file">A UTF-8 file holding the text.</param>
    /// <param name="confirmNoSecret">The text only looks like a secret: write it.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("page update")]
    public Task<int> PageUpdate([Argument] string slug, string? section = null, bool append = false, string? title = null, string? type = null,
        string? tags = null, string? sources = null, string? body = null, string? file = null, bool confirmNoSecret = false, bool json = false,
        CancellationToken cancellationToken = default) => run.WithService(async api =>
    {
        // Header fields alone change no text, so standard input is read only when no field is given.
        var headerOnly = body is null && file is null && (title ?? type ?? tags ?? sources) is not null;
        var page = new PageBody(null, title, type, headerOnly ? null : run.Body(body, file), CommandRunner.List(tags), CommandRunner.List(sources), section, append,
            ConfirmNoSecret: confirmNoSecret);
        return run.Written(await api.SendAsync(HttpMethod.Put, $"pages/{Segment(slug)}", page, cancellationToken), json);
    });

    /// <summary>Confirm a page still holds: refresh its verified date and add sources. Takes no text.</summary>
    /// <param name="slug">The page's slug.</param>
    /// <param name="sources">Comma-separated sources to add.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("page corroborate")]
    public Task<int> PageCorroborate([Argument] string slug, string? sources = null, bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Written(
            await api.SendAsync(HttpMethod.Post, $"pages/{Segment(slug)}/corroborate", new CorroborateBody(CommandRunner.List(sources)), cancellationToken), json));

    /// <summary>Replace a page in one commit: write the new page, naming the old one in supersedes, and mark the old one deprecated.</summary>
    /// <param name="newSlug">The new page's slug.</param>
    /// <param name="oldSlug">The page it replaces.</param>
    /// <param name="type">decision, lesson or reference.</param>
    /// <param name="title">The new page's title.</param>
    /// <param name="tags">Comma-separated tags.</param>
    /// <param name="sources">Comma-separated sources.</param>
    /// <param name="body">The new page's text.</param>
    /// <param name="file">A UTF-8 file holding the text.</param>
    /// <param name="confirmNoSecret">The text only looks like a secret: write it.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("page supersede")]
    public Task<int> PageSupersede([Argument] string newSlug, [Argument] string oldSlug, string? type = null, string? title = null, string? tags = null,
        string? sources = null, string? body = null, string? file = null, bool confirmNoSecret = false, bool json = false,
        CancellationToken cancellationToken = default) => run.WithService(async api =>
    {
        Require(("--type", type), ("--title", title));
        var page = new PageBody(newSlug, title, type, run.Body(body, file), CommandRunner.List(tags), CommandRunner.List(sources), ConfirmNoSecret: confirmNoSecret);
        return run.Written(await api.SendAsync(HttpMethod.Post, $"pages/{Segment(oldSlug)}/supersede", page, cancellationToken), json);
    });

    /// <summary>List pages: slug, type, verified date and title. Deprecated pages only with --deprecated.</summary>
    /// <param name="tag">Only pages with this tag.</param>
    /// <param name="type">Only pages of this type.</param>
    /// <param name="deprecated">Include deprecated pages, marked as such.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("page list")]
    public Task<int> PageList(string? tag = null, string? type = null, bool deprecated = false, bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<PagesReply>(
            await api.GetAsync("pages" + Query(("tag", tag), ("type", type), ("deprecated", deprecated ? "true" : null)), cancellationToken), json,
            reply => reply.Pages.Count == 0 ? "No pages." : string.Join('\n', reply.Pages.Select(page =>
                $"{page.Slug}  {page.Type ?? "-"}  {page.Verified?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-"}  {page.Title}"
                + (page.Deprecated ? "  (deprecated)" : "")))));

    /// <summary>Print a page's git history, newest first, with each change.</summary>
    /// <param name="slug">The page's slug.</param>
    /// <param name="limit">How many commits, at most.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("page history")]
    public Task<int> PageHistory([Argument] string slug, int? limit = null, bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<HistoryReply>(
            await api.GetAsync($"pages/{Segment(slug)}/history" + Query(("limit", Number(limit))), cancellationToken), json, history => history.Text));

    /// <summary>List workstreams with their status and summary.</summary>
    /// <param name="status">Only workstreams in this status: active, paused or done.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("ws list")]
    public Task<int> WorkstreamList(string? status = null, bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<WorkstreamsReply>(
            await api.GetAsync("workstreams" + Query(("status", status)), cancellationToken), json,
            reply => reply.Workstreams.Count == 0 ? "No workstreams." : string.Join('\n', reply.Workstreams.Select(ws => $"{ws.Name}  {ws.Status}  {ws.Summary}"))));

    /// <summary>Print a workstream's handoff.</summary>
    /// <param name="name">The workstream's name.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("ws show")]
    public Task<int> WorkstreamShow([Argument] string name, bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<WorkstreamDocument>(await api.GetAsync($"workstreams/{Segment(name)}", cancellationToken), json, ws => ws.Text));

    /// <summary>Replace one section of a workstream; a workstream that does not exist yet is created from the template.</summary>
    /// <param name="name">The workstream's name.</param>
    /// <param name="section">Background, Conventions, State, or a section of your own.</param>
    /// <param name="summary">A new one-line summary.</param>
    /// <param name="body">The section's text.</param>
    /// <param name="file">A UTF-8 file holding the text.</param>
    /// <param name="confirmNoSecret">The text only looks like a secret: write it.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("ws set")]
    public Task<int> WorkstreamSet([Argument] string name, string? section = null, string? summary = null, string? body = null, string? file = null,
        bool confirmNoSecret = false, bool json = false, CancellationToken cancellationToken = default) => run.WithService(async api =>
    {
        var change = new SectionBody(section ?? throw new UsageException("Missing --section."), run.Body(body, file), summary, confirmNoSecret);
        return run.Written(await api.SendAsync(HttpMethod.Put, $"workstreams/{Segment(name)}/section", change, cancellationToken), json);
    });

    /// <summary>Add a dated line to a workstream's Log; the last 10 are kept.</summary>
    /// <param name="name">The workstream's name.</param>
    /// <param name="body">The log line.</param>
    /// <param name="file">A UTF-8 file holding the text.</param>
    /// <param name="confirmNoSecret">The text only looks like a secret: write it.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("ws log")]
    public Task<int> WorkstreamLog([Argument] string name, string? body = null, string? file = null, bool confirmNoSecret = false, bool json = false,
        CancellationToken cancellationToken = default) => run.WithService(async api =>
        run.Written(await api.SendAsync(HttpMethod.Post, $"workstreams/{Segment(name)}/log", new LogBody(run.Body(body, file), confirmNoSecret), cancellationToken), json));

    /// <summary>Set a workstream's status, and its summary with --summary.</summary>
    /// <param name="name">The workstream's name.</param>
    /// <param name="status">active, paused or done.</param>
    /// <param name="summary">A new one-line summary.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("ws status")]
    public Task<int> WorkstreamStatus([Argument] string name, [Argument] string status, string? summary = null, bool json = false,
        CancellationToken cancellationToken = default) => run.WithService(async api =>
        run.Written(await api.SendAsync(HttpMethod.Put, $"workstreams/{Segment(name)}/status", new StatusBody(status, summary), cancellationToken), json));

    /// <summary>List the domains of persona.md with their triggers.</summary>
    /// <param name="json">Print the service's JSON.</param>
    [Command("rules list")]
    public Task<int> RulesList(bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<DomainsReply>(await api.GetAsync("rules", cancellationToken), json,
            reply => reply.Domains.Count == 0 ? "No domains." : string.Join('\n', reply.Domains.Select(domain => $"{domain.Domain}: {domain.Trigger ?? "(no trigger)"}"))));

    /// <summary>
    /// Print a domain's rules for this machine. Without --client, rules for a client keep their prefix; with it, only
    /// that client's apply. --all prints every rule.
    /// </summary>
    /// <param name="domain">The domain.</param>
    /// <param name="client">Filter for this client too.</param>
    /// <param name="all">Every rule, whatever its prefix.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("rules show")]
    public Task<int> RulesShow([Argument] string domain, string? client = null, bool all = false, bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<DomainRules>(
            await api.GetAsync($"rules/{Segment(domain)}" + Query(("client", client), ("all", all ? "true" : null)), cancellationToken), json, RulesText));

    private static string RulesText(DomainRules rules)
    {
        var text = new StringBuilder($"## Domain: {rules.Domain}\n");
        if (rules.Trigger is not null)
            text.Append($"Trigger: {rules.Trigger}\n");
        foreach (var group in rules.Sections)
        {
            text.Append($"\n### {group.Section}\n");
            foreach (var rule in group.Rules)
                text.Append($"- {rule}\n");
        }
        return text.ToString();
    }

    /// <summary>Add a persona rule: to candidates.md for review, or with --confirmed to persona.md. The duplicate check runs first.</summary>
    /// <param name="section">must, defaults, about or capabilities.</param>
    /// <param name="domain">The rule's domain; a new domain needs --trigger.</param>
    /// <param name="trigger">When a new domain applies.</param>
    /// <param name="when">Where the rule applies, such as workstation,claude|omp.</param>
    /// <param name="confirmed">The user agreed to the rule: write it to persona.md.</param>
    /// <param name="body">The rule.</param>
    /// <param name="file">A UTF-8 file holding the rule.</param>
    /// <param name="force">Write even when the duplicate check finds a likely duplicate.</param>
    /// <param name="confirmNoSecret">The text only looks like a secret: write it.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("rules add")]
    public Task<int> RulesAdd(string? section = null, string? domain = null, string? trigger = null, string? when = null, bool confirmed = false,
        string? body = null, string? file = null, bool force = false, bool confirmNoSecret = false, bool json = false,
        CancellationToken cancellationToken = default) => run.WithService(async api =>
    {
        var rule = new RuleBody(section ?? throw new UsageException("Missing --section."), run.Body(body, file), domain, trigger, when, confirmed, force, confirmNoSecret);
        return run.Written(await api.SendAsync(HttpMethod.Post, "rules", rule, cancellationToken), json);
    });

    /// <summary>List captured sessions: id, last active time, entry count and title.</summary>
    /// <param name="machine">Only this machine's.</param>
    /// <param name="client">Only this client's.</param>
    /// <param name="month">Only this active month's, as YYYY-MM.</param>
    /// <param name="limit">Maximum number of sessions to print.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("raw list")]
    public Task<int> RawList(string? machine = null, string? client = null, string? month = null, int? limit = null, bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<RawSessionsReply>(
            await api.GetAsync("raw" + Query(("machine", machine), ("client", client), ("month", month), ("limit", Number(limit))), cancellationToken), json,
            reply => reply.Sessions.Count == 0 ? "No transcripts." : string.Join('\n', reply.Sessions.Select(session =>
                $"raw:{session.Id}  {session.Ended ?? session.Started ?? "-"}  {session.Entries} entries"
                + (session.Title is { Length: > 0 } title ? $"  {title}" : "")))));

    /// <summary>Print a captured session's entries, a page at a time. An id ending in #L40-52 reads those lines.</summary>
    /// <param name="id">raw:machine/client/YYYY-MM/session, with or without raw:.</param>
    /// <param name="from">The first line, counted from 1.</param>
    /// <param name="limit">How many lines, at most.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("raw show")]
    public Task<int> RawShow([Argument] string id, int? from = null, int? limit = null, bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<RawLines>(
            await api.GetAsync("raw/lines" + Query(("id", id), ("from", Number(from)), ("limit", Number(limit))), cancellationToken), json, lines =>
            {
                var text = new StringBuilder($"raw:{lines.Id} lines {lines.From}-{lines.To} of {lines.Total}\n");
                for (var i = 0; i < lines.Lines.Count; i++)
                    text.Append($"L{lines.From + i}: {lines.Lines[i]}\n");
                return text.ToString();
            }));

    /// <summary>List the candidates in candidates.md, numbered for approve and reject.</summary>
    /// <param name="json">Print the service's JSON.</param>
    [Command("review")]
    public Task<int> Review(bool json = false, CancellationToken cancellationToken = default) => ReviewList(json, cancellationToken);

    /// <summary>List the candidates in candidates.md, numbered for approve and reject.</summary>
    /// <param name="json">Print the service's JSON.</param>
    [Command("review list")]
    public Task<int> ReviewList(bool json = false, CancellationToken cancellationToken = default) =>
        run.WithService(async api => run.Print<CandidatesReply>(await api.GetAsync("candidates", cancellationToken), json,
            reply => reply.Candidates.Count == 0 ? "No candidates." : string.Join('\n', reply.Candidates.Select(candidate =>
                $"{candidate.Number}. [{candidate.Section}{(candidate.Domain is null ? "" : " @" + candidate.Domain)}] "
                + (candidate.Tags is null ? "" : candidate.Tags + " ") + candidate.Text))));

    /// <summary>Move candidates into persona.md, by their numbers in `tacit review list`.</summary>
    /// <param name="numbers">The candidates' numbers.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("review approve")]
    public Task<int> ReviewApprove(bool json = false, CancellationToken cancellationToken = default, [Argument] params int[] numbers) =>
        run.WithService(async api => run.Written(await api.SendAsync(HttpMethod.Post, "candidates/approve", new NumbersBody(Numbers(numbers)), cancellationToken), json));

    /// <summary>Delete candidates, by their numbers in `tacit review list`.</summary>
    /// <param name="numbers">The candidates' numbers.</param>
    /// <param name="json">Print the service's JSON.</param>
    [Command("review reject")]
    public Task<int> ReviewReject(bool json = false, CancellationToken cancellationToken = default, [Argument] params int[] numbers) =>
        run.WithService(async api => run.Written(await api.SendAsync(HttpMethod.Post, "candidates/reject", new NumbersBody(Numbers(numbers)), cancellationToken), json));

    private static int[] Numbers(int[] numbers) =>
        numbers.Length > 0 ? numbers : throw new UsageException("Give the candidates' numbers, as `tacit review list` shows them.");

    private static void Require(params (string Option, string? Value)[] options)
    {
        var missing = options.Where(option => string.IsNullOrWhiteSpace(option.Value)).Select(option => option.Option).ToList();
        if (missing.Count > 0)
            throw new UsageException($"Missing {string.Join(", ", missing)}.");
    }

    // "." and ".." would be resolved away as path steps and reach another endpoint.
    private static string Segment(string value) =>
        value is "." or ".." ? throw new UsageException($"'{value}' is not a name.") : Uri.EscapeDataString(value);

    private static string? Number(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string Query(params (string Name, string? Value)[] parameters)
    {
        var given = new List<string>();
        foreach (var (name, value) in parameters)
        {
            if (value is not null)
                given.Add($"{name}={Uri.EscapeDataString(value)}");
        }
        return given.Count == 0 ? "" : "?" + string.Join('&', given);
    }
}
