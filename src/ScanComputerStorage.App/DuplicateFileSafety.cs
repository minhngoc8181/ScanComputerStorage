using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace ScanComputerStorage.App;

internal static class DuplicateFileSafety
{
    private const int EndOfStreams = 38;
    private const int UnsupportedFileSystem = 87;

    internal static void CheckDataStreams(string path)
    {
        // Windows returns the unnamed data stream first for a regular file.
        var extendedPath = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : @"\\?\" + path;
        var search = FindFirstStreamW(extendedPath, 0, out _, 0);
        if (search == -1)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != UnsupportedFileSystem)
                throw new IOException(new Win32Exception(error).Message);
            return;
        }
        try
        {
            if (FindNextStreamW(search, out _))
                throw new IOException("Tệp có luồng dữ liệu phụ. Hãy kiểm tra thủ công.");
            var error = Marshal.GetLastWin32Error();
            if (error != EndOfStreams)
                throw new IOException(new Win32Exception(error).Message);
        }
        finally
        {
            FindClose(search);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint FindFirstStreamW(string fileName, int standardInfo, out StreamData data, uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStreamW(nint search, out StreamData data);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(nint search);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StreamData
    {
        public long Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)]
        public string Name;
    }
}
