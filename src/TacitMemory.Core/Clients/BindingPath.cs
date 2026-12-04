namespace TacitMemory.Core.Clients;

internal static class BindingPath
{
    public static readonly IEqualityComparer<string> Comparer = new PathComparer();

    public static bool Same(string a, string b) => Comparer.Equals(a, b);

    private sealed class PathComparer : IEqualityComparer<string>
    {
        private static readonly StringComparer Text = PathCase.Comparer;

        public bool Equals(string? x, string? y) => Text.Equals(Normalize(x!), Normalize(y!));

        public int GetHashCode(string obj) => Text.GetHashCode(Normalize(obj));

        private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}
