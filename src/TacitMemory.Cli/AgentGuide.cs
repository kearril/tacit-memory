namespace TacitMemory.Cli;

/// <summary>What `tacit guide` prints: the manual an agent reads before it uses memory.</summary>
internal static class AgentGuide
{
    public const string Text = """
        # TacitMemory for agents

        Memory has four layers. Write to the one that fits; when in doubt, write nothing.

        - Persona (persona.md): how the user wants you to work. Sections Must, Defaults, About me, Capabilities, and
          `## Domain: <slug>` blocks with a `Trigger:` line. A rule may start with `{machine,client|client}` to apply only there.
          New rules go to candidates.md for the user's review unless the user agreed to them just now (--confirmed).
        - Workstreams (workstreams/<name>.md): one handoff per piece of work with a goal and a next step. Sections
          Background, Conventions, State, Log; status active, paused or done.
        - Pages (pages/<slug>.md): decisions, lessons and reference facts worth keeping beyond one workstream. Link other
          pages with [[slug]]; cite transcripts under ## Sources as raw:<machine>/<client>/<YYYY-MM>/<session>#L<from>-<to>.
        - Transcripts (raw/): your sessions as captured. Never edited; search them, or read them by id.

        Write rules:
        - Write only what will matter in a later session: a decision and its reason, a lesson that cost time, a fact you
          had to look up. Not what the code or git history already records.
        - New pages and rules pass a duplicate check. When it reports likely duplicates, update or corroborate the page it
          names, or supersede it; use --force only when the entry is truly separate.
        - A text that looks like a secret is refused. If it is not one, repeat with --confirm-no-secret.
        - When a page proves right again, `tacit page corroborate` it; when it proves wrong, `tacit page supersede` it.

        Commands (each needs `tacit serve` running, except guide and probe):

          tacit search "<query>" [--scope all|pages|raw] [--tag <tag>] [--type decision|lesson|reference] [--limit <n>]
          tacit page get <slug>
          tacit page list [--tag <tag>] [--type <type>] [--deprecated]
          tacit page history <slug> [--limit <n>]
          tacit page new <slug> --type <type> --title "<title>" [--tags a,b] [--sources raw:...] --body "<text>"
          tacit page update <slug> [--section <name>] [--append] [--title ...] [--type ...] [--tags ...] [--sources ...] --body "<text>"
          tacit page corroborate <slug> [--sources raw:...]
          tacit page supersede <new-slug> <old-slug> --type <type> --title "<title>" --body "<text>"
          tacit ws list [--status active|paused|done]
          tacit ws show <name>
          tacit ws set <name> --section State --body "<text>" [--summary "<one line>"]
          tacit ws log <name> --body "<what happened>"
          tacit ws status <name> active|paused|done [--summary "<one line>"]
          tacit rules list
          tacit rules show <domain> [--client <name>] [--all]
          tacit rules add --section must|defaults|about|capabilities [--domain <slug> --trigger "<when>"] [--when <expr>] --body "<rule>"
          tacit raw list [--machine <name>] [--client <name>] [--month YYYY-MM]
          tacit raw show <id>[#L<from>-<to>] [--from <line>] [--limit <n>]

        For the user (ask before you run these on their behalf):

          tacit review [list] | review approve <n...> | review reject <n...>
          tacit init [--memory <path>] [--raw <path>] [--memory-remote <url>] [--raw-remote <url>]
          tacit serve | status | sync [--repo memory|raw|all] | raw scan [--dry-run] | reindex | probe [embedding|decision]
          tacit check [--memory <path>]

        Text comes from --body, --file <path> or standard input, in that order. On Windows, pass non-English text with
        --file: PowerShell's pipe may not send UTF-8. Reads print plain text; add --json for the service's JSON.
        Exit codes: 0 done, 1 failed or refused (the reason is on stderr), 2 a usage error.

        """;
}
