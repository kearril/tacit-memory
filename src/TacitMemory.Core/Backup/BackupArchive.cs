using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Git;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Backup;

internal enum BackupKind
{
    Auto,
    Manual,
    PreRestore,
    Cloud,
}

internal sealed record MemoryCommit(string Hash, string Subject)
{
    public static async Task<MemoryCommit> ReadAsync(string memoryPath, MemoryLanguage language, CancellationToken cancellationToken)
    {
        var git = new GitCli(memoryPath, language);
        var hash = (await git.RunAsync(cancellationToken, "rev-parse", "HEAD")).Trim();
        var subject = (await git.RunAsync(cancellationToken, "log", "-1", "--format=%s", hash)).Trim();
        return new MemoryCommit(hash, subject);
    }
}

internal static class BackupNames
{
    public static string Stamp(TacitOptions options) =>
        options.Time.GetLocalNow().ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
}

internal sealed class BackupArchive(TacitOptions options, TacitConfig config)
{
    private static readonly string[] ConfigFiles = ["config.yaml", "bindings.json"];

    public async Task<long> WriteAsync(BackupKind kind, string destination, CancellationToken cancellationToken)
    {
        if (File.Exists(destination))
            throw new TacitException(TacitError.BackupExists, BackupMessages.BackupExists.Format(config.Language, destination));

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var partial = destination + ".partial";
        var commit = await MemoryCommit.ReadAsync(config.MemoryPath, config.Language, cancellationToken);

        try
        {
            var entries = new List<string>();
            using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var relative in MemoryFiles(config.MemoryPath, ""))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    AddFile(zip, MemoryLayout.Full(config.MemoryPath, relative), "memory/" + relative);
                    entries.Add("memory/" + relative);
                }
                foreach (var name in ConfigFiles)
                {
                    var path = Path.Combine(options.TacitHome, name);
                    if (!File.Exists(path))
                        continue;
                    cancellationToken.ThrowIfCancellationRequested();
                    AddFile(zip, path, name);
                    entries.Add(name);
                }
                var prompts = PromptFiles.Folder(options.TacitHome);
                if (Directory.Exists(prompts))
                {
                    foreach (var relative in MemoryFiles(prompts, ""))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        AddFile(zip, Path.Combine(prompts, relative), "prompts/" + relative);
                        entries.Add("prompts/" + relative);
                    }
                }

                var manifest = new BackupManifest(options.Time.GetUtcNow(), ProductVersion.Current, KindName(kind), commit.Hash, commit.Subject, entries);
                using var manifestStream = zip.CreateEntry("manifest.json").Open();
                JsonSerializer.Serialize(manifestStream, manifest, BackupManifest.Json.For<BackupManifest>());
            }

            File.Move(partial, destination, overwrite: false);
            return new FileInfo(destination).Length;
        }
        finally
        {
            if (File.Exists(partial))
                File.Delete(partial);
        }
    }

    private static string KindName(BackupKind kind) => kind switch
    {
        BackupKind.Auto => "auto",
        BackupKind.Manual => "manual",
        BackupKind.PreRestore => "pre-restore",
        BackupKind.Cloud => "remote",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static IEnumerable<string> MemoryFiles(string directory, string prefix)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            var name = Path.GetFileName(path);
            if (Directory.Exists(path))
            {
                if (name == MemoryLayout.Cache)
                    continue;
                foreach (var nested in MemoryFiles(path, prefix + name + "/"))
                    yield return nested;
            }
            else
            {
                yield return prefix + name;
            }
        }
    }

    private static void AddFile(ZipArchive zip, string path, string entryName)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        // Git may hold its files open while another write commits; read them the way git itself shares them.
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var destination = entry.Open();
        source.CopyTo(destination);
    }
}
