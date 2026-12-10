namespace ScanComputerStorage.Core;

public static class FileSafety
{
    // FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS.
    public const FileAttributes UnavailableContent = FileAttributes.Offline | (FileAttributes)0x440000;

    private static readonly HashSet<string> ProtectedRootNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData",
        "$Recycle.Bin", "System Volume Information", "Recovery", "Documents and Settings",
        "$WINDOWS.~BT", "$WINDOWS.~WS", "PerfLogs"
    };

    private static readonly string[] ProtectedLocations =
        new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData }
        .Select(Environment.GetFolderPath)
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .ToArray();

    public static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    public static void CheckDirectoryPath(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
        {
            var attributes = File.GetAttributes(directory.FullName);
            if ((attributes & FileAttributes.Directory) == 0)
                throw new IOException("Đường dẫn không phải là thư mục.");
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Bỏ qua liên kết hoặc điểm gắn: {directory.FullName}");
        }
    }

    public static void CheckCurrentFile(ScannedFile snapshot)
    {
        CheckDirectoryPath(Path.GetDirectoryName(snapshot.Path)!);
        var current = new FileInfo(snapshot.Path);
        var attributes = current.Attributes;
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | UnavailableContent)) != 0)
            throw new IOException("Tệp không còn khả dụng tại chỗ hoặc đã trở thành liên kết.");
        if (current.Length != snapshot.Bytes || current.LastWriteTimeUtc != snapshot.ModifiedUtc ||
            current.CreationTimeUtc != snapshot.CreatedUtc)
            throw new IOException("Tệp đã thay đổi. Hãy quét lại trước khi tiếp tục.");
    }

    public static bool IsProtected(ScannedFile file) =>
        (file.Attributes & (FileAttributes.System | FileAttributes.ReparsePoint | UnavailableContent)) != 0 ||
        IsProtectedPath(file.Path);

    private static bool IsProtectedPath(string path)
    {
        if (ProtectedLocations.Any(location =>
            Path.GetRelativePath(location, path) is var relative &&
            relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
            !Path.IsPathRooted(relative)))
            return true;

        for (var directory = Directory.GetParent(path); directory is not null; directory = directory.Parent)
        {
            if (directory.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase))
                return true;
            if (directory.Parent is { Parent: null } && ProtectedRootNames.Contains(directory.Name))
                return true;
        }
        return false;
    }

    public static void CheckRecyclable(ScannedFile file)
    {
        if (IsProtected(file))
            throw new IOException("Tệp thuộc vị trí được bảo vệ hoặc không có nội dung tại máy.");
        CheckCurrentFile(file);
        if ((File.GetAttributes(file.Path) & FileAttributes.System) != 0)
            throw new IOException("Tệp hiện được Windows đánh dấu là tệp hệ thống.");
        if (new DriveInfo(Path.GetPathRoot(file.Path)!).DriveType != DriveType.Fixed)
            throw new IOException("Chỉ chuyển tệp vào Thùng rác trên ổ đĩa cố định cục bộ.");
    }
}
