using ScanComputerStorage.Core;

namespace ScanComputerStorage.Core.Tests;

public sealed class PreferredFolderTests
{
    private static readonly string BasePath = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "StoragePriorityTests");

    [Fact]
    public void RankUsesListOrderAndMatchesWholeDirectoryBoundaries()
    {
        var work = Path.Combine(BasePath, "Work");
        var archive = Path.Combine(work, "Archive");
        var folders = new PreferredFolders([archive + Path.DirectorySeparatorChar, work, work.ToUpperInvariant()]);
        Assert.Equal(2, folders.Paths.Count);
        Assert.Equal(0, folders.Rank(Path.Combine(archive, "project", "draft.txt")));
        Assert.Equal(1, folders.Rank(Path.Combine(work.ToUpperInvariant(), "draft.txt")));
        Assert.True(folders.Contains(work));
        Assert.False(folders.Contains(Path.Combine(BasePath, "Work-old", "draft.txt")));
        Assert.False(folders.Contains(Path.Combine(work, "..", "downloads", "draft.txt")));
    }

    [Fact]
    public void DriveRootCanProtectItsWholeTree()
    {
        var root = Path.GetPathRoot(BasePath)!;
        var preferences = new PreferredFolders([root]);
        Assert.True(preferences.Contains(BasePath));
        Assert.True(preferences.Contains(root));
    }

    [Fact]
    public void RelativeFolderIsRejected()
    {
        Assert.Throws<ArgumentException>(() => new PreferredFolders(["relative-folder"]));
    }

    [Fact]
    public void AddingPreferencePrunesPendingItemsAndReleasesTheirKeeperReservations()
    {
        var inside = FileAt("Work", "nested", "copy.bin");
        var nearby = FileAt("Work-old", "copy.bin");
        var keeper = FileAt("Downloads", "source.bin");
        var queue = new CleanupQueue();
        Assert.True(queue.TryAdd(new CleanupCandidate(inside, keeper, "verified")));
        Assert.True(queue.TryAdd(new CleanupCandidate(nearby, null, "manual")));
        Assert.True(queue.IsRetained(keeper.Path));

        Assert.Equal(1, queue.SetPreferredFolders(new PreferredFolders([Path.Combine(BasePath, "Work")])));
        Assert.Equal(nearby, Assert.Single(queue.Items).File);
        Assert.False(queue.IsRetained(keeper.Path));
        Assert.False(queue.TryAdd(new CleanupCandidate(inside, null, "manual")));

        Assert.Equal(0, queue.SetPreferredFolders(PreferredFolders.Empty));
        Assert.True(queue.TryAdd(new CleanupCandidate(inside, keeper, "verified")));
    }

    private static ScannedFile FileAt(params string[] parts)
    {
        var path = Path.Combine([BasePath, .. parts]);
        return new ScannedFile(path, 1, DateTime.UnixEpoch, DateTime.UnixEpoch, DateTime.UnixEpoch, FileAttributes.Normal);
    }
}
