using System.ComponentModel;
using System.Globalization;
using System.IO;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

internal sealed class FolderNode(ScannedFolder folder, HashSet<ScannedFolder>? visible) : INotifyPropertyChanged
{
    private IReadOnlyList<FolderNode>? children;
    private bool isSelected;
    private bool isExpanded;
    public ScannedFolder Folder { get; } = folder;
    public string SizeLabel => ReviewText.Size(Folder.Bytes) + (Folder.IsPartial ? " *" : "");
    public IReadOnlyList<FolderNode> Children => children ??= Folder.Folders
        .Where(item => visible is null || visible.Contains(item))
        .OrderByDescending(item => item.Bytes)
        .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
        .Select(item => new FolderNode(item, visible)).ToArray();

    public bool IsSelected
    {
        get => isSelected;
        set => Set(ref isSelected, value, nameof(IsSelected));
    }

    public bool IsExpanded
    {
        get => isExpanded;
        set => Set(ref isExpanded, value, nameof(IsExpanded));
    }

    private void Set(ref bool field, bool value, string name)
    {
        if (field == value)
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

internal sealed record ReviewRow(ScannedFolder? Folder, ScannedFile? File)
{
    public string Name => Folder?.Name ?? File!.Name;
    public string Path => Folder?.Path ?? File!.Path;
    public long Bytes => Folder?.Bytes ?? File!.Bytes;
    public string SizeLabel => ReviewText.Size(Bytes) + (Folder?.IsPartial == true ? " *" : "");
    public DateTime? ModifiedUtc => File?.ModifiedUtc;
    public DateTime? AccessedUtc => File?.AccessedUtc;
    public string ModifiedLabel => ReviewText.Date(ModifiedUtc);
    public string AccessedLabel => ReviewText.Date(AccessedUtc);
    public string Detail => Folder is { } folder
        ? $"{folder.FileCount:N0} tệp{(folder.IsPartial ? " · thiếu dữ liệu" : "")}"
        : FileSafety.IsProtected(File!) ? "Được bảo vệ" : File!.Extension;
}

internal sealed record GroupChoice(DuplicateGroup Group, int Number)
{
    public string Label => $"{Number}. {Group.Files.Count} tệp × {ReviewText.Size(Group.BytesPerFile)}";
}

internal enum ReviewView { Explorer, LargeFiles, LargeFolders, Duplicates }

internal static class ReviewText
{
    internal const long MiB = 1024 * 1024;

    public static string Size(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes:N0} B" : $"{size:0.##} {units[unit]}";
    }

    public static string Date(DateTime? utc) => utc is { Year: > 1601 } time
        ? time.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) : "—";

    public static bool TryBytes(string value, long defaultValue, out long bytes)
    {
        bytes = defaultValue;
        if (string.IsNullOrWhiteSpace(value))
            return true;
        if (!decimal.TryParse(value.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var mib) || mib < 0 || mib > (decimal)long.MaxValue / MiB)
            return false;
        bytes = (long)decimal.Round(mib * MiB, 0, MidpointRounding.AwayFromZero);
        return true;
    }

    public static string Csv(string value)
    {
        // Plain text only when opened in a spreadsheet.
        if (value.TrimStart() is [('=' or '+' or '-' or '@'), ..] || value.StartsWith('\t') || value.StartsWith('\r'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
