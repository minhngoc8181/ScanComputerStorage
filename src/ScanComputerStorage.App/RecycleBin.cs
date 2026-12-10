using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

internal readonly record struct FileIdentity(uint Volume, uint High, uint Low)
{
    public static FileIdentity Read(string path, bool checkProtectedPath = false, PreferredFolders? preferred = null)
        => Read(path, out _, checkProtectedPath, preferred);

    public static FileIdentity Read(string path, out uint linkCount, bool checkProtectedPath = false, PreferredFolders? preferred = null)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (checkProtectedPath)
        {
            var resolved = WindowsPath.Resolve(handle);
            if (resolved.StartsWith(@"\\", StringComparison.Ordinal))
                throw new IOException("Windows xác định tệp nằm trên ổ mạng.");
            if (FileSafety.IsProtectedPath(resolved))
                throw new IOException("Đường dẫn thực của tệp thuộc vị trí được bảo vệ.");
            if (preferred?.Contains(resolved) == true)
                throw new IOException("Tệp thuộc thư mục ưu tiên giữ.");
        }
        return ReadHandle(handle, out linkCount);
    }

    public static FileIdentity ReadWithPath(string path, out uint linkCount, out string resolvedPath)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        resolvedPath = WindowsPath.Resolve(handle);
        return ReadHandle(handle, out linkCount);
    }

    private static FileIdentity ReadHandle(SafeFileHandle handle, out uint linkCount)
    {
        if (!GetFileInformationByHandle(handle, out var info))
            throw new IOException(new Win32Exception().Message);
        linkCount = info.NumberOfLinks;
        return new FileIdentity(info.VolumeSerialNumber, info.FileIndexHigh, info.FileIndexLow);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleInformation information);

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, AccessTime, WriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }
}

internal sealed record RecycleRequest(ScannedFile File, FileIdentity Identity, PreferredFolders Preferred)
{
    public static RecycleRequest Prepare(ScannedFile file, PreferredFolders preferred)
    {
        if (preferred.Contains(file.Path))
            throw new IOException("Tệp thuộc thư mục ưu tiên giữ.");
        FileSafety.CheckRecyclable(file);
        return new RecycleRequest(file, FileIdentity.Read(file.Path, checkProtectedPath: true, preferred: preferred), preferred);
    }

    public void Revalidate()
    {
        FileSafety.CheckRecyclable(File);
        if (FileIdentity.Read(File.Path, checkProtectedPath: true, preferred: Preferred) != Identity)
            throw new IOException("Đường dẫn hiện trỏ đến một tệp khác. Hãy quét lại.");
    }
}

public static class RecycleBin
{
    private const uint Silent = 0x0004;
    private const uint NoErrorUi = 0x0400;
    private const uint NoConnectedElements = 0x2000;
    private const uint WantNukeWarning = 0x4000;
    private const uint RecycleOnDelete = 0x00080000;
    private const uint AddUndoRecord = 0x20000000;
    private const uint RecycleIfPossible = 0x80;
    private const int Cancelled = unchecked((int)0x800704C7);
    private static readonly Guid FileOperationClass = new("3AD05575-8857-4850-9277-11B85BDB8E09");
    private static readonly Guid ShellItemInterface = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    internal static void Move(RecycleRequest request, nint owner)
    {
        request.Revalidate();
        var operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOperationClass, true)!)!;
        nint shellItem = 0;
        nint progressSink = 0;
        try
        {
            var iid = ShellItemInterface;
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(request.File.Path, 0, ref iid, out shellItem));
            operation.SetOwnerWindow(owner);
            operation.SetOperationFlags(Silent | NoErrorUi | NoConnectedElements | WantNukeWarning | RecycleOnDelete | AddUndoRecord);
            var observer = new RecycleObserver(request);
            progressSink = Marshal.GetComInterfaceForObject(observer, typeof(IFileOperationProgressSink));
            operation.DeleteItem(shellItem, progressSink);
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);
            if (aborted || !observer.Recycled)
                throw new IOException(observer.Error ?? "Windows không xác nhận đã chuyển tệp vào Thùng rác.");
        }
        finally
        {
            Marshal.ReleaseComObject(operation);
            if (progressSink != 0)
                Marshal.Release(progressSink);
            if (shellItem != 0)
                Marshal.Release(shellItem);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, ref Guid iid, out nint item);

    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IFileOperationProgressSink sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(nint progressDialog);
        void SetProperties(nint properties);
        void SetOwnerWindow(nint owner);
        void ApplyPropertiesToItem(nint item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(nint item, nint name, nint sink);
        void RenameItems(nint items, nint name);
        void MoveItem(nint item, nint destination, nint name, nint sink);
        void MoveItems(nint items, nint destination);
        void CopyItem(nint item, nint destination, nint name, nint sink);
        void CopyItems(nint items, nint destination);
        void DeleteItem(nint shellItem, nint sink);
        void DeleteItems(nint items);
        void NewItem(nint destination, uint attributes, nint name, nint template, nint sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComVisible(true), Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, nint item, nint name);
        [PreserveSig] int PostRenameItem(uint flags, nint item, nint name, int result, nint created);
        [PreserveSig] int PreMoveItem(uint flags, nint item, nint destination, nint name);
        [PreserveSig] int PostMoveItem(uint flags, nint item, nint destination, nint name, int result, nint created);
        [PreserveSig] int PreCopyItem(uint flags, nint item, nint destination, nint name);
        [PreserveSig] int PostCopyItem(uint flags, nint item, nint destination, nint name, int result, nint created);
        [PreserveSig] int PreDeleteItem(uint flags, nint item);
        [PreserveSig] int PostDeleteItem(uint flags, nint item, int result, nint created);
        [PreserveSig] int PreNewItem(uint flags, nint destination, nint name);
        [PreserveSig] int PostNewItem(uint flags, nint destination, nint name, nint template, uint attributes, int result, nint created);
        [PreserveSig] int UpdateProgress(uint total, uint progress);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class RecycleObserver(RecycleRequest request) : IFileOperationProgressSink
    {
        public bool Recycled { get; private set; }
        public string? Error { get; private set; }

        public int PreDeleteItem(uint flags, nint item)
        {
            if ((flags & RecycleIfPossible) == 0)
            {
                Error = "Windows không thể tái chế tệp này.";
                return Cancelled;
            }
            try
            {
                request.Revalidate();
                return 0;
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                return Cancelled;
            }
        }

        public int PostDeleteItem(uint flags, nint item, int result, nint created)
        {
            Recycled = result >= 0 && created != 0;
            if (result < 0)
                Error = Marshal.GetExceptionForHR(result)?.Message;
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, nint item, nint name) => Cancelled;
        public int PostRenameItem(uint flags, nint item, nint name, int result, nint created) => 0;
        public int PreMoveItem(uint flags, nint item, nint destination, nint name) => Cancelled;
        public int PostMoveItem(uint flags, nint item, nint destination, nint name, int result, nint created) => 0;
        public int PreCopyItem(uint flags, nint item, nint destination, nint name) => Cancelled;
        public int PostCopyItem(uint flags, nint item, nint destination, nint name, int result, nint created) => 0;
        public int PreNewItem(uint flags, nint destination, nint name) => Cancelled;
        public int PostNewItem(uint flags, nint destination, nint name, nint template, uint attributes, int result, nint created) => 0;
        public int UpdateProgress(uint total, uint progress) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }
}
