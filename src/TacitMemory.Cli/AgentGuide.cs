using System.Text;

namespace TacitMemory.Cli;

/// <summary>What `tacit guide` prints: the manual an agent reads before it uses memory.</summary>
internal static class AgentGuide
{
    public const string Text = """
        # TacitMemory for agents

        Memory has four layers. Pick the layer that fits and write proactively when it will save time later; the duplicate
        check catches overlap if an entry already exists.

        - Persona (persona.md): how the user wants you to work. Sections Must, Defaults, About me, Capabilities, and
          `## Domain: <slug>` blocks with a `Trigger:` line. A rule may start with `{machine,client|client}` to apply only there.
          By default, `tacit rules add` stages candidates in candidates.md for async review without interrupting; pass `--confirmed`
          only when the user explicitly asks to keep a rule right now.
        - Workstreams (workstreams/<name>.md): one handoff per piece of work with a goal and a next step. Sections
          Background, Conventions, State, Log; status active, paused or done.
        - Pages (pages/<slug>.md): decisions, troubleshooting lessons and reference facts useful in future sessions. Link other
          pages with `[[slug]]`; cite transcripts under `## Sources` as `raw:<machine>/<client>/<YYYY-MM>/<session>#L<from>-<to>`.
        - Transcripts (raw/): your sessions as captured. Never edited; search them, or read them by id.

        ## Write rules

        - Write whatever will save time in a future session: design decisions and trade-offs, root causes and workarounds,
          non-obvious setup or API facts, and recurring user preferences. Skip what the code or git history already shows,
          and skip one-off scratch notes.
        - New pages and rules pass a duplicate check. When it reports likely duplicates, update, corroborate, or supersede
          the named entry; use `--force` only when the entry is truly separate.
        - Text that looks like a secret is refused. If it is not one, repeat with `--confirm-no-secret`.
        - When a page proves right again, run `tacit page corroborate`; when it proves wrong, run `tacit page supersede`.

        ## Commands

        Needs `tacit serve` running, except offline commands (`guide`, `help`, `init`, `check`, `probe`).

        Search:
          tacit search "<query>" [--scope all|pages|raw] [--tag <tag>] [--type decision|lesson|reference] [--limit <n>]

        Pages:
          tacit page get <slug>
          tacit page list [--tag <tag>] [--type <type>] [--deprecated]
          tacit page history <slug> [--limit <n>]
          tacit page new <slug> --type <type> --title "<title>" [--tags a,b] [--sources raw:...] --body "<text>"
          tacit page update <slug> [--section <name>] [--append] [--title ...] [--type ...] [--tags ...] [--sources ...] --body "<text>"
          tacit page corroborate <slug> [--sources raw:...]
          tacit page supersede <new-slug> <old-slug> --type <type> --title "<title>" [--tags a,b] [--sources raw:...] --body "<text>"

        Workstreams:
          tacit ws list [--status active|paused|done]
          tacit ws show <name>
          tacit ws set <name> --section State --body "<text>" [--summary "<one line>"]
          tacit ws log <name> --body "<what happened>"
          tacit ws status <name> active|paused|done [--summary "<one line>"]

        Rules:
          tacit rules list
          tacit rules show <domain> [--client <name>] [--all]
          tacit rules add --section must|defaults|about|capabilities [--domain <slug> --trigger "<when>"] [--when <expr>] [--confirmed] --body "<rule>"

        Transcripts:
          tacit raw list [--machine <name>] [--client <name>] [--month YYYY-MM] [--limit <n>]
          tacit raw show <id>[#L<from>-<to>] [--from <line>] [--limit <n>]

        ## Diagnostics & user commands

        Read-only diagnostics (safe to run directly):
          tacit status
          tacit probe [embedding|decision]
          tacit check [--memory <path>]
          tacit review [list]

        State-changing admin commands (ask the user before running on their behalf):
          tacit review approve <n...> | review reject <n...>
          tacit init [--memory <path>] [--raw <path>] [--memory-remote <url>] [--raw-remote <url>]
          tacit serve
          tacit sync [--repo memory|raw|all]
          tacit raw scan [--dry-run] [--force]   # pair with `tacit sync` when switching machines
          tacit reindex

        ## Input & exit codes

        - Body text comes from `--body`, `--file <path>`, or standard input, in that order. On Windows, pass non-English
          text with `--file`: PowerShell's pipe may not send UTF-8.
        - Read commands print plain text; add `--json` for the service's JSON.
        - Run `tacit <command> --help` for full options and examples.
        - Exit codes: 0 done, 1 failed or refused (reason on stderr), 2 usage error.

        """;

    public static string Render(TerminalStyle style)
    {
        if (!style.Color)
            return Text;

        var rendered = new StringBuilder(Text.Length + 512);
        foreach (var rawLine in Text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith("# ", StringComparison.Ordinal))
                rendered.Append(style.Bold(line)).Append('\n');
            else if (line.StartsWith("## ", StringComparison.Ordinal))
                rendered.Append(style.Heading(line)).Append('\n');
            else if (line.StartsWith("  tacit ", StringComparison.Ordinal))
                rendered.Append(StyleCommandLine(line, style)).Append('\n');
            else if (line.Length > 0 && !line.StartsWith(' ') && !line.StartsWith('-') && line.EndsWith(':'))
                rendered.Append(style.Bold(line)).Append('\n');
            else
                rendered.Append(line).Append('\n');
        }
        // Split('\n') on a trailing-newline string adds one extra empty element at the end.
        if (rendered.Length > 0 && rendered[^1] == '\n')
            rendered.Length--;
        return rendered.ToString();
    }

    private static string StyleCommandLine(string line, TerminalStyle style)
    {
        var splitAt = line.IndexOfAny(['[', '<', '"']);
        if (splitAt < 0)
            return "  " + style.Accent(line[2..]);
        var head = line[2..splitAt].TrimEnd();
        var tail = line[splitAt..];
        return $"  {style.Accent(head)} {style.Dim(tail)}";
    }
}
