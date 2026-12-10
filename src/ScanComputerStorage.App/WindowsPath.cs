using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

internal static class WindowsPath
{
    internal static string ResolveDirectory(string path)
    {
        var fullPath = PreferredFolders.Normalize(path);
        FileSafety.CheckDirectoryPath(fullPath);
        var extendedPath = fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullPath[2..] : @"\\?\" + fullPath;
        const uint openExisting = 3;
        const uint backupSemantics = 0x02000000;
        using var handle = CreateFileW(extendedPath, 0, FileShare.ReadWrite | FileShare.Delete, 0, openExisting, backupSemantics, 0);
        if (handle.IsInvalid)
            throw new IOException(new Win32Exception().Message);
        return Resolve(handle);
    }

    internal static string Resolve(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(512);
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (length >= buffer.Capacity)
        {
            buffer.EnsureCapacity(checked((int)length + 1));
            length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (length == 0 || length >= buffer.Capacity)
            throw new IOException("Không thể xác định đường dẫn thực của mục này.");
        return PreferredFolders.Normalize(buffer.ToString());
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint length, uint flags);
}
