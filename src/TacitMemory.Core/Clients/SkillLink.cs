using System.ComponentModel;
using System.Diagnostics;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Clients;

// Uses directory junctions on Windows (no symlink privilege required) and symlinks elsewhere; never follows targets when removing.
internal static class SkillLink
{
    private enum State
    {
        Absent,

        Pointing,

        Occupied,
    }

    public enum RemoveOutcome
    {
        Removed,
        NotOurs,
        Absent,
    }

    public static void EnsureFree(string linkPath, string targetPath, MemoryLanguage language)
    {
        if (Inspect(linkPath, targetPath) == State.Occupied)
            throw Occupied(linkPath, language);
    }

    public static bool Put(string linkPath, string targetPath, MemoryLanguage language)
    {
        switch (Inspect(linkPath, targetPath))
        {
            case State.Pointing:
                return false;
            case State.Occupied:
                throw Occupied(linkPath, language);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
            Create(linkPath, targetPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or Win32Exception)
        {
            throw Refused(linkPath, targetPath, language, e);
        }

        // Creation can report success for a link that does not reach the skill, so the result is checked as well.
        if (Inspect(linkPath, targetPath) == State.Pointing)
            return true;
        DeleteIfLink(linkPath);
        throw Refused(linkPath, targetPath, language, null);
    }

    public static RemoveOutcome Remove(string linkPath, string targetPath)
    {
        switch (Inspect(linkPath, targetPath))
        {
            case State.Pointing:
                DeleteIfLink(linkPath);
                return RemoveOutcome.Removed;
            case State.Occupied:
                return RemoveOutcome.NotOurs;
            default:
                return RemoveOutcome.Absent;
        }
    }

    public static bool Points(string linkPath, string targetPath) => Inspect(linkPath, targetPath) == State.Pointing;

    private static State Inspect(string linkPath, string targetPath)
    {
        var entry = new DirectoryInfo(linkPath);
        var linkTarget = entry.LinkTarget;
        if (linkTarget is null)
            return entry.Exists || File.Exists(linkPath) ? State.Occupied : State.Absent;

        var resolved = Path.GetFullPath(linkTarget, Path.GetDirectoryName(linkPath)!);
        return BindingPath.Same(resolved, targetPath) ? State.Pointing : State.Occupied;
    }

    // Directory.Delete(path, false) removes a Windows junction without recursing; File.Delete unlinks Unix directory symlinks.
    private static void DeleteIfLink(string linkPath)
    {
        if (new DirectoryInfo(linkPath).LinkTarget is null)
            return;
        if (OperatingSystem.IsWindows())
            Directory.Delete(linkPath, recursive: false);
        else
            File.Delete(linkPath);
    }

    private static void Create(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
            CreateJunction(linkPath, targetPath);
        else
            Directory.CreateSymbolicLink(linkPath, targetPath);
    }

    // mklink /J is a cmd built-in that creates a junction without administrator/symlink privileges.
    private static void CreateJunction(string linkPath, string targetPath)
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            // The paths are quoted by hand: cmd treats characters such as & as operators outside quotes.
            Arguments = $"/d /c mklink /J \"{linkPath}\" \"{targetPath}\" 2>&1",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        using var process = Process.Start(startInfo) ?? throw new IOException("cmd.exe could not be started.");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new IOException(output.Trim());
    }

    private static TacitException Occupied(string linkPath, MemoryLanguage language) =>
        new(TacitError.SkillLinkRefused, Messages.SkillLinkOccupied.Format(language, linkPath));

    private static TacitException Refused(string linkPath, string targetPath, MemoryLanguage language, Exception? cause) =>
        new(
            TacitError.SkillLinkRefused,
            Messages.SkillLinkFailed.Format(language, linkPath, targetPath, cause?.Message ?? "the link does not point to the skill"),
            cause);
}
