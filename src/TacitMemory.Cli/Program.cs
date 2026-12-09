using System.Text;
using TacitMemory.Cli;
using TacitMemory.Core;

// The only place the process's streams and environment are read; everything else gets them through CommandLine.
// UTF-8 both ways whatever the platform's code page: Windows PowerShell 5.1 pipes would otherwise garble non-English text.
Console.OutputEncoding = Encoding.UTF8;
using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
var console = new CliConsole(
    Console.Out,
    Console.Error,
    input,
    InIsTerminal: !Console.IsInputRedirected,
    OutColor: TerminalStyle.AllowsColor(!Console.IsOutputRedirected),
    ErrorColor: TerminalStyle.AllowsColor(!Console.IsErrorRedirected),
    Width: TerminalStyle.TerminalWidth());
return await CommandLine.RunAsync(args, TacitOptions.FromEnvironment(), console);
