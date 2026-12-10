namespace ScanComputerStorage.Core;

public sealed record ScannedFile(
    string Path, long Bytes, DateTime ModifiedUtc, DateTime AccessedUtc,
    DateTime CreatedUtc, FileAttributes Attributes)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Extension => System.IO.Path.GetExtension(Path);
    public bool IsOffline => (Attributes & FileSafety.UnavailableContent) != 0;
}

public sealed class ScannedFolder(string path, ScannedFolder? parent = null)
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

    internal void Add(ScannedFolder folder) => folders.Add(folder);

    internal void Add(ScannedFile file)
    {
        files.Add(file);
        Bytes = checked(Bytes + file.Bytes);
        FileCount++;
    }

    internal void Include(ScannedFolder child)
    {
        Bytes = checked(Bytes + child.Bytes);
        FileCount += child.FileCount;
        FolderCount += 1 + child.FolderCount;
        IsPartial |= child.IsPartial;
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

    internal void RemoveFiles(HashSet<string> paths)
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
    }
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

    public void RemoveFiles(IEnumerable<ScannedFile> files)
    {
        var byDirectory = files.ToLookup(file => System.IO.Path.GetDirectoryName(file.Path), StringComparer.Ordinal);
        foreach (var folder in Root.DescendantsAndSelf())
        {
            if (byDirectory.Contains(folder.Path))
                folder.RemoveFiles(byDirectory[folder.Path].Select(file => file.Path).ToHashSet(StringComparer.Ordinal));
        }
    }
}
