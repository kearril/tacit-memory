using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Tests;

public sealed class ClientRecordTests : CoreTestBase
{
    private const string Client = "probe-client";
    private readonly CapturingLoggerFactory _logs = new();

    public ClientRecordTests()
    {
        InitReady(withModels: true);
        OpenService(_logs);
    }

    private string StateFile => Path.Combine(Home.TacitHome, "clients.json");
    private int EventsFor(string name) => _logs.Entries.Count(entry => entry.Message.Contains(name, StringComparison.OrdinalIgnoreCase));

    private static ClientObservation Observed(
        string name = Client, string version = "1.2.3", string protocol = "2026-07-28",
        string[]? capabilities = null, string[]? extensions = null) =>
        new(name, version, protocol, capabilities ?? ["sampling"], extensions ?? ["io.example/tasks"]);

    private JsonElement Record(int index = 0)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(StateFile));
        return document.RootElement.GetProperty("clients")[index].Clone();
    }

    [Fact]
    public void Client_sightings_deduplicate_merge_capabilities_extensions_protocol_and_track_date()
    {
        Service.RecordClient(Observed(version: "9.8.7", protocol: "2025-11-25"));
        var first = Record();
        Assert.Equal(Client, first.GetProperty("name").GetString());
        Assert.False(first.TryGetProperty("version", out _));
        Assert.Equal("2025-11-25", first.GetProperty("protocolVersion").GetString());
        Assert.Equal(TestHome.Today.ToString("yyyy-MM-dd"), first.GetProperty("lastSeen").GetString());
        Assert.Equal(["sampling"], first.GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(["io.example/tasks"], first.GetProperty("extensions").EnumerateArray().Select(item => item.GetString()));
        Assert.Contains("9.8.7", Assert.Single(_logs.Entries, entry => entry.Message.Contains(Client, StringComparison.Ordinal)).Message, StringComparison.Ordinal);

        var bytesBefore = File.ReadAllBytes(StateFile);
        Service.RecordClient(Observed(name: "Probe-Client", version: "2.0.0", protocol: "2025-11-25"));
        Service.RecordClient(Observed(protocol: "2025-11-25", capabilities: [], extensions: []));
        Assert.Equal(1, EventsFor(Client));
        Assert.Equal(bytesBefore, File.ReadAllBytes(StateFile));
        Assert.Equal(Client, Record().GetProperty("name").GetString());

        Service.RecordClient(Observed(protocol: "2025-11-25", capabilities: ["elicitation"]));
        Assert.Equal(2, EventsFor(Client));
        Assert.Equal(["elicitation", "sampling"], Record().GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()));

        Service.RecordClient(Observed(protocol: "2025-11-25", extensions: ["io.example/apps"]));
        Assert.Equal(3, EventsFor(Client));
        Assert.Equal(["io.example/apps", "io.example/tasks"], Record().GetProperty("extensions").EnumerateArray().Select(item => item.GetString()));

        Service.RecordClient(Observed(protocol: "2026-07-28"));
        Assert.Equal(4, EventsFor(Client));
        Assert.Equal("2026-07-28", Record().GetProperty("protocolVersion").GetString());

        Home.Clock.Advance(TimeSpan.FromDays(1));
        Service.RecordClient(Observed());
        Assert.Equal(4, EventsFor(Client));
        Assert.Equal(TestHome.Today.AddDays(1).ToString("yyyy-MM-dd"), Record().GetProperty("lastSeen").GetString());
    }

    [Fact]
    public async Task Client_records_persist_and_grow_across_restarts_and_stay_out_of_backups()
    {
        Service.RecordClient(Observed(extensions: ["io.example/tasks"]));
        OpenService(_logs);

        Service.RecordClient(Observed(extensions: ["io.example/tasks"]));
        Assert.Equal(1, EventsFor(Client));

        Service.RecordClient(Observed(extensions: ["io.example/apps"]));
        Assert.Equal(["io.example/apps", "io.example/tasks"], Record().GetProperty("extensions").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(2, EventsFor(Client));

        var tacit = Home.Tacit();
        var offline = await tacit.OfflineStatus(tacit.LoadConfig());
        Assert.Equal(Client, Assert.Single(Assert.IsType<ClientsStatus>(offline.Clients).Items).Name);

        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        using var zip = ZipFile.OpenRead(backup.Location);
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.Contains("clients.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Control_chars_malformed_json_and_unwritable_state_file_are_handled_safely()
    {
        Service.RecordClient(Observed(name: "probe\u001b[31m-client", extensions: ["io.example/\u0007tasks"]));
        var text = File.ReadAllText(StateFile);
        Assert.DoesNotContain('\u001b', text);
        Assert.DoesNotContain('\u0007', text);
        Assert.Equal("probe[31m-client", Record().GetProperty("name").GetString());

        CloseService();
        File.WriteAllText(StateFile, """
            {"clients":[null,{"name":"probe-client","lastSeen":"2026-11-02","extensions":["io.example/tasks",null,"io.example/apps","io.example/tasks"]}]}
            """);
        var tacit = Home.Tacit();
        var item = Assert.Single(Assert.IsType<ClientsStatus>((await tacit.OfflineStatus(tacit.LoadConfig())).Clients).Items);
        Assert.Equal(["io.example/apps", "io.example/tasks"], item.Extensions);
        Assert.Empty(item.Capabilities);

        var reopened = OpenService(_logs);
        reopened.RecordClient(Observed(capabilities: ["roots"], extensions: []));
        Assert.Equal(["roots"], Record().GetProperty("capabilities").EnumerateArray().Select(value => value.GetString()));

        File.Delete(StateFile);
        Directory.CreateDirectory(StateFile);
        reopened.RecordClient(Observed(name: "another-client"));
        var warning = Assert.Single(_logs.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(StateFile, warning.Message, StringComparison.Ordinal);
    }
}
