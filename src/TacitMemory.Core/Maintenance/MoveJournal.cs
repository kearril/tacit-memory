namespace TacitMemory.Core.Maintenance;

internal sealed class MoveJournal
{
    private readonly List<(string From, string To)> _moves = [];

    public void Move(string from, string to)
    {
        if (Directory.Exists(from))
            Directory.Move(from, to);
        else
            File.Move(from, to, overwrite: false);
        _moves.Add((from, to));
    }

    public void Undo()
    {
        var failures = new List<string>();
        for (var i = _moves.Count - 1; i >= 0; i--)
        {
            var (from, to) = _moves[i];
            try
            {
                if (Directory.Exists(to))
                    Directory.Move(to, from);
                else
                    File.Move(to, from, overwrite: false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures.Add($"{to} -> {from}: {e.Message}");
            }
        }

        _moves.Clear();
        if (failures.Count > 0)
            throw new IOException(string.Join("; ", failures));
    }

    public void Forget() => _moves.Clear();

    // Clear read-only attributes first because git writes read-only pack files that fail plain deletes.
    public static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
            return;
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(path, recursive: true);
    }
}
