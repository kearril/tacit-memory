namespace TacitMemory.Core.Settings;

/// <summary>A known client, ready to add: its usual context file and, when its sessions can be captured, their folder.</summary>
internal sealed record ClientPreset(string Name, string Label, string ContextFile, string? SessionsDir, string? Format);

internal static class ClientPresets
{
    private static readonly ClientPreset[] Known =
    [
        new("claude", "Claude Code", "~/.claude/CLAUDE.md", "~/.claude/projects", "claude"),
        new("codex", "Codex", "~/.codex/AGENTS.md", null, null),
        new("opencode", "OpenCode", "~/.config/opencode/AGENTS.md", null, null),
        new("pi", "Pi", "~/.pi/agent/AGENTS.md", null, null),
        new("omp", "Oh My Pi", "~/.omp/agent/AGENTS.md", "~/.omp/agent/sessions", "omp"),
        new("agy", "Antigravity", "~/.gemini/config/AGENTS.md", "~/.gemini/antigravity-cli/brain", "antigravity"),
        new("dsh", "DeepSeek Harness", "~/.dsh/AGENTS.md", null, null),
        new("hermes", "Hermes", "~/.hermes/SOUL.md", null, null),
    ];

    /// <summary>The presets with their paths made absolute for this machine's home folder.</summary>
    public static IReadOnlyList<ClientPreset> For(string userHome) =>
        Known.Select(preset => preset with
        {
            ContextFile = Configuration.HomePaths.Expand(preset.ContextFile, userHome),
            SessionsDir = preset.SessionsDir is null ? null : Configuration.HomePaths.Expand(preset.SessionsDir, userHome),
        }).ToList();
}
