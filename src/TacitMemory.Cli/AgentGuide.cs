using System.Text;

namespace TacitMemory.Cli;

/// <summary>What `tacit guide` prints: the manual an agent reads before it uses memory.</summary>
internal static class AgentGuide
{
    public static string Build(string memoryPath) => $$"""
        # TacitMemory for agents

        Memory directory on this machine: {{memoryPath}}

        Memory has four layers. Pick the layer that fits and write proactively when it will save time later; `page new` runs a
        duplicate check to catch overlap with existing pages.

        - Persona (persona.md): how the user wants you to work. Edit this file directly with your file tools only when the
          user asks or agrees; if you notice a lasting preference or correction on your own, mention it briefly in your reply
          and wait for confirmation.
        - Workstreams (workstreams/<name>.md): one handoff per piece of work with a goal and a next step. Default sections
          Background, Conventions, State, Log (latest 4 kept); status active, paused or done. Ask the user before creating a
          new workstream; for fine edits or custom sections, edit `workstreams/<name>.md` directly and run `tacit check`.
        - Pages (pages/<slug>.md): decisions, troubleshooting lessons and reference facts useful in future sessions. Link other
          pages with `[[slug]]`; cite transcripts under `## Sources` as `raw:<machine>/<client>/<YYYY-MM>/<session>#L<from>-<to>`.
        - Transcripts (raw/): your sessions as captured. Never edited; search them, or read them by id.

        ## Editing persona.md

        - Global sections (exact `##` headings, no duplicates): `## Must`, `## Defaults`, `## About me`, `## Capabilities`.
        - Domain blocks: `## Domain: <slug>` (lowercase letters, digits, hyphens) followed by a non-empty `Trigger: <when>` line,
          then `### Must`, `### Defaults`, `### About me`, or `### Capabilities` subsections.
        - Scope prefix (optional): start a bullet with `{expr}` (comma = AND, `|` = OR, e.g. `- {workstation,claude|omp} ...`)
          to apply only on matching machines or clients. Keep each bullet self-contained and free of secrets.
        - After editing `persona.md` (or a workstream file directly), run `tacit check` to validate its format. The running
          service refreshes client managed blocks, commits, and pushes automatically after a short quiet period.

        ## Write guidelines

        - Write whatever will save time in a future session: design decisions and trade-offs, root causes and workarounds,
          non-obvious setup or API facts, and workstream handoffs. Skip what the code or git history already shows, and skip
          one-off scratch notes.
        - `tacit page new` runs a one-step duplicate check. When it reports likely duplicates, update, corroborate, or supersede
          the named page; use `--force` only when the page is truly separate.
        - Text that looks like a secret is refused. If it is not one, repeat with `--confirm-no-secret`.
        - When a page proves right again, run `tacit page corroborate`; when it proves wrong, run `tacit page supersede`.

        ## Commands

        Needs `tacit serve` running, except offline commands (`guide`, `help`, `init`, `check`, `probe`).

        Search:
          tacit search "<query>" [--scope all|pages|raw] [--tag <tag>] [--type decision|lesson|reference] [--limit <n>]

        Persona:
          tacit persona <domain> [--client <name>]

        Pages:
          tacit page get <slug>
          tacit page list [--tag <tag>] [--type <type>] [--deprecated]
          tacit page history <slug> [--limit <n>]
          tacit page new <slug> --type <type> --title "<title>" [--tags a,b] [--sources raw:...] --body "<text>"
          tacit page update <slug> [--section <name>] [--append] [--title ...] [--type ...] [--tags ...] [--sources ...] --body "<text>"
          tacit page corroborate <slug> [--sources raw:...]
          tacit page supersede <new-slug> <old-slug> --type <type> --title "<title>" [--tags a,b] [--sources raw:...] --body "<text>"

        Workstreams:
          tacit ws list
          tacit ws show <name>
          tacit ws new <name> --summary "<one line>" [--background "<text>"] [--conventions "<text>"] [--state "<text>"]
          tacit ws update <name> [--status active|paused|done] [--summary "<one line>"] [--background "<text>"] [--conventions "<text>"] [--state "<text>"] [--log "<what happened>"]

        Transcripts:
          tacit raw list [--machine <name>] [--client <name>] [--month YYYY-MM] [--limit <n>]
          tacit raw show <id>[#L<from>-<to>] [--from <line>] [--limit <n>]

        ## Diagnostics & user commands

        Read-only diagnostics (safe to run directly):
          tacit status
          tacit probe [embedding|decision]
          tacit check [--memory <path>]

        State-changing admin commands (ask the user before running on their behalf):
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

    public static string Render(string memoryPath, TerminalStyle style)
    {
        var text = Build(memoryPath);
        if (!style.Color)
            return text;

        var rendered = new StringBuilder(text.Length + 512);
        foreach (var rawLine in text.Split('\n'))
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
