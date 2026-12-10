using ScanComputerStorage.Core;

namespace ScanComputerStorage.Core.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("storage-tests-").FullName;
    private string DataRoot => Path.Combine(root, "data");

    [Fact]
    public void ScannerAggregatesEveryDescendantAndUpdatesAncestorsAfterRecycle()
    {
        Write("one.txt", [1, 2, 3]);
        var second = Write("a/b/two.bin", [1, 2, 3, 4, 5]);
        Directory.CreateDirectory(Path.Combine(DataRoot, "empty"));
        var snapshot = new StorageScanner().Scan(DataRoot);
        var folder = Assert.Single(snapshot.Root.Folders, item => item.Name == "a");
        var child = Assert.Single(folder.Folders);
        Assert.Equal(8, snapshot.Root.Bytes);
        Assert.Equal(2, snapshot.Root.FileCount);
        Assert.Equal(3, snapshot.Root.FolderCount);
        Assert.Equal(5, folder.Bytes);
        Assert.Equal(1, child.FileCount);
        var removed = Assert.Single(child.Files, file => file.Path == second);

        snapshot.RemoveFiles([removed]);

        Assert.Equal(3, snapshot.Root.Bytes);
        Assert.Equal(1, snapshot.Root.FileCount);
        Assert.Equal(0, folder.Bytes);
        Assert.Empty(child.Files);
    }

    [Fact]
    public async Task LatestWriteIncludesNestedFilesAndFoldersAndSurvivesJsonRoundTrip()
    {
        var filePath = Write("a/b/new.bin", [1, 2, 3]);
        var folderPath = Directory.CreateDirectory(Path.Combine(DataRoot, "a", "empty")).FullName;
        var old = new DateTime(2024, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var emptyFolderTime = old.AddDays(2);
        var fileTime = old.AddDays(3);
        File.SetLastWriteTimeUtc(filePath, fileTime);
        Directory.SetLastWriteTimeUtc(DataRoot, old);
        Directory.SetLastWriteTimeUtc(Path.Combine(DataRoot, "a"), old);
        Directory.SetLastWriteTimeUtc(Path.Combine(DataRoot, "a", "b"), old);
        Directory.SetLastWriteTimeUtc(folderPath, emptyFolderTime);

        var snapshot = new StorageScanner().Scan(DataRoot);
        Assert.Equal(fileTime, snapshot.Root.LatestModifiedUtc);
        Assert.Equal(filePath, snapshot.Root.LatestModifiedPath);
        Assert.Equal(old, snapshot.Root.OwnModifiedUtc);
        var json = Path.Combine(root, "folder-timestamps.json");
        await SnapshotJson.SaveAsync(snapshot, json);
        var restored = await SnapshotJson.LoadAsync(json);
        Assert.Equal(fileTime, restored.Root.LatestModifiedUtc);
        Assert.Equal(filePath, restored.Root.LatestModifiedPath);
        var file = Assert.Single(restored.Root.DescendantsAndSelf().SelectMany(folder => folder.Files));

        restored.RemoveFiles([file]);
        Assert.Equal(emptyFolderTime, restored.Root.LatestModifiedUtc);
        Assert.Equal(folderPath, restored.Root.LatestModifiedPath);

        var latest = old.AddDays(4);
        snapshot.RemoveFiles([file], new Dictionary<string, DateTime> { [Path.GetDirectoryName(filePath)!] = latest });
        Assert.Equal(latest, snapshot.Root.LatestModifiedUtc);
        Assert.Equal(Path.GetDirectoryName(filePath), snapshot.Root.LatestModifiedPath);
    }

    [Fact]
    public async Task VersionOneSnapshotComputesFolderDateFromRecordedFiles()
    {
        var path = Write("a/b/report.txt", [2]);
        var empty = Directory.CreateDirectory(Path.Combine(DataRoot, "empty")).FullName;
        var original = new StorageScanner().Scan(DataRoot);
        var json = Path.Combine(root, "legacy.json");
        await SnapshotJson.SaveAsync(original, json);
        var node = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(json))!;
        node["schemaVersion"] = 1;
        foreach (var folder in node["folders"]!.AsArray())
            folder!.AsObject().Remove("modifiedUtc");
        await File.WriteAllTextAsync(json, node.ToJsonString());

        var snapshot = await SnapshotJson.LoadAsync(json);
        var file = Assert.Single(snapshot.Root.DescendantsAndSelf().SelectMany(folder => folder.Files));
        Assert.Equal(file.ModifiedUtc, snapshot.Root.LatestModifiedUtc);
        Assert.Equal(path, snapshot.Root.LatestModifiedPath);
        Assert.Null(snapshot.Root.Folders.Single(folder => folder.Path == empty).LatestModifiedUtc);
    }

    [Fact]
    public void DuplicateFinderSeparatesSampleCollisionFromFullMatches()
    {
        var content = new byte[512 * 1024];
        new Random(42).NextBytes(content);
        Write("one.bin", content);
        Write("a/two.bin", content);
        content[96 * 1024] ^= 1;
        var different = Write("three.bin", content);
        Write("differently-sized.bin", new byte[102]);
        var files = new StorageScanner().Scan(DataRoot).Root.DescendantsAndSelf()
            .SelectMany(folder => folder.Files).ToArray();

        var finder = new DuplicateFinder();
        var sampled = Assert.Single(finder.Find(files, DuplicateMode.Sampled).Groups);
        var verified = Assert.Single(finder.Find(files, DuplicateMode.Verified).Groups);
        Assert.Equal(3, sampled.Files.Count);
        Assert.Equal(2, verified.Files.Count);
        Assert.DoesNotContain(verified.Files, file => file.Path == different);
        Assert.True(DuplicateFinder.HaveSameBytes(verified.Files[0], verified.Files[1]));
        Assert.False(DuplicateFinder.HaveSameBytes(verified.Files[0], sampled.Files.Single(file => file.Path == different)));
    }

    [Theory]
    [InlineData(1024, 2)]
    [InlineData(256 * 1024, 6)]
    [InlineData(510 * 1024, 6)]
    public void SampleStageReadsLaterBlocksOnlyAfterMatchingHead(int differenceOffset, int expectedSampleBlocks)
    {
        var bytes = new byte[512 * 1024];
        Write("report.dat", bytes);
        bytes[differenceOffset] = 3;
        Write("report-copy.dat", bytes);
        var files = new StorageScanner().Scan(DataRoot).Root.Files;

        var result = new DuplicateFinder().Find(files, DuplicateMode.Verified);
        Assert.Empty(result.Groups);
        Assert.Equal((long)expectedSampleBlocks * DuplicateFinder.SampleBytes, result.SampledBytes);
        Assert.Equal(0, result.FullHashedBytes);
    }

    [Fact]
    public void SmallFilesAreVerifiedUsingTheHashAlreadyReadByTheSampleStage()
    {
        Write("a.txt", [1, 2, 3]);
        Write("b.txt", [1, 2, 3]);
        var files = new StorageScanner().Scan(DataRoot).Root.Files;
        var result = new DuplicateFinder().Find(files, DuplicateMode.Verified);
        Assert.Equal(DuplicateMode.Verified, Assert.Single(result.Groups).Mode);
        Assert.Equal(6, result.SampledBytes);
        Assert.Equal(0, result.FullHashedBytes);
    }

    [Fact]
    public void QueueReservesTheKeptPathAcrossGroupsAndManualSelections()
    {
        Write("retained.bin", [1]);
        Write("copy1.bin", [1]);
        Write("copy2.bin", [1]);
        var files = new StorageScanner().Scan(DataRoot).Root.Files.ToDictionary(file => file.Name);
        var queuePath = Path.Combine(Path.GetPathRoot(DataRoot)!, "StorageQueueUnitTests");
        var retained = files["retained.bin"] with { Path = Path.Combine(queuePath, "retained.bin") };
        var first = files["copy1.bin"] with { Path = Path.Combine(queuePath, "copy1.bin") };
        var second = files["copy2.bin"] with { Path = Path.Combine(queuePath, "copy2.bin") };
        var queue = new CleanupQueue();

        Assert.True(queue.TryAdd(new CleanupCandidate(first, retained, "verified")));
        Assert.True(queue.TryAdd(new CleanupCandidate(second, retained, "verified")));
        Assert.False(queue.TryAdd(new CleanupCandidate(retained with { Path = retained.Path.ToUpperInvariant() }, null, "manual")));
        queue.Remove(first.Path);
        Assert.True(queue.IsRetained(retained.Path));
        Assert.False(queue.TryAdd(new CleanupCandidate(first, second, "verified")));
        queue.Remove(second.Path);
        Assert.False(queue.IsRetained(retained.Path));
        Assert.True(queue.TryAdd(new CleanupCandidate(retained, null, "manual")));
        Assert.False(queue.TryAdd(new CleanupCandidate(first, retained, "verified")));
        Assert.Equal(retained, Assert.Single(queue.Items).File);
        Assert.True(files.Values.All(file => File.Exists(file.Path)));
    }

    [Fact]
    public void DuplicateFinderReadsSmallFilesAndCanHandleEmptyFiles()
    {
        Write("a.txt", [0, 1, 2]);
        Write("b.txt", [0, 3, 2]);
        Write("zero1.txt", []);
        Write("zero2.txt", []);
        var files = new StorageScanner().Scan(DataRoot).Root.Files;
        var group = Assert.Single(new DuplicateFinder().Find(files, DuplicateMode.Sampled).Groups);
        Assert.Equal(0, group.BytesPerFile);
        Assert.Equal(2, group.Files.Count);
    }

    [Fact]
    public async Task SnapshotRoundTripWorksWithSourceOfflineAndRefusesStaleFiles()
    {
        var filePath = Write("thư mục/tệp.mp4", [1, 3, 5]);
        var original = new StorageScanner().Scan(DataRoot);
        var json = Path.Combine(root, "snapshot.json");
        await SnapshotJson.SaveAsync(original, json);
        var moved = Path.Combine(root, "renamed");
        Directory.Move(DataRoot, moved);

        var loaded = await SnapshotJson.LoadAsync(json);
        Assert.Equal(original.CapturedAtUtc, loaded.CapturedAtUtc);
        Assert.Equal(DataRoot, loaded.Root.Path);
        Assert.Equal(3, loaded.Root.Bytes);
        var file = Assert.Single(Assert.Single(loaded.Root.Folders).Files);
        Assert.Equal(filePath, file.Path);
        Assert.ThrowsAny<IOException>(() => FileSafety.CheckCurrentFile(file));

        Directory.Move(moved, DataRoot);
        FileSafety.CheckCurrentFile(file);
        File.SetLastWriteTimeUtc(filePath, file.ModifiedUtc.AddMinutes(5));
        Assert.ThrowsAny<IOException>(() => FileSafety.CheckCurrentFile(file));
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("a/../escape.txt")]
    public async Task SnapshotRejectsEscapingPaths(string invalidPath)
    {
        Write("a.txt", [1]);
        var json = Path.Combine(root, "snapshot.json");
        await SnapshotJson.SaveAsync(new StorageScanner().Scan(DataRoot), json);
        var node = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(json))!;
        node["files"]![0]!["relativePath"] = invalidPath;
        await File.WriteAllTextAsync(json, node.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => SnapshotJson.LoadAsync(json));
    }

    [Fact]
    public async Task SnapshotRejectsAbsolutePathEvenInsideItsRoot()
    {
        var absolute = Write("a.txt", [1]);
        var json = Path.Combine(root, "snapshot.json");
        await SnapshotJson.SaveAsync(new StorageScanner().Scan(DataRoot), json);
        var node = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(json))!;
        node["files"]![0]!["relativePath"] = absolute;
        await File.WriteAllTextAsync(json, node.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => SnapshotJson.LoadAsync(json));
    }

    [Fact]
    public void AgeAndSizeFiltersUseInclusiveBoundsAndExplicitDateBasis()
    {
        var old = DateTime.UnixEpoch.AddDays(1);
        var latest = old.AddYears(30);
        var file = new ScannedFile(Path.Combine(root, "test.MP4"), 200, old, latest, old, FileAttributes.Normal);
        var filter = new ReviewFilter(200, 200, "test", [".mp4"], old, FileAgeBasis.Modified);
        Assert.True(filter.Includes(file));
        Assert.False((filter with { AgeBasis = FileAgeBasis.Both }).Includes(file));
        Assert.False((filter with { AgeBasis = FileAgeBasis.Accessed }).Includes(file));
        Assert.False((filter with { MaximumBytes = 199 }).Includes(file));
        Assert.False((filter with { Extensions = [".mov"] }).Includes(file));
    }

    [Fact]
    public void ScannerAndDuplicateFinderRespectCancellation()
    {
        var cancellation = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => new StorageScanner().Scan(DataRoot, cancellation));
        Assert.Throws<OperationCanceledException>(() => new DuplicateFinder().Find([], DuplicateMode.Verified, cancellation));
    }

    private string Write(string relative, byte[] bytes)
    {
        var path = Path.Combine(DataRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
