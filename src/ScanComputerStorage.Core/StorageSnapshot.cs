namespace ScanComputerStorage.Core;

public sealed record ScannedFile(
    string Path, long Bytes, DateTime ModifiedUtc, DateTime AccessedUtc,
    DateTime CreatedUtc, FileAttributes Attributes)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Extension => System.IO.Path.GetExtension(Path);
    public bool IsOffline => (Attributes & FileSafety.UnavailableContent) != 0;
}

public sealed class ScannedFolder(string path, ScannedFolder? parent = null, DateTime? modifiedUtc = null)
{
    private readonly List<ScannedFolder> folders = [];
    private readonly List<ScannedFile> files = [];

    public string Path { get; } = path;
    public string Name => System.IO.Path.GetFileName(Path) is { Length: > 0 } name ? name : Path;
    public ScannedFolder? Parent { get; } = parent;
    public IReadOnlyList<ScannedFolder> Folders => folders;
    public IReadOnlyList<ScannedFile> Files => files;
    public long Bytes { get; private set; }
    public long FileCount { get; private set; }
    public int FolderCount { get; private set; }
    public bool IsPartial { get; internal set; }
    public DateTime? OwnModifiedUtc { get; private set; } = NormalizeTimestamp(modifiedUtc);
    public DateTime? LatestModifiedUtc { get; private set; } = NormalizeTimestamp(modifiedUtc);
    public string? LatestModifiedPath { get; private set; } = NormalizeTimestamp(modifiedUtc) is null ? null : path;

    internal void Add(ScannedFolder folder) => folders.Add(folder);

    internal void Add(ScannedFile file)
    {
        files.Add(file);
        Bytes = checked(Bytes + file.Bytes);
        FileCount++;
        IncludeTimestamp(file.ModifiedUtc, file.Path);
    }

    internal void Include(ScannedFolder child)
    {
        Bytes = checked(Bytes + child.Bytes);
        FileCount += child.FileCount;
        FolderCount += 1 + child.FolderCount;
        IsPartial |= child.IsPartial;
        IncludeTimestamp(child.LatestModifiedUtc, child.LatestModifiedPath);
    }

    public IEnumerable<ScannedFolder> DescendantsAndSelf()
    {
        var pending = new Stack<ScannedFolder>();
        pending.Push(this);
        while (pending.TryPop(out var folder))
        {
            yield return folder;
            foreach (var child in folder.Folders)
                pending.Push(child);
        }
    }

    internal bool RemoveDirectFiles(HashSet<string> paths, DateTime? currentWrite)
    {
        long removedBytes = 0;
        var removedCount = files.RemoveAll(file =>
        {
            if (!paths.Contains(file.Path))
                return false;
            removedBytes += file.Bytes;
            return true;
        });
        for (ScannedFolder? folder = this; folder is not null; folder = folder.Parent)
        {
            folder.Bytes -= removedBytes;
            folder.FileCount -= removedCount;
        }
        if (NormalizeTimestamp(currentWrite) is not { } timestamp || OwnModifiedUtc == timestamp)
            return removedCount > 0;
        OwnModifiedUtc = timestamp;
        return true;
    }

    internal void RecalculateLatestWrite()
    {
        LatestModifiedUtc = OwnModifiedUtc;
        LatestModifiedPath = OwnModifiedUtc is null ? null : Path;
        foreach (var file in files)
            IncludeTimestamp(file.ModifiedUtc, file.Path);
        foreach (var folder in folders)
            IncludeTimestamp(folder.LatestModifiedUtc, folder.LatestModifiedPath);
    }

    private void IncludeTimestamp(DateTime? timestamp, string? source)
    {
        if (NormalizeTimestamp(timestamp) is not { } valid)
            return;
        if (LatestModifiedUtc is null || valid > LatestModifiedUtc ||
            (valid == LatestModifiedUtc && string.CompareOrdinal(source, LatestModifiedPath) < 0))
        {
            LatestModifiedUtc = valid;
            LatestModifiedPath = source;
        }
    }

    private static DateTime? NormalizeTimestamp(DateTime? timestamp) => timestamp is { Year: > 1601 } ? timestamp : null;
}

public sealed record StorageIssue(string Path, string Reason);

public sealed record ScanProgress(string Path, long Files, int Folders);

public sealed class StorageSnapshot(
    ScannedFolder root, IReadOnlyList<StorageIssue> issues, int issueCount, DateTime? capturedAtUtc = null)
{
    public ScannedFolder Root { get; } = root;
    public IReadOnlyList<StorageIssue> Issues { get; } = issues;
    public int IssueCount { get; } = issueCount;
    public DateTime CapturedAtUtc { get; } = capturedAtUtc ?? DateTime.UtcNow;

    public void RemoveFiles(IEnumerable<ScannedFile> files, IReadOnlyDictionary<string, DateTime>? currentDirectoryWrites = null)
    {
        var byDirectory = files.ToLookup(file => System.IO.Path.GetDirectoryName(file.Path), StringComparer.Ordinal);
        var folders = Root.DescendantsAndSelf().ToArray();
        var changed = new HashSet<ScannedFolder>();
        foreach (var folder in folders)
        {
            if (!byDirectory.Contains(folder.Path))
                continue;
            var currentWrite = currentDirectoryWrites?.GetValueOrDefault(folder.Path);
            if (folder.RemoveDirectFiles(byDirectory[folder.Path].Select(file => file.Path).ToHashSet(StringComparer.Ordinal), currentWrite))
            {
                for (ScannedFolder? parent = folder; parent is not null && changed.Add(parent); parent = parent.Parent)
                {
                }
            }
        }
        for (var index = folders.Length - 1; index >= 0; index--)
        {
            if (changed.Contains(folders[index]))
                folders[index].RecalculateLatestWrite();
        }
    }
}
