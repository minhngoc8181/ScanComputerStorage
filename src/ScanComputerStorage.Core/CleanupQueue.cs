namespace ScanComputerStorage.Core;

public sealed record CleanupCandidate(ScannedFile File, ScannedFile? RetainedCopy, string Reason);

public sealed class CleanupQueue
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly Dictionary<string, CleanupCandidate> items = new(Paths);
    private readonly Dictionary<string, int> retained = new(Paths);

    public IReadOnlyCollection<CleanupCandidate> Items => items.Values;
    public PreferredFolders PreferredFolders { get; private set; } = PreferredFolders.Empty;
    public bool Contains(string path) => items.ContainsKey(path);
    public bool IsRetained(string path) => retained.ContainsKey(path);

    public int SetPreferredFolders(PreferredFolders folders)
    {
        PreferredFolders = folders;
        var protectedPaths = items.Keys.Where(folders.Contains).ToArray();
        foreach (var path in protectedPaths)
            Remove(path);
        return protectedPaths.Length;
    }

    public bool TryAdd(CleanupCandidate item)
    {
        var path = item.File.Path;
        var keepPath = item.RetainedCopy?.Path;
        if (PreferredFolders.Contains(path) || FileSafety.IsProtected(item.File) || IsRetained(path) ||
            (keepPath is not null && (Paths.Equals(path, keepPath) || Contains(keepPath))))
            return false;

        if (items.TryGetValue(path, out var existing) &&
            (existing.RetainedCopy is not null || keepPath is null ||
             existing.File.Bytes != item.File.Bytes || existing.File.CreatedUtc != item.File.CreatedUtc ||
             existing.File.ModifiedUtc != item.File.ModifiedUtc))
            return false;

        items[path] = item;
        if (keepPath is not null)
            retained[keepPath] = retained.GetValueOrDefault(keepPath) + 1;
        return true;
    }

    public void Remove(string path)
    {
        if (!items.Remove(path, out var item) || item.RetainedCopy is not { } keeper)
            return;
        if (--retained[keeper.Path] == 0)
            retained.Remove(keeper.Path);
    }
}
