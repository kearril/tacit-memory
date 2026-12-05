using ConsoleAppFramework;
using Microsoft.Extensions.DependencyInjection;
using TacitMemory.Core;

namespace TacitMemory.Cli;

public sealed record CliConsole(
    TextWriter Out,
    TextWriter Error,
    TextReader In,
    bool OutIsTerminal,
    bool ErrorIsTerminal,
    bool InIsTerminal,
    bool NoColor)
{
    public bool StylesOut => OutIsTerminal && !NoColor;

    public bool StylesError => ErrorIsTerminal && !NoColor;
}

public static class CommandLine
{
    public static async Task<int> RunAsync(string[] args, TacitOptions options, CliConsole console, CancellationToken cancellationToken = default)
    {
        if (args.Length == 0)
            args = ["-h"];
        args = WithCanonicalWords(args);

        // The framework reports through the exit code property; keep the caller's value and restore it afterwards.
        var previous = Environment.ExitCode;
        Environment.ExitCode = 0;
        try
        {
            // The help is printed before routing, so these two are the only output the framework writes itself.
            ConsoleApp.Log = line => console.Out.WriteLine(line);
            ConsoleApp.LogError = line => console.Error.WriteLine(line);

            var app = ConsoleApp.Create()
                .ConfigureServices(services =>
                {
                    services.AddSingleton(options);
                    services.AddSingleton(console);
                });
            app.UseFilter<UsageFilter>();
            app.Add<Commands>();
            await app.RunAsync(args, cancellationToken);
            return Environment.ExitCode;
        }
        finally
        {
            Environment.ExitCode = previous;
        }
    }

    private static readonly string[] CommandNames = ["init", "serve", "connect", "disconnect", "show", "probe", "status", "consolidation", "reindex", "backup", "restore"];

    private static readonly string[] ShowNames = ["instructions", "rules", "resident", "skill", "tools", "remember", "consolidate"];

    private static readonly string[] ProbeNames = [.. ModelRoles.All.Select(ModelRoles.Name)];

    // ConsoleAppFramework matches command names case-sensitively; canonicalize only the command/subcommand words.
    private static string[] WithCanonicalWords(string[] args)
    {
        var words = (string[])args.Clone();
        if (words.Length == 0)
            return words;

        words[0] = Canonical(words[0], CommandNames);
        if (words[0] == "show" && words.Length > 1)
            words[1] = Canonical(words[1], ShowNames);
        if (words[0] == "probe" && words.Length > 1)
            words[1] = Canonical(words[1], ProbeNames);
        return words;
    }

    private static string Canonical(string word, string[] names) =>
        names.FirstOrDefault(name => string.Equals(name, word, StringComparison.OrdinalIgnoreCase)) ?? word;
}

internal sealed class UsageException(string message) : Exception(message);

internal sealed class UsageFilter(CliConsole console, ConsoleAppFilter next) : ConsoleAppFilter(next)
{
    public override async Task InvokeAsync(ConsoleAppContext context, CancellationToken cancellationToken)
    {
        try
        {
            await Next.InvokeAsync(context, cancellationToken);
        }
        catch (ArgumentParseFailedException e)
        {
            Environment.ExitCode = 2;
            console.Error.WriteLine(e.Message);
        }
    }
}
