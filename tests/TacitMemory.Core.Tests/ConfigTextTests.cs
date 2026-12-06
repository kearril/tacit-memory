using TacitMemory.Core.Settings;

namespace TacitMemory.Core.Tests;

public sealed class ConfigTextTests : IDisposable
{
    private readonly TestHome _home = new();

    public void Dispose() => _home.Dispose();

    private TacitOptions Options => new() { TacitHome = _home.TacitHome, UserHome = _home.UserHome, HostName = "workstation" };

    private string Write(string models)
    {
        Directory.CreateDirectory(_home.TacitHome);
        var text = "models:\n" + models;
        File.WriteAllText(ConfigText.PathOf(Options), text);
        return text;
    }

    [Theory]
    [InlineData("  embedding: {url: http://localhost:9/v1, model: m, apiKey: flow-secret}\n  decision:\n    url: http://localhost:9/v1\n    model: m\n", "flow-secret")]
    [InlineData("  embedding:\n    url: http://localhost:9/v1\n    model: m\n    \"apiKey\": quoted-secret\n  decision:\n    url: http://localhost:9/v1\n    model: m\n", "quoted-secret")]
    [InlineData("  embedding:\n    url: http://localhost:9/v1\n    model: m\n    apiKey: >-\n      block-secret\n  decision:\n    url: http://localhost:9/v1\n    model: m\n", "block-secret")]
    [InlineData("  embedding:\n    url: http://localhost:9/v1\n    model: m\n    # apiKey: comment-secret\n  decision:\n    url: http://localhost:9/v1\n    model: m\n", "comment-secret")]
    public void Keys_are_hidden_however_they_are_written_and_kept_on_save(string models, string secret)
    {
        var original = Write(models);

        var read = ConfigText.Read(Options);

        Assert.DoesNotContain(secret, read.Text, StringComparison.Ordinal);
        ConfigText.Save(Options, read.Hash, read.Text);
        var saved = SettingsLoader.Read(Options, ConfigText.PathOf(Options), File.ReadAllText(ConfigText.PathOf(Options)));
        Assert.Equal(SettingsLoader.Read(Options, ConfigText.PathOf(Options), original).Embedding.ApiKey?.Value, saved.Embedding.ApiKey?.Value);
    }

    [Fact]
    public void A_masked_key_with_nothing_to_keep_is_refused()
    {
        var read = Write("  embedding:\n    url: http://localhost:9/v1\n    model: m\n  decision:\n    url: http://localhost:9/v1\n    model: m\n");
        var hash = ConfigText.Read(Options).Hash;

        var refused = Assert.Throws<TacitException>(() => ConfigText.Save(Options, hash, read.Replace("model: m\n  decision", "model: m\n    apiKey: \"********\"\n  decision", StringComparison.Ordinal)));

        Assert.Equal(TacitError.ConfigInvalid, refused.Error);
    }
}
