using System.Text;
using System.Text.RegularExpressions;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Injection;

namespace TacitMemory.Core.Settings;

/// <summary>config.yaml as text, for the API: <see cref="Hash"/> is of the file as it is on disk.</summary>
internal sealed record ConfigDocument(string Hash, string Text);

internal sealed record ConfigWritten(string Hash, string Message);

/// <summary>
/// Reads and saves config.yaml as the user wrote it, comments and all. Every apiKey value is shown as
/// <see cref="Mask"/>; a save that keeps the mask keeps the key the file had.
/// </summary>
internal static partial class ConfigText
{
    public const string Mask = "********";

    public static string PathOf(TacitOptions options) => Path.Combine(options.TacitHome, "config.yaml");

    public static ConfigDocument Read(TacitOptions options)
    {
        var text = Load(PathOf(options));
        return new ConfigDocument(ContentHash.Of(text), Masked(text));
    }

    /// <summary>
    /// Checks the text as `tacit serve` would load it and writes it. Refused when the file changed since
    /// <paramref name="hash"/> was read, or when the text is not a valid config. The running service is not reloaded.
    /// </summary>
    public static ConfigWritten Save(TacitOptions options, string hash, string text)
    {
        var path = PathOf(options);
        var current = Load(path);
        if (ContentHash.Of(current) != hash)
            throw new TacitException(TacitError.ConfigChanged, "config.yaml changed since it was read; read it again and redo the change.");
        var unmasked = Unmasked(text, current);
        SettingsLoader.Read(options, path, unmasked);
        TextFile.Write(path, unmasked, hasBom: false);
        return new ConfigWritten(ContentHash.Of(unmasked), "Saved. Restart `tacit serve` to apply it.");
    }

    private static string Load(string path) =>
        File.Exists(path) ? File.ReadAllText(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        : throw new TacitException(TacitError.NotInitialized, $"No config at {path}. Run `tacit init` first.");

    private static string Masked(string text) => ApiKeyLine().Replace(text, match => match.Groups["key"].Value + Mask);

    // The mask under a model stands for the key the file holds under that model.
    private static string Unmasked(string text, string current)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (owner, value) in ApiKeys(current))
            keys[owner] = value;
        var lines = text.Split('\n');
        string? model = null;
        for (var i = 0; i < lines.Length; i++)
        {
            if (ModelLine().Match(lines[i]) is { Success: true } heading)
                model = heading.Groups["model"].Value;
            else if (ApiKeyLine().Match(lines[i]) is { Success: true } key && key.Groups["value"].Value.Trim().Trim('"', '\'') == Mask)
                lines[i] = model is not null && keys.TryGetValue(model, out var original) ? key.Groups["key"].Value + original : key.Groups["key"].Value + "\"\"";
        }
        return string.Join('\n', lines);
    }

    private static IEnumerable<(string Model, string Value)> ApiKeys(string text)
    {
        string? model = null;
        foreach (var line in text.Split('\n'))
        {
            if (ModelLine().Match(line) is { Success: true } heading)
                model = heading.Groups["model"].Value;
            else if (model is not null && ApiKeyLine().Match(line) is { Success: true } key)
                yield return (model, key.Groups["value"].Value.TrimEnd('\r'));
        }
    }

    [GeneratedRegex(@"^(?<key>[ \t]+apiKey:[ \t]*)(?<value>[^\r\n]*)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyLine();

    [GeneratedRegex(@"^[ \t]+(?<model>embedding|decision):[ \t]*(?:#.*)?\r?$", RegexOptions.CultureInvariant)]
    private static partial Regex ModelLine();
}
