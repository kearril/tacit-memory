namespace TacitMemory.Core.Configuration;

internal static class CloudFileName
{
    public const string Default = "tacit-backup.zip";

    // Reject / \ : ? # % so the name cannot alter URI resolution (or act as a drive/scheme) or escape the download folder.
    public static bool IsValid(string name) =>
        name.Trim() == name
        && name.IndexOfAny(['/', '\\', ':', '?', '#', '%']) < 0
        && name.Length > ".zip".Length
        && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
}
