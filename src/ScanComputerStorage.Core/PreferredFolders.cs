namespace ScanComputerStorage.Core;

public sealed class PreferredFolders
{
    private readonly string[] prefixes;
    public static PreferredFolders Empty { get; } = new([]);
    public IReadOnlyList<string> Paths { get; }

    public PreferredFolders(IEnumerable<string> paths)
    {
        var ordered = paths.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Paths = Array.AsReadOnly(ordered);
        prefixes = ordered.Select(path => Path.EndsInDirectorySeparator(path)
            ? path : path + Path.DirectorySeparatorChar).ToArray();
    }

    public bool Contains(string path) => Rank(path) != int.MaxValue;

    public int Rank(string path)
    {
        if (prefixes.Length == 0)
            return int.MaxValue;
        string fullPath;
        try
        {
            fullPath = Normalize(path);
        }
        catch (ArgumentException)
        {
            return int.MaxValue;
        }
        for (var index = 0; index < prefixes.Length; index++)
        {
            if (fullPath.Equals(Paths[index], StringComparison.OrdinalIgnoreCase) ||
                fullPath.StartsWith(prefixes[index], StringComparison.OrdinalIgnoreCase))
                return index;
        }
        return int.MaxValue;
    }

    public static string Normalize(string path)
    {
        if (OperatingSystem.IsWindows() && path?.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) == true)
            path = @"\\" + path[8..];
        else if (OperatingSystem.IsWindows() && path is [ '\\', '\\', '?', '\\', _, ':', '\\', .. ])
            path = path[4..];
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            (OperatingSystem.IsWindows() && (path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
             path.StartsWith(@"\\.\", StringComparison.Ordinal))))
            throw new ArgumentException("Cần đường dẫn đầy đủ tới thư mục hoặc tệp.", nameof(path));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}
