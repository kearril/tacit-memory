using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Clients;

internal sealed record BindingRecord(
    [property: JsonPropertyName("client")] string Client,
    [property: JsonPropertyName("contextFile")] string ContextFile,
    [property: JsonPropertyName("skillsFolder")] string SkillsFolder);

internal sealed class BindingStore(string tacitHome, MemoryLanguage language)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = CoreJson.Default,
    };

    private string FilePath => Path.Combine(tacitHome, "bindings.json");

    public IReadOnlyList<BindingRecord> Read()
    {
        if (!File.Exists(FilePath))
            return [];
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(FilePath), Json.For<BindingsFile>())?.Bindings ?? [];
        }
        catch (JsonException e)
        {
            throw new TacitException(TacitError.BindingsInvalid, Messages.BindingsInvalid.Format(language, FilePath, e.Message), e);
        }
    }

    public BindingRecord? Find(string client) => Read().FirstOrDefault(binding => binding.Client == client);

    public void Put(BindingRecord binding) =>
        Save([.. Read().Where(existing => existing.Client != binding.Client), binding]);

    public void Remove(string client) => Save([.. Read().Where(binding => binding.Client != client)]);

    private void Save(List<BindingRecord> bindings)
    {
        Directory.CreateDirectory(tacitHome);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new BindingsFile(bindings), Json.For<BindingsFile>()) + "\n");
    }

    internal sealed record BindingsFile([property: JsonPropertyName("bindings")] List<BindingRecord> Bindings);
}

internal static class BindingPath
{
    public static readonly IEqualityComparer<string> Comparer = new PathComparer();

    public static bool Same(string a, string b) => Comparer.Equals(a, b);

    private sealed class PathComparer : IEqualityComparer<string>
    {
        private static readonly StringComparer Text = PathCase.Comparer;

        public bool Equals(string? x, string? y) => Text.Equals(Normalize(x!), Normalize(y!));

        public int GetHashCode(string obj) => Text.GetHashCode(Normalize(obj));

        private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}

internal static class SharedPaths
{
    public static IReadOnlyList<BindingRecord> ContextFileUsers(IEnumerable<BindingRecord> bindings, string client, string contextFile) =>
        bindings.Where(binding => binding.Client != client && BindingPath.Same(binding.ContextFile, contextFile)).ToList();

    public static IReadOnlyList<BindingRecord> SkillsFolderUsers(IEnumerable<BindingRecord> bindings, string client, string skillsFolder) =>
        bindings.Where(binding => binding.Client != client && BindingPath.Same(binding.SkillsFolder, skillsFolder)).ToList();

    public static IReadOnlyList<string> SharedWith(IEnumerable<BindingRecord> bindings, BindingRecord binding) =>
        bindings
            .Where(other => other.Client != binding.Client
                && (BindingPath.Same(other.ContextFile, binding.ContextFile) || BindingPath.Same(other.SkillsFolder, binding.SkillsFolder)))
            .Select(other => other.Client)
            .ToList();

    public static string Names(IEnumerable<BindingRecord> users) => string.Join(", ", users.Select(user => user.Client));
}
