using ConsoleAppFramework;
using Microsoft.Extensions.DependencyInjection;
using TacitMemory.Core;

namespace TacitMemory.Cli;

/// <summary>The process's streams; <see cref="InIsTerminal"/> says whether standard input could ever end without the user.</summary>
internal sealed record CliConsole(TextWriter Out, TextWriter Error, TextReader In, bool InIsTerminal);

internal static class CommandLine
{
    public static async Task<int> RunAsync(string[] args, TacitOptions options, CliConsole console, CancellationToken cancellationToken = default)
    {
        if (args.Length == 0)
            args = ["-h"];
        args = WithCanonicalWords(args);
        // A noun alone names no command; the framework would show the root help and exit 0.
        if (args.Length == 1 && Words.TryGetValue(args[0], out var verbs) && verbs.Length > 0 && !NounCommands.Contains(args[0]))
        {
            console.Error.WriteLine($"tacit {args[0]} needs one of: {string.Join(", ", verbs)}.");
            return 2;
        }
        // The framework shows the help, and exits 0, for a command given nothing at all; a missing argument is a usage error.
        if (NeedArguments.Contains(string.Join(' ', args)))
        {
            console.Error.WriteLine($"tacit {string.Join(' ', args)} needs arguments. Run tacit {string.Join(' ', args)} --help.");
            return 2;
        }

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
                    services.AddSingleton(new CommandRunner(options, console));
                });
            app.UseFilter<UsageFilter>();
            app.Add<Commands>();
            app.Add<MemoryCommands>();
            await app.RunAsync(args, cancellationToken);
            return Environment.ExitCode;
        }
        finally
        {
            Environment.ExitCode = previous;
        }
    }

    // Each command word, with the words that may follow it.
    private static readonly Dictionary<string, string[]> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["guide"] = [], ["init"] = [], ["serve"] = [], ["status"] = [], ["sync"] = [], ["reindex"] = [], ["search"] = [],
        ["probe"] = ["embedding", "decision"],
        ["page"] = ["get", "new", "update", "corroborate", "supersede", "list", "history"],
        ["ws"] = ["list", "show", "set", "log", "status"],
        ["rules"] = ["list", "show", "add"],
        ["raw"] = ["list", "show", "scan"],
        ["review"] = ["list", "approve", "reject"],
    };

    // Nouns that are also commands of their own.
    private static readonly HashSet<string> NounCommands = ["probe", "review"];

    private static readonly HashSet<string> NeedArguments =
    [
        "search", "page get", "page new", "page update", "page corroborate", "page supersede", "page history",
        "ws show", "ws set", "ws log", "ws status", "rules show", "raw show",
    ];

    // ConsoleAppFramework matches command names case-sensitively; canonicalize only the command words.
    private static string[] WithCanonicalWords(string[] args)
    {
        var words = (string[])args.Clone();
        if (words.Length == 0 || !Words.TryGetValue(words[0], out var verbs))
            return words;
        words[0] = Canonical(words[0], [.. Words.Keys]);
        if (words.Length > 1)
            words[1] = Canonical(words[1], verbs);
        return words;
    }

    private static string Canonical(string word, string[] names) =>
        names.FirstOrDefault(name => string.Equals(name, word, StringComparison.OrdinalIgnoreCase)) ?? word;
}

internal sealed class UsageFilter(CommandRunner run, ConsoleAppFilter next) : ConsoleAppFilter(next)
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
            run.Console.Error.WriteLine(e.Message);
        }
    }
}
