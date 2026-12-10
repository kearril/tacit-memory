using System.Text;
using TacitMemory.Core;
using TacitMemory.Core.Settings;
using TacitMemory.Core.Writing;

namespace TacitMemory.Cli;

/// <summary>What every command shares: exit codes, the text a write takes, and the call to the running service.</summary>
internal sealed class CommandRunner(TacitOptions options, CliConsole console)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public TacitOptions Options => options;

    public CliConsole Console => console;

    public string? CommandName { get; set; }

    /// <summary>0 success, 1 failed (the service down or refusing included), 2 a usage error.</summary>
    public async Task<int> Execute(Func<Task<int>> body)
    {
        try
        {
            return await body();
        }
        catch (UsageException e)
        {
            var style = console.ErrorStyle;
            console.Error.WriteLine($"{style.Red("Error:")} {e.Message}");
            var helpTarget = string.IsNullOrWhiteSpace(CommandName) ? "tacit --help" : $"tacit {CommandName} --help";
            console.Error.WriteLine(style.Dim($"Run '{helpTarget}' for details."));
            return 2;
        }
        catch (Exception e) when (e is TacitException or ServiceException or IOException or UnauthorizedAccessException)
        {
            return Fail(1, e.Message);
        }
    }

    public Task<int> WithService(Func<ServiceClient, Task<int>> call) => Execute(async () =>
    {
        using var api = new ServiceClient(() => SettingsLoader.Port(options));
        return await call(api);
    });

    /// <summary>
    /// The text a write takes: --body, else --file, else standard input when it is not a terminal. A terminal is never
    /// waited on.
    /// </summary>
    public string Body(string? body, string? file)
    {
        var text = body
            ?? (file is not null ? File.ReadAllText(file, Utf8)
            : console.InIsTerminal ? throw new UsageException("Give the text with --body, --file or standard input.")
            : console.In.ReadToEnd());
        return string.IsNullOrWhiteSpace(text) ? throw new UsageException("The text is empty.") : text;
    }

    /// <summary>Prints the answer as JSON, or as the text the command makes of it.</summary>
    public int Print<T>(ServiceReply reply, bool json, Func<T, string> text)
    {
        console.Out.WriteLine(json ? reply.Json : text(reply.Read<T>()).TrimEnd());
        return 0;
    }

    /// <summary>A write's result: the message on stdout when written, else on stderr with the entries it resembles.</summary>
    public int Written(ServiceReply reply, bool json)
    {
        var result = reply.Read<WriteResult>();
        if (json)
            console.Out.WriteLine(reply.Json);
        else if (result.Status == WriteStatus.Written)
            console.Out.WriteLine(result.Message);
        else
        {
            console.Error.WriteLine(result.Message);
            foreach (var similar in result.Similar)
                console.Error.WriteLine($"  {similar.Probability:0.00} {FirstLine(similar.Text)}");
        }
        return result.Status == WriteStatus.Written ? 0 : 1;
    }

    public static IReadOnlyList<string>? List(string? commaSeparated) =>
        commaSeparated?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();

    private int Fail(int exitCode, string message)
    {
        console.Error.WriteLine(message);
        return exitCode;
    }
}

internal sealed class UsageException(string message) : Exception(message);
