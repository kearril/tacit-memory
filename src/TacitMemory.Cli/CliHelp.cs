using System.Text;
using TacitMemory.Core;

namespace TacitMemory.Cli;

internal sealed record HelpArg(string Name, string Description);

internal sealed record HelpOption(
    string Name,
    string? Placeholder,
    string Description,
    bool Required = false,
    string? Default = null)
{
    public bool IsFlag => Placeholder is null;
}

internal sealed record HelpCommand(
    string Name,
    string Summary,
    string Description,
    string Usage,
    IReadOnlyList<HelpArg> Arguments,
    IReadOnlyList<HelpOption> Options,
    IReadOnlyList<string> Examples,
    IReadOnlyList<string>? Notes = null,
    bool RequiresArguments = false);

internal sealed record HelpGroup(
    string Name,
    string Description,
    IReadOnlyList<string> Subcommands,
    string? DirectCommand = null);

/// <summary>
/// Single source of truth for CLI command discovery, canonical command names, and three-level help rendering
/// (root overview, command group, and individual subcommand).
/// </summary>
internal static class CliHelp
{
    private const string BodyTextNote =
        "Body text is read from --body, --file, or standard input in that order. On Windows, prefer --file for non-English text.";

    private static readonly HelpOption JsonOption = new("--json", null, "Print raw JSON from the service");
    private static readonly HelpOption BodyOption = new("--body", "<text>", "Text content");
    private static readonly HelpOption FileOption = new("--file", "<path>", "Read UTF-8 text from a file");
    private static readonly HelpOption ForceOption = new("--force", null, "Write even if the duplicate check finds similar entries");
    private static readonly HelpOption ConfirmNoSecretOption = new("--confirm-no-secret", null, "Confirm the text only looks like a secret");

    public static IReadOnlyList<(string Heading, IReadOnlyList<(string Name, string Summary)> Entries)> RootSections { get; } =
    [
        ("Memory", [
            ("search", "Search pages and transcripts"),
            ("page", "Manage knowledge pages (get, list, new, update, supersede, ...)"),
            ("ws", "Manage workstream handoffs (list, show, set, log, status)"),
            ("rules", "Read and add persona rules (list, show, add)"),
            ("raw", "Browse and capture transcripts (list, show, scan)"),
            ("review", "Review candidate persona rules (list, approve, reject)"),
        ]),
        ("Service & Setup", [
            ("serve", "Run the background HTTP API, watcher, sync and capture"),
            ("status", "Show service health, repos, models and clients"),
            ("sync", "Pull and push memory/ and raw/ repositories now"),
            ("init", "Initialize ~/.tacit config and git repositories (offline)"),
            ("check", "Validate a memory repository against v2 formats (offline)"),
            ("probe", "Test embedding and decision models (offline)"),
            ("reindex", "Rebuild the local SQLite search index"),
        ]),
        ("Help", [
            ("guide", "Print the full agent manual (offline)"),
            ("help", "Show help for a command or group (offline)"),
        ]),
    ];

    public static IReadOnlyDictionary<string, HelpGroup> Groups { get; } = new HelpGroup[]
    {
        new(
            "page",
            "Read, create, update, corroborate and supersede knowledge pages in memory/pages/.",
            ["get", "list", "history", "new", "update", "corroborate", "supersede"]),
        new(
            "ws",
            "List, inspect and update workstream handoffs in memory/workstreams/.",
            ["list", "show", "set", "log", "status"]),
        new(
            "rules",
            "Inspect domain triggers, read filtered rules and propose or add persona rules.",
            ["list", "show", "add"]),
        new(
            "raw",
            "List captured sessions, read transcript lines and trigger an immediate scan.",
            ["list", "show", "scan"]),
        new(
            "review",
            "List, approve or reject candidate rules waiting in candidates.md. Running `tacit review` alone lists candidates.",
            ["list", "approve", "reject"],
            DirectCommand: "review"),
        new(
            "probe",
            "Send one fixed request to each configured model and report latency without running `tacit serve`. Running `tacit probe` alone probes both models.",
            ["embedding", "decision"],
            DirectCommand: "probe"),
    }.ToDictionary(group => group.Name, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyDictionary<string, HelpCommand> Commands { get; } = new HelpCommand[]
    {
        new(
            "search",
            "Search pages and transcripts",
            "Search knowledge pages and captured transcripts through the running service.",
            "tacit search <query> [options]",
            [new("<query>", "Search query text")],
            [
                new("--scope", "<scope>", "Search scope: all | pages | raw", Default: "all"),
                new("--tag", "<tag>", "Filter pages by tag (implies pages scope)"),
                new("--type", "<type>", "Filter pages by type: decision | lesson | reference"),
                new("--limit", "<n>", "Maximum number of results to return"),
                JsonOption,
            ],
            [
                "tacit search \"connection pool timeout\"",
                "tacit search \"postgres\" --scope pages --type decision --limit 3",
            ],
            RequiresArguments: true),

        new(
            "page get",
            "Print a page",
            "Print the full Markdown content of a knowledge page.",
            "tacit page get <slug> [options]",
            [new("<slug>", "Page slug")],
            [JsonOption],
            ["tacit page get db-pool"],
            RequiresArguments: true),

        new(
            "page list",
            "List knowledge pages",
            "List pages with slug, type, verified date and title. Deprecated pages are omitted unless --deprecated is set.",
            "tacit page list [options]",
            [],
            [
                new("--tag", "<tag>", "Only pages with this tag"),
                new("--type", "<type>", "Only pages of type: decision | lesson | reference"),
                new("--deprecated", null, "Include deprecated pages"),
                JsonOption,
            ],
            [
                "tacit page list",
                "tacit page list --type lesson --tag deploy",
            ]),

        new(
            "page history",
            "Show a page's git history",
            "Print a page's git commit history, newest first, with each change.",
            "tacit page history <slug> [options]",
            [new("<slug>", "Page slug")],
            [
                new("--limit", "<n>", "Maximum number of commits to show"),
                JsonOption,
            ],
            ["tacit page history db-pool --limit 5"],
            RequiresArguments: true),

        new(
            "page new",
            "Create a new knowledge page",
            "Write a new knowledge page. Runs credential and duplicate checks before committing.",
            "tacit page new <slug> --type <type> --title <title> [options]",
            [new("<slug>", "New page slug: lowercase letters, digits and hyphens")],
            [
                new("--type", "<type>", "Page type: decision | lesson | reference", Required: true),
                new("--title", "<title>", "Page title", Required: true),
                new("--tags", "<a,b>", "Comma-separated tags"),
                new("--sources", "<raw:...>", "Comma-separated transcript refs (e.g. raw:workstation/claude/2026-12/s1#L4-9)"),
                BodyOption,
                FileOption,
                ForceOption,
                ConfirmNoSecretOption,
                JsonOption,
            ],
            [
                "tacit page new db-pool --type decision --title \"Use PgBouncer\" --tags db --body \"Pool size 20.\"",
                "tacit page new cert-gotcha --type lesson --title \"Cert renewal\" --file note.md",
            ],
            [BodyTextNote],
            RequiresArguments: true),

        new(
            "page update",
            "Update an existing page",
            "Update a page's body, one section, or header fields, and refresh its verified date to today.",
            "tacit page update <slug> [options]",
            [new("<slug>", "Page slug")],
            [
                new("--section", "<name>", "Update only this Markdown section"),
                new("--append", null, "Append text to the body or section instead of replacing it"),
                new("--title", "<title>", "Replace the page title"),
                new("--type", "<type>", "Replace the page type: decision | lesson | reference"),
                new("--tags", "<a,b>", "Comma-separated tags to add to the page (union)"),
                new("--sources", "<raw:...>", "Comma-separated sources to add"),
                BodyOption,
                FileOption,
                ConfirmNoSecretOption,
                JsonOption,
            ],
            [
                "tacit page update db-pool --append --body \"Verified on PostgreSQL 17.\"",
                "tacit page update db-pool --section \"Trade-offs\" --file tradeoffs.md",
            ],
            [
                BodyTextNote,
                "When only header flags (--title, --type, --tags, --sources) are given, no body input is read.",
            ],
            RequiresArguments: true),

        new(
            "page corroborate",
            "Confirm a page still holds",
            "Refresh a page's verified date to today and optionally add sources without editing its body.",
            "tacit page corroborate <slug> [options]",
            [new("<slug>", "Page slug")],
            [
                new("--sources", "<raw:...>", "Comma-separated sources to add"),
                JsonOption,
            ],
            ["tacit page corroborate db-pool --sources raw:workstation/claude/2026-12/s2#L12-20"],
            RequiresArguments: true),

        new(
            "page supersede",
            "Replace a page in one commit",
            "Create or update <new-slug> listing <old-slug> in supersedes, and mark <old-slug> deprecated in a single commit.",
            "tacit page supersede <new-slug> <old-slug> --type <type> --title <title> [options]",
            [
                new("<new-slug>", "Replacement page slug (written or updated)"),
                new("<old-slug>", "Existing page slug to mark deprecated"),
            ],
            [
                new("--type", "<type>", "Page type: decision | lesson | reference", Required: true),
                new("--title", "<title>", "New page title", Required: true),
                new("--tags", "<a,b>", "Comma-separated tags"),
                new("--sources", "<raw:...>", "Comma-separated sources"),
                BodyOption,
                FileOption,
                ConfirmNoSecretOption,
                JsonOption,
            ],
            [
                "tacit page supersede db-pool-v2 db-pool --type decision --title \"Switch to Odyssee\" --body \"Replaced PgBouncer.\"",
            ],
            [BodyTextNote],
            RequiresArguments: true),

        new(
            "ws list",
            "List workstreams",
            "List workstreams with their status and one-line summary.",
            "tacit ws list [options]",
            [],
            [
                new("--status", "<status>", "Filter by status: active | paused | done"),
                JsonOption,
            ],
            [
                "tacit ws list",
                "tacit ws list --status active",
            ]),

        new(
            "ws show",
            "Print a workstream handoff",
            "Print the full Markdown handoff of a workstream.",
            "tacit ws show <name> [options]",
            [new("<name>", "Workstream slug")],
            [JsonOption],
            ["tacit ws show my-app"],
            RequiresArguments: true),

        new(
            "ws set",
            "Replace one section of a workstream",
            "Replace a section of a workstream handoff, creating the workstream from the default template if it does not exist yet.",
            "tacit ws set <name> --section <name> [options]",
            [new("<name>", "Workstream slug")],
            [
                new("--section", "<name>", "Section name: Background, Conventions, State, or a custom heading", Required: true),
                new("--summary", "<text>", "Replace the one-line summary"),
                BodyOption,
                FileOption,
                ConfirmNoSecretOption,
                JsonOption,
            ],
            [
                "tacit ws set my-app --section State --body \"API ready; UI tests pending.\" --summary \"Core API complete.\"",
            ],
            [BodyTextNote],
            RequiresArguments: true),

        new(
            "ws log",
            "Append a dated handoff log entry",
            "Append a dated, machine-signed line to a workstream's Log section (keeping the latest 10 lines).",
            "tacit ws log <name> [options]",
            [new("<name>", "Workstream slug")],
            [
                BodyOption,
                FileOption,
                ConfirmNoSecretOption,
                JsonOption,
            ],
            ["tacit ws log my-app --body \"Finished migration dry-run on staging.\""],
            [BodyTextNote],
            RequiresArguments: true),

        new(
            "ws status",
            "Change a workstream's status",
            "Set a workstream's status and optionally update its one-line summary.",
            "tacit ws status <name> <status> [options]",
            [
                new("<name>", "Workstream slug"),
                new("<status>", "New status: active | paused | done"),
            ],
            [
                new("--summary", "<text>", "Replace the one-line summary"),
                JsonOption,
            ],
            ["tacit ws status my-app paused --summary \"Waiting for upstream release.\""],
            RequiresArguments: true),

        new(
            "rules list",
            "List persona domains and triggers",
            "List every Domain block in persona.md with its trigger.",
            "tacit rules list [options]",
            [],
            [JsonOption],
            ["tacit rules list"]),

        new(
            "rules show",
            "Print rules for a domain",
            "Print a domain's rules for this machine. Pass --client to filter by client, or --all to print every rule unfiltered.",
            "tacit rules show <domain> [options]",
            [new("<domain>", "Domain slug")],
            [
                new("--client", "<name>", "Filter rules for this client as well"),
                new("--all", null, "Print every rule regardless of machine or client prefix"),
                JsonOption,
            ],
            [
                "tacit rules show release-notes --client claude",
                "tacit rules show release-notes --all",
            ],
            RequiresArguments: true),

        new(
            "rules add",
            "Add a persona rule or candidate",
            "Add a one-line persona rule. Writes to candidates.md for review by default, or directly to persona.md with --confirmed. Runs secret and duplicate checks first.",
            "tacit rules add --section <section> [options]",
            [],
            [
                new("--section", "<section>", "Target section: must | defaults | about | capabilities", Required: true),
                new("--domain", "<slug>", "Target domain slug (omit for global persona)"),
                new("--trigger", "<when>", "When a new domain applies (required if --domain is new)"),
                new("--when", "<expr>", "Apply-tag expression (e.g. workstation,claude|omp)"),
                new("--confirmed", null, "Write directly to persona.md (only when the user agreed just now)"),
                BodyOption,
                FileOption,
                ForceOption,
                ConfirmNoSecretOption,
                JsonOption,
            ],
            [
                "tacit rules add --section defaults --body \"Prefer concise commit summaries.\"",
                "tacit rules add --section must --domain deploy --trigger \"When deploying\" --confirmed --body \"Run smoke checks first.\"",
            ],
            [BodyTextNote]),

        new(
            "raw list",
            "List captured transcripts",
            "List captured sessions newest active first, with id, last active time, entry count and title.",
            "tacit raw list [options]",
            [],
            [
                new("--machine", "<name>", "Filter by machine name"),
                new("--client", "<name>", "Filter by client name"),
                new("--month", "<YYYY-MM>", "Filter by active month"),
                new("--limit", "<n>", "Maximum number of sessions to list"),
                JsonOption,
            ],
            [
                "tacit raw list --month 2026-12 --limit 20",
                "tacit raw list --machine workstation --client claude",
            ]),

        new(
            "raw show",
            "Print transcript lines",
            "Print entries from a captured session. Append #L<from>-<to> to the id to read an exact line range.",
            "tacit raw show <id> [options]",
            [new("<id>", "Transcript id (raw:machine/client/YYYY-MM/session, optional #Lfrom-to)")],
            [
                new("--from", "<line>", "First line to print (1-based)"),
                new("--limit", "<n>", "Maximum number of lines to print"),
                JsonOption,
            ],
            [
                "tacit raw show raw:workstation/claude/2026-12/s1#L40-52",
                "tacit raw show workstation/claude/2026-12/s1 --from 1 --limit 20",
            ],
            RequiresArguments: true),

        new(
            "raw scan",
            "Scan and capture sessions now",
            "Scan configured client session directories and capture sessions into raw/. Pair with `tacit sync` when switching machines immediately.",
            "tacit raw scan [options]",
            [],
            [
                new("--dry-run", null, "Report what would be captured without writing"),
                new("--force", null, "Capture active sessions immediately without waiting for the idle window"),
                JsonOption,
            ],
            [
                "tacit raw scan --dry-run",
                "tacit raw scan --force",
            ]),

        new(
            "review",
            "List candidate persona rules",
            "List candidate rules waiting in candidates.md, numbered for approve and reject.",
            "tacit review [list|approve|reject] [options]",
            [],
            [JsonOption],
            [
                "tacit review",
                "tacit review approve 1 2",
            ]),

        new(
            "review list",
            "List candidate persona rules",
            "List candidate rules waiting in candidates.md with 1-based numbers.",
            "tacit review list [options]",
            [],
            [JsonOption],
            ["tacit review list"]),

        new(
            "review approve",
            "Approve candidates into persona.md",
            "Move numbered candidates from candidates.md into persona.md in one commit.",
            "tacit review approve <n...> [options]",
            [new("<n...>", "One or more 1-based numbers from `tacit review list`")],
            [JsonOption],
            ["tacit review approve 1 3"],
            RequiresArguments: true),

        new(
            "review reject",
            "Reject and remove candidates",
            "Remove numbered candidates from candidates.md in one commit.",
            "tacit review reject <n...> [options]",
            [new("<n...>", "One or more 1-based numbers from `tacit review list`")],
            [JsonOption],
            ["tacit review reject 2"],
            RequiresArguments: true),

        new(
            "serve",
            "Run the background service",
            "Run the HTTP API, web UI, file watcher, managed block injector, git sync and transcript capture until Ctrl+C.",
            "tacit serve",
            [],
            [],
            ["tacit serve"]),

        new(
            "status",
            "Show service health and state",
            "Show version, repositories, pending candidates, configured models, transcripts and clients.",
            "tacit status [options]",
            [],
            [JsonOption],
            [
                "tacit status",
                "tacit status --json",
            ]),

        new(
            "sync",
            "Sync git repositories now",
            "Pull then push memory/ and/or raw/. Exits 1 when a repository stays offline or paused on a conflict.",
            "tacit sync [options]",
            [],
            [
                new("--repo", "<repo>", "Repository to sync: memory | raw | all", Default: "all"),
                JsonOption,
            ],
            [
                "tacit sync",
                "tacit sync --repo memory",
            ]),

        new(
            "init",
            "Initialize ~/.tacit repositories",
            "Create config.yaml (only non-default entries) and initialize or clone the memory/ and raw/ git repositories. Runs offline.",
            "tacit init [options]",
            [],
            [
                new("--memory", "<path>", "Memory repository folder", Default: "~/.tacit/memory"),
                new("--raw", "<path>", "Transcript repository folder", Default: "~/.tacit/raw"),
                new("--memory-remote", "<url>", "Git remote URL to clone or set as origin for memory/"),
                new("--raw-remote", "<url>", "Git remote URL to clone or set as origin for raw/"),
            ],
            [
                "tacit init",
                "tacit init --memory-remote git@example.com:user/memory.git",
            ]),

        new(
            "check",
            "Validate a memory repository offline",
            "Check a memory repository (and config.yaml when no --memory path is passed) against v2 formats without running `tacit serve`.",
            "tacit check [options]",
            [],
            [new("--memory", "<path>", "Memory repository folder to validate (default: memory.path in config.yaml)")],
            [
                "tacit check",
                "tacit check --memory /path/to/memory",
            ]),

        new(
            "probe",
            "Test configured models offline",
            "Send one fixed request to each configured model in config.yaml and report latency. Runs offline; exits 1 on failure.",
            "tacit probe [embedding|decision]",
            [],
            [],
            [
                "tacit probe",
                "tacit probe embedding",
            ]),

        new(
            "probe embedding",
            "Probe the embedding model offline",
            "Send one fixed request to the configured embedding model and report latency.",
            "tacit probe embedding",
            [],
            [],
            ["tacit probe embedding"]),

        new(
            "probe decision",
            "Probe the decision model offline",
            "Send one fixed request to the configured decision model and report latency.",
            "tacit probe decision",
            [],
            [],
            ["tacit probe decision"]),

        new(
            "reindex",
            "Rebuild the local search index",
            "Drop and rebuild cache/index.db from memory/ and raw/; vectors follow in the background.",
            "tacit reindex",
            [],
            [],
            ["tacit reindex"]),

        new(
            "guide",
            "Print the full agent manual",
            "Print the concise agent manual covering memory layers, write rules, commands and exit codes. Runs offline.",
            "tacit guide",
            [],
            [],
            ["tacit guide"]),

        new(
            "help",
            "Show help for a command or group",
            "Show root help, group subcommands, or detailed help for any command. Runs offline.",
            "tacit help [command...]",
            [new("[command...]", "Optional group or command name (e.g. page, page new)")],
            [],
            [
                "tacit help",
                "tacit help page",
                "tacit help page new",
            ]),
    }.ToDictionary(command => command.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every valid first command word paired with its valid second words.</summary>
    public static IReadOnlyDictionary<string, string[]> Words { get; } = BuildWords();

    public static string RenderRoot(TerminalStyle style)
    {
        var text = new StringBuilder();
        text.Append(style.Bold($"TacitMemory {ProductVersion.Current}"));
        text.Append(style.Dim(" — Cross-client local personal memory")).Append('\n');
        text.Append('\n');
        text.Append(style.Heading("Usage:")).Append(" tacit <command> [options]\n");

        foreach (var (heading, entries) in RootSections)
        {
            text.Append('\n').Append(style.Heading(heading + ":")).Append('\n');
            var rows = entries
                .Select(entry => (entry.Name, style.Accent(entry.Name), entry.Summary, (string?)null, (string?)null))
                .ToList();
            style.AppendRows(text, rows, minLeftWidth: 10, maxLeftWidth: 12);
        }

        text.Append('\n');
        text.Append(style.Dim("Run 'tacit <command> --help' for details; 'tacit guide' for agents.")).Append('\n');
        text.Append(style.Dim("Exit codes: 0 success, 1 failed or refused, 2 usage error.")).Append('\n');
        return text.ToString();
    }

    public static string RenderGroup(HelpGroup group, TerminalStyle style)
    {
        var text = new StringBuilder();
        style.AppendWrapped(text, group.Description);
        text.Append('\n');
        text.Append(style.Heading("Usage:")).Append('\n');
        if (group.DirectCommand is { } direct && Commands.TryGetValue(direct, out var directCommand))
            text.Append("  ").Append(style.Accent(directCommand.Usage)).Append('\n');
        else
            text.Append("  ").Append(style.Accent($"tacit {group.Name} <subcommand> [options]")).Append('\n');

        text.Append('\n').Append(style.Heading("Subcommands:")).Append('\n');
        var rows = group.Subcommands.Select(sub =>
        {
            var full = $"{group.Name} {sub}";
            var summary = Commands[full].Summary;
            return (sub, style.Accent(sub), summary, (string?)null, (string?)null);
        }).ToList();
        style.AppendRows(text, rows, minLeftWidth: 12, maxLeftWidth: 16);

        if (group.DirectCommand is { } directName && Commands.TryGetValue(directName, out var directCmd))
        {
            if (directCmd.Options.Count > 0)
            {
                text.Append('\n').Append(style.Heading("Options:")).Append('\n');
                AppendOptions(text, directCmd.Options, style);
            }
            if (directCmd.Examples.Count > 0)
            {
                text.Append('\n').Append(style.Heading("Examples:")).Append('\n');
                foreach (var example in directCmd.Examples)
                    text.Append("  ").Append(style.Dim(example)).Append('\n');
            }
        }

        text.Append('\n');
        text.Append(style.Dim($"Run 'tacit {group.Name} <subcommand> --help' for details.")).Append('\n');
        return text.ToString();
    }

    public static string RenderCommand(HelpCommand command, TerminalStyle style)
    {
        var text = new StringBuilder();
        style.AppendWrapped(text, command.Description);
        text.Append('\n');
        text.Append(style.Heading("Usage:")).Append('\n');
        text.Append("  ").Append(style.Accent(command.Usage)).Append('\n');

        if (command.Arguments.Count > 0)
        {
            text.Append('\n').Append(style.Heading("Arguments:")).Append('\n');
            var rows = command.Arguments
                .Select(arg => (arg.Name, style.Accent(arg.Name), arg.Description, (string?)null, (string?)null))
                .ToList();
            style.AppendRows(text, rows, minLeftWidth: 16, maxLeftWidth: 24);
        }

        if (command.Options.Count > 0)
        {
            text.Append('\n').Append(style.Heading("Options:")).Append('\n');
            AppendOptions(text, command.Options, style);
        }

        if (command.Notes is { Count: > 0 })
        {
            text.Append('\n').Append(style.Heading("Notes:")).Append('\n');
            foreach (var note in command.Notes)
                style.AppendWrapped(text, note, indent: 2);
        }

        if (command.Examples.Count > 0)
        {
            text.Append('\n').Append(style.Heading("Examples:")).Append('\n');
            foreach (var example in command.Examples)
                text.Append("  ").Append(style.Dim(example)).Append('\n');
        }

        return text.ToString();
    }

    private static void AppendOptions(StringBuilder text, IReadOnlyList<HelpOption> options, TerminalStyle style)
    {
        var rows = options.Select(option =>
        {
            var plainLeft = option.Placeholder is null ? option.Name : $"{option.Name} {option.Placeholder}";
            var styledLeft = option.Placeholder is null
                ? style.Accent(option.Name)
                : $"{style.Accent(option.Name)} {style.Dim(option.Placeholder)}";
            var plainSuffix = option.Required
                ? "(required)"
                : option.Default is not null
                    ? $"[default: {option.Default}]"
                    : null;
            var styledSuffix = option.Required
                ? style.Yellow("(required)")
                : option.Default is not null
                    ? style.Dim($"[default: {option.Default}]")
                    : null;
            return (plainLeft, styledLeft, option.Description, plainSuffix, styledSuffix);
        }).ToList();
        style.AppendRows(text, rows, minLeftWidth: 18, maxLeftWidth: 26);
    }

    private static Dictionary<string, string[]> BuildWords()
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in Commands.Keys)
        {
            var parts = key.Split(' ', 2);
            if (!map.TryGetValue(parts[0], out var subs))
            {
                subs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                map[parts[0]] = subs;
            }
            if (parts.Length == 2)
                subs.Add(parts[1]);
        }
        return map.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    }
}
