using System.Text.Json;

namespace ScanComputerStorage.Core;

public static class SnapshotJson
{
    private const int Version = 2;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private sealed record FolderData(string RelativePath, bool IsPartial, DateTime? ModifiedUtc);
    private sealed record FileData(string RelativePath, long Bytes, DateTime ModifiedUtc, DateTime AccessedUtc,
        DateTime CreatedUtc, FileAttributes Attributes);
    private sealed record SnapshotData(int SchemaVersion, string Root, DateTime CapturedAtUtc,
        FolderData[] Folders, FileData[] Files, StorageIssue[] Issues, int IssueCount);

    public static async Task SaveAsync(StorageSnapshot snapshot, string path, CancellationToken cancellationToken = default)
    {
        var folders = new List<FolderData>();
        var files = new List<FileData>();
        var rootPath = snapshot.Root.Path;
        foreach (var folder in snapshot.Root.DescendantsAndSelf())
        {
            cancellationToken.ThrowIfCancellationRequested();
            folders.Add(new FolderData(Path.GetRelativePath(rootPath, folder.Path), folder.IsPartial, folder.OwnModifiedUtc));
            foreach (var file in folder.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                files.Add(new FileData(Path.GetRelativePath(rootPath, file.Path), file.Bytes, file.ModifiedUtc,
                    file.AccessedUtc, file.CreatedUtc, file.Attributes));
            }
        }

        var data = new SnapshotData(Version, rootPath, snapshot.CapturedAtUtc,
            folders.ToArray(), files.ToArray(), snapshot.Issues.ToArray(), snapshot.IssueCount);
        var destination = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".storage-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 64 * 1024, FileOptions.Asynchronous))
            {
                created = true;
                await JsonSerializer.SerializeAsync(stream, data, Options, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }

    public static async Task<StorageSnapshot> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var data = await JsonSerializer.DeserializeAsync<SnapshotData>(stream, Options, cancellationToken)
            .ConfigureAwait(false);
        if (data is null || data.SchemaVersion is not (1 or Version))
            throw new InvalidDataException("Phiên bản bản quét JSON không được hỗ trợ.");
        if (string.IsNullOrWhiteSpace(data.Root) || !Path.IsPathFullyQualified(data.Root) ||
            data.Folders is not { Length: > 0 } || data.Files is null || data.Issues is null ||
            data.IssueCount < data.Issues.Length || data.Issues.Length > 500 ||
            data.CapturedAtUtc.Kind != DateTimeKind.Utc)
            throw new InvalidDataException("Bản quét JSON thiếu dữ liệu bắt buộc.");
        if (OperatingSystem.IsWindows() && (data.Root.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            data.Root.StartsWith(@"\\.\", StringComparison.Ordinal)))
            throw new InvalidDataException("Bản quét chứa đường dẫn thiết bị Windows.");

        var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(data.Root));
        if (!string.Equals(rootPath, data.Root, StringComparison.Ordinal) ||
            !ValidSegments(rootPath[Path.GetPathRoot(rootPath)!.Length..]))
            throw new InvalidDataException("Đường dẫn gốc của bản quét không hợp lệ.");

        var folders = new Dictionary<string, ScannedFolder>(StringComparer.Ordinal);
        var ordered = new List<ScannedFolder>(data.Folders.Length);
        foreach (var entry in data.Folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is null || entry.ModifiedUtc is { Kind: not DateTimeKind.Utc })
                throw new InvalidDataException("Bản quét có thư mục không hợp lệ.");
            var fullPath = entry.RelativePath == "." ? rootPath : Resolve(rootPath, entry.RelativePath);
            ScannedFolder? parent = null;
            if (fullPath != rootPath && !folders.TryGetValue(Path.GetDirectoryName(fullPath)!, out parent))
                throw new InvalidDataException("Bản quét thiếu thư mục cha.");
            var folder = new ScannedFolder(fullPath, parent, entry.ModifiedUtc) { IsPartial = entry.IsPartial };
            if (!folders.TryAdd(fullPath, folder))
                throw new InvalidDataException("Bản quét lặp đường dẫn thư mục.");
            parent?.Add(folder);
            ordered.Add(folder);
        }
        if (!folders.TryGetValue(rootPath, out var root))
            throw new InvalidDataException("Bản quét thiếu thư mục gốc.");

        var filePaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in data.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is null || entry.Bytes < 0 || (entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                entry.CreatedUtc.Kind != DateTimeKind.Utc || entry.ModifiedUtc.Kind != DateTimeKind.Utc ||
                entry.AccessedUtc.Kind != DateTimeKind.Utc)
                throw new InvalidDataException("Bản quét có thông tin tệp không hợp lệ.");
            var fullPath = Resolve(rootPath, entry.RelativePath);
            if (!filePaths.Add(fullPath) || folders.ContainsKey(fullPath) ||
                !folders.TryGetValue(Path.GetDirectoryName(fullPath)!, out var parent))
                throw new InvalidDataException("Bản quét có tệp trùng đường dẫn hoặc thiếu thư mục cha.");
            parent.Add(new ScannedFile(fullPath, entry.Bytes, entry.ModifiedUtc, entry.AccessedUtc,
                entry.CreatedUtc, entry.Attributes));
        }

        for (var index = ordered.Count - 1; index > 0; index--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folder = ordered[index];
            folder.Parent!.Include(folder);
        }
        if (data.Issues.Any(issue => issue is null || issue.Path is null || issue.Reason is null))
            throw new InvalidDataException("Bản quét có chi tiết lỗi không hợp lệ.");
        return new StorageSnapshot(root, data.Issues, data.IssueCount, data.CapturedAtUtc);
    }

    private static string Resolve(string root, string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath) || Path.IsPathRooted(relativePath) || !ValidSegments(relativePath))
            throw new InvalidDataException("Bản quét chứa đường dẫn tương đối không hợp lệ.");
        return Path.Combine(root, relativePath);
    }

    private static bool ValidSegments(string path)
    {
        if (path.Length == 0)
            return true;
        return path.Split(Path.DirectorySeparatorChar).All(segment => segment.Length > 0 &&
            segment != "." && segment != ".." && segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
            (!OperatingSystem.IsWindows() || (segment[^1] != '.' && segment[^1] != ' ' && !IsWindowsDevice(segment))));
    }

    private static bool IsWindowsDevice(string segment)
    {
        var name = segment.Split('.')[0].TrimEnd().ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) ||
             name.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(name[^1]));
    }
}
