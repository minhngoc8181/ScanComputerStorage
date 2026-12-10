using System.IO;
using System.Text.Json;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

internal sealed class PreferredFolderSettings(string path)
{
    public static string LocalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScanComputerStorage", "preferred-folders.json");

    public PreferredFolders Load()
    {
        try
        {
            var paths = JsonSerializer.Deserialize<string[]>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Danh sách thư mục ưu tiên không hợp lệ.");
            return new PreferredFolders(paths);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return PreferredFolders.Empty;
        }
    }

    public void Save(PreferredFolders folders)
    {
        var location = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(location);
        var temporary = Path.Combine(location, $"preferred-folders-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, folders.Paths);
            }
            File.Move(temporary, path, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }
}
