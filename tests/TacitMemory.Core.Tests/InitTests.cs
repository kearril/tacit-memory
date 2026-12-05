namespace TacitMemory.Core.Tests;

public sealed class InitTests : CoreTestBase
{
    [Fact]
    public async Task Init_creates_committed_repository_is_idempotent_and_refuses_conflicting_options()
    {
        var result = await Home.Tacit().InitAsync(new InitRequest { Language = MemoryLanguage.Zh });

        Assert.True(result.RepositoryCreated);
        Assert.Equal(Home.DefaultMemory, result.MemoryPath);
        Assert.False(File.Exists(Path.Combine(Home.TacitHome, "prompts", "rules.md")));
        Assert.Equal(".cache/\n", File.ReadAllText(Path.Combine(Memory, ".gitignore")));
        Assert.Equal("## Red lines\n\n## Working rules\n\n## Preferences\n\n## Profile\n", File.ReadAllText(Path.Combine(Memory, "persona.md")));
        Assert.Equal("## Candidates\n\n## Rejection list\n", File.ReadAllText(Path.Combine(Memory, "candidates.md")));
        Assert.Equal("## Workstream\n", File.ReadAllText(Path.Combine(Memory, "workstreams.md")));
        Assert.Equal("language: zh\n", File.ReadAllText(Path.Combine(Home.TacitHome, "config.yaml")));
        Assert.Equal("启动服务后，可在浏览器打开 Web 界面继续配置：http://127.0.0.1:18888/", result.Report.Split('\n')[^1]);
        Assert.Equal("tacit <tacit@localhost>|init: create memory repo\n", Git("log", "--format=%an <%ae>|%s"));
        Assert.Equal([".gitignore", "candidates.md", "pages/.gitkeep", "persona.md", "recent/.gitkeep", "workstreams.md"],
            Git("ls-files").Split('\n', StringSplitOptions.RemoveEmptyEntries).Order());
        Assert.Equal("", Git("status", "--porcelain"));

        var config = Path.Combine(Home.TacitHome, "config.yaml");
        var persona = Path.Combine(Memory, "persona.md");
        File.WriteAllText(persona, "## Preferences\n- 沟通：先要结论\n");
        File.Delete(Path.Combine(Memory, "workstreams.md"));

        var rerun = await Home.Tacit().InitAsync(new InitRequest());
        Assert.False(rerun.RepositoryCreated);
        Assert.Equal("## Preferences\n- 沟通：先要结论\n", File.ReadAllText(persona));
        Assert.Equal([Path.Combine(Memory, "workstreams.md")], rerun.Created);
        Assert.Contains(config, rerun.Existing);
        Assert.Contains(persona, rerun.Existing);
        Assert.Single(Git("log", "--format=%s").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(" M persona.md\n", Git("status", "--porcelain"));

        var conflict = await Assert.ThrowsAsync<TacitException>(() => Home.Tacit().InitAsync(new InitRequest { MemoryPath = Home.PathFor("elsewhere") }));
        Assert.Equal(TacitError.ConflictsWithConfig, conflict.Error);
        Assert.False(Directory.Exists(Home.PathFor("elsewhere")));
    }

    [Fact]
    public async Task Init_supports_custom_directory_english_and_existing_config_port()
    {
        var memory = Path.Combine(Home.PathFor("sync"), "记忆");
        Directory.CreateDirectory(memory);
        var custom = await Home.Tacit().InitAsync(new InitRequest { Language = MemoryLanguage.En, MemoryPath = memory, AskLanguage = () => throw new InvalidOperationException("asked") });

        Assert.True(custom.RepositoryCreated);
        Assert.Equal("## Candidates\n\n## Rejection list\n", File.ReadAllText(Path.Combine(memory, "candidates.md")));
        Assert.False(Directory.Exists(Home.DefaultMemory));
        Assert.Contains($"  path: '{memory}'\n", File.ReadAllText(Path.Combine(Home.TacitHome, "config.yaml")));
        Assert.Contains("language: en\n", File.ReadAllText(Path.Combine(Home.TacitHome, "config.yaml")));
        Assert.StartsWith("Created the memory repository: ", custom.Report);
        Assert.Equal("Once the service is running, continue the setup in the Web interface: http://127.0.0.1:18888/", custom.Report.Split('\n')[^1]);

        var again = await Home.Tacit().InitAsync(new InitRequest { AskLanguage = () => throw new InvalidOperationException("asked") });
        Assert.Equal(memory, again.MemoryPath);
        Assert.Equal(MemoryLanguage.En, again.Language);
        Assert.False(again.RepositoryCreated);

        using var withPort = new TestHome();
        Directory.CreateDirectory(withPort.TacitHome);
        File.WriteAllText(Path.Combine(withPort.TacitHome, "config.yaml"), "language: en\nserver:\n  port: 19001\n");
        var portResult = await withPort.Tacit().InitAsync(new InitRequest());
        Assert.EndsWith("http://127.0.0.1:19001/", portResult.Report);
    }

    [Theory]
    [InlineData(MemoryLanguage.Zh)]
    [InlineData(MemoryLanguage.En)]
    public async Task Init_without_a_language_asks_once_and_writes_it(MemoryLanguage answer)
    {
        var asked = 0;

        var result = await Home.Tacit().InitAsync(new InitRequest { AskLanguage = () => { asked++; return answer; } });

        Assert.Equal(1, asked);
        Assert.StartsWith("## Red lines\n", File.ReadAllText(Path.Combine(result.MemoryPath, "persona.md")));
        Assert.Contains($"language: {answer.ToString().ToLowerInvariant()}\n", File.ReadAllText(Path.Combine(Home.TacitHome, "config.yaml")));
    }

    [Fact]
    public async Task Init_refuses_non_empty_directory_before_asking_and_existing_config_without_language()
    {
        var notes = Home.PathFor("notes");
        Directory.CreateDirectory(notes);
        File.WriteAllText(Path.Combine(notes, "todo.txt"), "milk");
        var customErr = await Assert.ThrowsAsync<TacitException>(() => Home.Tacit().InitAsync(new InitRequest { Language = MemoryLanguage.Zh, MemoryPath = notes }));
        Assert.Equal(TacitError.MemoryDirectoryNotEmpty, customErr.Error);
        Assert.Contains(notes, customErr.Message);
        Assert.Equal(["todo.txt"], Directory.EnumerateFileSystemEntries(notes).Select(Path.GetFileName));
        Assert.False(Directory.Exists(Home.TacitHome));

        Directory.CreateDirectory(Memory);
        File.WriteAllText(Path.Combine(Memory, "notes.txt"), "mine");
        var asked = 0;
        var defaultErr = await Assert.ThrowsAsync<TacitException>(() => Home.Tacit().InitAsync(new InitRequest { AskLanguage = () => { asked++; return MemoryLanguage.Zh; } }));
        Assert.Equal(TacitError.MemoryDirectoryNotEmpty, defaultErr.Error);
        Assert.Equal(0, asked);
        Assert.StartsWith("The directory ", defaultErr.Message, StringComparison.Ordinal);

        Directory.Delete(Memory, recursive: true);
        var configPath = Path.Combine(Home.TacitHome, "config.yaml");
        File.WriteAllText(configPath, "server:\n  port: 19001\n");
        var badConfig = await Assert.ThrowsAsync<TacitException>(() => Home.Tacit().InitAsync(new InitRequest { Language = MemoryLanguage.En, AskLanguage = () => throw new InvalidOperationException("asked") }));
        Assert.Equal(TacitError.ConfigInvalid, badConfig.Error);
        Assert.Contains("language", badConfig.Message, StringComparison.Ordinal);
        Assert.Equal("server:\n  port: 19001\n", File.ReadAllText(configPath));
        Assert.False(Directory.Exists(Memory));
    }
}
