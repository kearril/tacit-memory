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
