using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Git;
using TacitMemory.Core.Injection;

namespace TacitMemory.Core.Transcripts;

/// <summary>A client whose sessions are captured: its configured name, its session format and where the sessions are.</summary>
internal sealed record TranscriptSource(string Client, string Format, string SessionsDir);

/// <summary>What one capture run did, or would do in a dry run.</summary>
internal sealed record TranscriptScan(int Added, int Updated, int Waiting, int Redactions);

/// <summary>Where a session file was captured to and what it held, so an unchanged session is skipped.</summary>
internal sealed record TranscriptMark(string Output, string Sha256, DateTime Mtime);

/// <summary>
/// Copies client sessions into raw/&lt;machine&gt;/&lt;client&gt;/&lt;YYYY-MM&gt;/&lt;session&gt;.jsonl as normalized, redacted
/// records, and commits each run's changes once. A session keeps the month of its first message, so a conversation
/// resumed in a later month updates the same file. Sessions changed within the idle window wait for a later run.
/// </summary>
internal sealed class TranscriptCollector(
    string rawPath, string stateDirectory, string machine, TimeSpan idle, TimeProvider time, ILogger logger)
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions StateOptions = new() { TypeInfoResolver = CoreJson.Default, WriteIndented = true };

    private string StatePath => Path.Combine(stateDirectory, "transcripts.json");

    public async Task<TranscriptScan> ScanAsync(IReadOnlyList<TranscriptSource> sources, bool dryRun, CancellationToken cancellationToken)
    {
        var marks = LoadMarks();
        var now = time.GetUtcNow().UtcDateTime;
        var changed = new List<string>();
        int added = 0, updated = 0, waiting = 0, redactions = 0;

        foreach (var source in sources)
        {
            foreach (var (path, session) in SessionFormats.Discover(source.Format, source.SessionsDir))
            {
                var mtime = File.GetLastWriteTimeUtc(path);
                if (now - mtime < idle)
                {
                    waiting++;
                    continue;
                }

                marks.TryGetValue(path, out var mark);
                if (mark is not null && mark.Mtime == mtime && (mark.Output.Length == 0 || File.Exists(Full(mark.Output))))
                    continue;

                var hits = 0;
                var entries = SessionFormats.Read(source.Format, ReadLines(path), Iso(mtime), logger, path)
                    .Select(entry => entry with { Text = Redaction.Apply(entry.Text, ref hits) })
                    .ToList();
                if (!entries.Any(entry => entry.IsDialog))
                {
                    marks[path] = new TranscriptMark("", "", mtime);
                    continue;
                }

                var content = Serialize(entries);
                var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
                var output = mark is { Output.Length: > 0 } ? mark.Output : OutputFor(source, session, entries[0].Ts, path, marks);
                var exists = File.Exists(Full(output));
                marks[path] = new TranscriptMark(output, sha, mtime);
                if (exists && mark?.Sha256 == sha)
                    continue;

                redactions += hits;
                if (exists)
                    updated++;
                else
                    added++;
                changed.Add(output);
                if (!dryRun)
                    TextFile.Write(Full(output), content, hasBom: false);
            }
        }

        if (dryRun)
            return new TranscriptScan(added, updated, waiting, redactions);

        SaveMarks(marks);
        if (changed.Count > 0)
            await CommitAsync(changed, added, updated, cancellationToken);
        return new TranscriptScan(added, updated, waiting, redactions);
    }

    private string Full(string output) => Path.Combine(rawPath, output);

    // Two sources that would land on the same file (the same session name in two project folders) are told apart by a
    // short hash of the source path.
    private string OutputFor(TranscriptSource source, string session, string firstTs, string path, Dictionary<string, TranscriptMark> marks)
    {
        var month = firstTs[..7];
        var output = $"{machine}/{source.Client}/{month}/{session}.jsonl";
        var taken = marks.Any(other => other.Key != path && other.Value.Output == output);
        return taken
            ? $"{machine}/{source.Client}/{month}/{session}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..8]}.jsonl"
            : output;
    }

    private async Task CommitAsync(List<string> changed, int added, int updated, CancellationToken cancellationToken)
    {
        var git = new GitCli(rawPath, MemoryLanguage.En);
        if (!git.IsRepositoryRoot())
            return;
        await git.RunAsync(cancellationToken, ["add", "--", .. changed]);
        await git.RunAsync(cancellationToken, ["commit", "--quiet", "-m", $"raw: {machine} +{added} ~{updated} sessions", "--", .. changed]);
    }

    // Shared read access, so a client that is still writing its session file is not blocked.
    private static IEnumerable<string> ReadLines(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    private static string Serialize(IEnumerable<TranscriptEntry> entries)
    {
        var text = new StringBuilder();
        foreach (var entry in entries)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            {
                writer.WriteStartObject();
                writer.WriteString("ts", entry.Ts);
                writer.WriteString("role", entry.Role);
                writer.WriteString(entry.Role == "tool" ? "summary" : "text", entry.Text);
                writer.WriteEndObject();
            }

            text.Append(Encoding.UTF8.GetString(buffer.ToArray())).Append('\n');
        }

        return text.ToString();
    }

    private static string Iso(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private Dictionary<string, TranscriptMark> LoadMarks()
    {
        if (!File.Exists(StatePath))
            return new Dictionary<string, TranscriptMark>(StringComparer.Ordinal);
        var stored = JsonSerializer.Deserialize(File.ReadAllText(StatePath), StateOptions.For<Dictionary<string, TranscriptMark>>());
        return new Dictionary<string, TranscriptMark>(stored ?? [], StringComparer.Ordinal);
    }

    private void SaveMarks(Dictionary<string, TranscriptMark> marks) =>
        TextFile.Write(StatePath, JsonSerializer.Serialize(marks, StateOptions.For<Dictionary<string, TranscriptMark>>()), hasBom: false);
}
