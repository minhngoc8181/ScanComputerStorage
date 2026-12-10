using System.Diagnostics;

namespace ScanComputerStorage.Core;

public sealed class StorageScanner
{
    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false
    };

    public StorageSnapshot Scan(
        string path, CancellationToken cancellationToken = default, IProgress<ScanProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        FileSafety.CheckDirectoryPath(rootPath);

        var root = new ScannedFolder(rootPath, modifiedUtc: Directory.GetLastWriteTimeUtc(rootPath));
        var folders = new List<ScannedFolder> { root };
        var pending = new Stack<ScannedFolder>();
        pending.Push(root);
        var issues = new List<StorageIssue>();
        var issueCount = 0;
        long fileCount = 0;
        var reportTimer = Stopwatch.StartNew();

        while (pending.TryPop(out var folder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if ((File.GetAttributes(folder.Path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Thư mục đã trở thành liên kết hoặc điểm gắn.");

                foreach (var entry in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos("*", Options))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var attributes = entry.Attributes;
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            ReportIssue(folder, entry.FullName, "Liên kết, điểm gắn hoặc tệp đám mây dạng placeholder.");
                            continue;
                        }

                        if (entry is DirectoryInfo)
                        {
                            var child = new ScannedFolder(entry.FullName, folder, entry.LastWriteTimeUtc);
                            folder.Add(child);
                            folders.Add(child);
                            pending.Push(child);
                        }
                        else if (entry is FileInfo file)
                        {
                            folder.Add(new ScannedFile(file.FullName, file.Length, file.LastWriteTimeUtc,
                                file.LastAccessTimeUtc, file.CreationTimeUtc, attributes));
                            fileCount++;
                        }
                    }
                    catch (Exception ex) when (FileSafety.IsFileError(ex))
                    {
                        ReportIssue(folder, entry.FullName, ex.Message);
                    }

                    ReportProgress(folder.Path);
                }
            }
            catch (Exception ex) when (FileSafety.IsFileError(ex))
            {
                if (folder == root && folders.Count == 1 && fileCount == 0)
                    throw;
                ReportIssue(folder, folder.Path, ex.Message);
            }
            ReportProgress(folder.Path);
        }

        for (var index = folders.Count - 1; index > 0; index--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var child = folders[index];
            child.Parent!.Include(child);
        }
        return new StorageSnapshot(root, issues, issueCount);

        void ReportIssue(ScannedFolder folder, string itemPath, string reason)
        {
            folder.IsPartial = true;
            issueCount++;
            if (issues.Count < 500)
                issues.Add(new StorageIssue(itemPath, reason));
        }

        void ReportProgress(string itemPath)
        {
            if (progress is not null && reportTimer.ElapsedMilliseconds >= 150)
            {
                progress.Report(new ScanProgress(itemPath, fileCount, folders.Count));
                reportTimer.Restart();
            }
        }
    }
}
