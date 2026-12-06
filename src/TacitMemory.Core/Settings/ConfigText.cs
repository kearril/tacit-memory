using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Injection;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TacitMemory.Core.Settings;

/// <summary>config.yaml as text, for the API: <see cref="Hash"/> is of the file as it is on disk.</summary>
internal sealed record ConfigDocument(string Hash, string Text);

internal sealed record ConfigWritten(string Hash, string Message);

/// <summary>
/// Reads and saves config.yaml as the user wrote it, comments and all. Every apiKey value is shown as
/// <see cref="Mask"/>, found by the YAML structure whatever style it is written in; a save that keeps the mask keeps the
/// key the file had.
/// </summary>
internal static partial class ConfigText
{
    public const string Mask = "********";

    private static readonly JsonSerializerOptions Quoting = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, TypeInfoResolver = CoreJson.Default };
    private static readonly Lock Saving = new();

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
        lock (Saving)
        {
            var current = Load(path);
            if (ContentHash.Of(current) != hash)
                throw new TacitException(TacitError.ConfigChanged, "config.yaml changed since it was read; read it again and redo the change.");
            var unmasked = Unmasked(text, current, path);
            SettingsLoader.Read(options, path, unmasked);
            TextFile.Write(path, unmasked, hasBom: false);
            return new ConfigWritten(ContentHash.Of(unmasked), "Saved. Restart `tacit serve` to apply it.");
        }
    }

    private static string Load(string path) =>
        File.Exists(path) ? File.ReadAllText(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        : throw new TacitException(TacitError.NotInitialized, $"No config at {path}. Run `tacit init` first.");

    private static string Masked(string text)
    {
        // Text YAML cannot read has no structure to go by: every line that names apiKey is cut after the name.
        if (ApiKeys(text) is not { } keys)
            return AnyKeyLine().Replace(text, match => match.Groups["name"].Value + " " + Mask);
        var masked = Replace(text, keys.Select(key => (key.Start, key.End, Quote(Mask))));
        // A key commented out is still a key.
        return CommentedKey().Replace(masked, match => match.Groups["name"].Value + " " + Mask);
    }

    // The mask under a model stands for the key the file holds under that model.
    private static string Unmasked(string text, string current, string path)
    {
        if (ApiKeys(text) is not { } keys)
            throw new TacitException(TacitError.ConfigInvalid, $"{path}: the text is not valid YAML.");
        var original = (ApiKeys(current) ?? []).GroupBy(key => key.Model, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var replacements = new List<(int Start, int End, string Text)>();
        foreach (var key in keys.Where(key => key.Value == Mask))
        {
            if (!original.TryGetValue(key.Model, out var kept))
                throw new TacitException(TacitError.ConfigInvalid, $"{path}: models.{key.Model}.apiKey is masked, but the file has no key there to keep.");
            // The key as the file wrote it, when it fits on the line; a block scalar goes back quoted.
            var written = current[kept.Start..kept.End].TrimEnd();
            replacements.Add((key.Start, key.End, written.Contains('\n') ? Quote(kept.Value) : written));
        }
        return Replace(text, replacements);
    }

    private sealed record ApiKey(string Model, string Value, int Start, int End);

    // The apiKey values under models.*, with where their text is; null when the text is not YAML.
    private static List<ApiKey>? ApiKeys(string text)
    {
        var yaml = new YamlStream();
        try
        {
            yaml.Load(new StringReader(text));
        }
        catch (YamlException)
        {
            return null;
        }

        var keys = new List<ApiKey>();
        foreach (var document in yaml.Documents)
        {
            if (document.RootNode is not YamlMappingNode root || Child(root, "models") is not YamlMappingNode models)
                continue;
            foreach (var (name, model) in models.Children)
            {
                if (name is YamlScalarNode { Value: { } modelName } && model is YamlMappingNode map && Child(map, "apiKey") is YamlScalarNode key)
                    keys.Add(new ApiKey(modelName, key.Value ?? "", (int)key.Start.Index, (int)key.End.Index));
            }
        }
        return keys;
    }

    private static YamlNode? Child(YamlMappingNode map, string name) =>
        map.Children.FirstOrDefault(entry => entry.Key is YamlScalarNode { Value: var value } && value == name).Value;

    private static string Replace(string text, IEnumerable<(int Start, int End, string Text)> spans)
    {
        var result = new StringBuilder(text);
        foreach (var (start, end, replacement) in spans.OrderByDescending(span => span.Start))
        {
            // A block scalar's span takes the line break after it: keep it.
            var span = text[start..end];
            result.Remove(start, end - start).Insert(start, replacement + span[span.TrimEnd().Length..]);
        }
        return result.ToString();
    }

    // A YAML double-quoted scalar takes JSON string escapes.
    private static string Quote(string value) => JsonSerializer.Serialize(value, Quoting.For<string>());

    [GeneratedRegex(@"(?<name>[""']?apiKey[""']?[ \t]*:)[^\r\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex AnyKeyLine();

    [GeneratedRegex(@"(?<=#[^\r\n]*)(?<name>[""']?apiKey[""']?[ \t]*:)[^\r\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex CommentedKey();
}
