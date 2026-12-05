using System.Net;

namespace TacitMemory.Core.Tests;

public sealed class ReloadTests : CoreTestBase
{
    public ReloadTests() => InitReady("retrieval: { topK: 3 }\n");

    private void Hand(string slug, string title, string body) =>
        WriteMemoryFile(Path.Combine("pages", "p", slug + ".md"),
            $"---\ntitle: {title}\naliases: [别名一, 别名二]\ndates: {{ first: 2026-10-01, last: 2026-10-05 }}\n---\n\n{body}\n");

    private void Save(Func<ConfigFile, ConfigFile> change) => Home.Tacit().SaveConfig(change(Home.Tacit().ReadConfigFile()));

    [Fact]
    public async Task Reload_applies_live_settings_preserves_restart_keys_state_secrets_and_updates_browser_and_machine()
    {
        Home.Bind();
        var agents = Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");
        Assert.Contains("Machine: test-machine\n", File.ReadAllText(agents));

        var browse = Service.Browse;
        foreach (var slug in (string[])["a", "b", "c"])
            Hand(slug, $"部署问题 {slug}", "## 经过\n部署失败");
        Assert.Equal(3, (await browse.PagesAsync()).Pages.Count);
        Assert.Contains("3 result(s).", (await RecallAsync(query: "部署失败")).Text);

        Service.RecordExtraListener(IPAddress.Parse("192.168.1.10"), 18888, failureReason: null);
        var listener = Service.ExtraListener;
        Home.Clock.Advance(TimeSpan.FromMinutes(5));
        var beforeStatus = await Service.Reports.StatusAsync(new Uri("http://127.0.0.1:18888/mcp"));
        Assert.Equal(300, beforeStatus.Service!.UptimeSeconds);

        var view = Service.Settings.ConfigView();
        Assert.Null(view.File.Models.Decision!.ApiKey);
        var saved = await Service.Settings.SaveConfigAsync(
            view.File with
            {
                Retrieval = view.File.Retrieval with { TopK = 1 },
                Machine = new MachineFile("server-box", "构建服务器"),
            },
            view.Hash);
        Assert.Empty(saved.Restart);
        Assert.Equal(1, Service.Config.Retrieval.TopK);
        Assert.Contains("1 result(s).", (await RecallAsync(query: "部署失败")).Text);
        Assert.Equal("test-key", Home.Tacit().ReadConfigFile().Models.Decision!.ApiKey);
        Assert.Equal(new MachineConfig("server-box", "构建服务器"), Service.Config.Machine);
        Assert.Contains("Machine: server-box \u2014 构建服务器\n", File.ReadAllText(agents));
        Assert.Same(listener, Service.ExtraListener);
        Assert.Equal(300, (await Service.Reports.StatusAsync(new Uri("http://127.0.0.1:18888/mcp"))).Service!.UptimeSeconds);

        Hand("d", "回滚问题", "## 经过\n回滚失败");
        Assert.Equal(["p/a", "p/b", "p/c", "p/d"], (await browse.PagesAsync()).Pages.Select(page => page.Id).Order());

        var running = Service.Config;
        Directory.CreateDirectory(Path.Combine(Home.UserHome, "elsewhere", ".git"));
        Save(file => file with
        {
            Server = new ServerFile(Port: 19999, Host: "192.168.1.10"),
            Memory = new MemoryFile("~/elsewhere"),
            Language = "en",
            Limits = new LimitsFile(Brief: 1200, Page: new PageLimitsFile(MinAliases: 4)),
        });
        await Service.ReloadAsync();
        Assert.Equal(running.Port, Service.Config.Port);
        Assert.Equal(running.ExtraAddress, Service.Config.ExtraAddress);
        Assert.Equal(running.MemoryPath, Service.Config.MemoryPath);
        Assert.Equal(running.Language, Service.Config.Language);
        Assert.Equal(running.Limits.Page, Service.Config.Limits.Page);
        Assert.Equal(1200, Service.Config.Limits.Brief);
    }

    [Fact]
    public async Task Failed_reload_keeps_old_config_rolls_back_save_and_fails_service_if_neither_opens()
    {
        Hand("a", "部署问题 a", "## 经过\n部署失败");
        var path = Path.Combine(Home.TacitHome, "config.yaml");
        var beforeText = File.ReadAllText(path);
        var view = Service.Settings.ConfigView();
        Service.OnOpening = config => { if (config.Retrieval.TopK == 1) throw new IOException("index is locked"); };

        var saveErr = await Assert.ThrowsAsync<TacitException>(
            () => Service.Settings.SaveConfigAsync(view.File with { Retrieval = view.File.Retrieval with { TopK = 1 } }, view.Hash));
        Assert.Equal(TacitError.ReloadFailed, saveErr.Error);
        Assert.Equal(beforeText, File.ReadAllText(path));
        Assert.Equal(3, Service.Config.Retrieval.TopK);

        var running = Service.Config;
        Save(file => file with { Retrieval = file.Retrieval with { TopK = 1 } });
        var reloadErr = await Assert.ThrowsAsync<TacitException>(() => Service.ReloadAsync());
        Assert.Equal(TacitError.ReloadFailed, reloadErr.Error);
        Assert.Contains("index is locked", reloadErr.Message);
        Assert.Equal(running, Service.Config);
        Assert.Contains("1 result(s).", (await RecallAsync(query: "部署失败")).Text);
        Assert.False(Service.Failed.IsCompleted);

        Service.OnOpening = _ => throw new IOException("disk is full");
        var fatal = await Assert.ThrowsAsync<TacitException>(() => Service.ReloadAsync());
        Assert.Equal(TacitError.ReloadFailed, fatal.Error);
        Assert.Contains("disk is full", (await Service.Failed.WaitAsync(TimeSpan.FromSeconds(5))).Message);
    }

    [Fact]
    public async Task A_write_that_arrives_during_a_reload_waits_for_it_then_runs()
    {
        using var opening = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Save(file => file with { Retrieval = file.Retrieval with { TopK = 1 } });
        Service.OnOpening = _ => { opening.Set(); release.Wait(TimeSpan.FromSeconds(10)); };

        var reload = Task.Run(() => Service.ReloadAsync());
        Assert.True(opening.Wait(TimeSpan.FromSeconds(10)));
        var write = Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "重新加载期间写下的活动" });
        await Task.Delay(300);
        Assert.False(write.IsCompleted);

        release.Set();
        await reload.WaitAsync(TimeSpan.FromSeconds(10));
        var result = await write.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(result.IsError, result.Text);
        Assert.Contains("重新加载期间写下的活动", (await RecallAsync(query: "重新加载期间")).Text);
    }
}
