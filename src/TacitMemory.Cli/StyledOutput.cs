using System.Runtime.ExceptionServices;
using Spectre.Console;
using Spectre.Console.Rendering;
using TacitMemory.Core;

namespace TacitMemory.Cli;

internal static class StyledOutput
{
    private static readonly Style Bold = new(decoration: Decoration.Bold);
    private static readonly Style Highlight = new(Color.Yellow, decoration: Decoration.Bold);

    private readonly record struct Line(string Text, Color? Colour);

    public static void Status(TextWriter writer, StatusReport report)
    {
        var console = Create(writer);
        foreach (var column in report.Columns)
        {
            var rows = LinesOf(column).Select(line => (IRenderable)new Text(line.Text, StyleOf(line.Colour))).ToList();
            console.Write(new Panel(new Rows(rows)).Header(Markup.Escape(column.Title)).Expand());
        }
    }

    public static void Preview(TextWriter writer, RestorePreview preview)
    {
        var rows = preview.ReportLines
            .Select(line => (IRenderable)new Text(line.Text, line.Replaces ? Highlight : Style.Plain))
            .ToList();
        Create(writer).Write(new Panel(new Rows(rows)).Expand());
    }

    public static void Endpoint(TextWriter writer, BindingResult result)
    {
        foreach (var line in result.Before)
            writer.WriteLine(line);

        var rows = result.EndpointBlock.Select(line => (IRenderable)new Text(line, Bold)).ToList();
        Create(writer).Write(new Panel(new Rows(rows)).Expand());

        foreach (var line in result.After)
            writer.WriteLine(line);
    }

    public static void Probe(TextWriter writer, IReadOnlyList<ProbeReportLine> lines)
    {
        var rows = lines.Select(line => (IRenderable)new Text(line.Text, StyleOf(ColourOf(line.Level)))).ToList();
        Create(writer).Write(new Rows(rows));
    }

    public static async Task<T> WithIndicatorAsync<T>(TextWriter writer, Func<Task<T>> call)
    {
        var console = Create(writer, interactive: true);
        // A terminal that reports no size, such as TERM=dumb on Linux and macOS, reads as height 0, and the live display
        // then fails while it crops to that height. Spectre's own fallback of 24 rows is used instead.
        if (console.Profile.Height < 1)
            console.Profile.Height = 24;
        T? result = default;
        Exception? failure = null;
        await console.Progress()
            .AutoClear(true)
            .Columns(new SpinnerColumn(), new ElapsedTimeColumn())
            .StartAsync(async context =>
            {
                // Spectre requires a description; the columns shown are the spinner and the elapsed time, so it is never drawn.
                var task = context.AddTask("call");
                try
                {
                    result = await call();
                }
                catch (Exception e)
                {
                    failure = e;
                }
                finally
                {
                    task.StopTask();
                }
            });

        // The progress block may wrap what it sees; the caller's handlers match on the call's own exception.
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }

    private static IEnumerable<Line> LinesOf(IStatusColumn column)
    {
        var levels = column.LineLevels();
        return column.Lines.Select((text, index) => new Line(text, ColourOf(levels[index])));
    }

    private static Color? ColourOf(StatusLevel? level) => level switch
    {
        StatusLevel.Ok => Color.Green,
        StatusLevel.Attention => Color.Yellow,
        StatusLevel.Problem => Color.Red,
        _ => null,
    };

    private static Style StyleOf(Color? colour) => colour is { } value ? new Style(value) : Style.Plain;

    // Disable Spectre's default enrichers so CI variables (e.g. GITHUB_ACTIONS) do not override our terminal checks.
    private static IAnsiConsole Create(TextWriter writer, bool interactive = false) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Ansi = AnsiSupport.Yes,
        ColorSystem = ColorSystemSupport.Standard,
        Interactive = interactive ? InteractionSupport.Yes : InteractionSupport.No,
        Out = new AnsiConsoleOutput(writer),
        Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
    });
}
