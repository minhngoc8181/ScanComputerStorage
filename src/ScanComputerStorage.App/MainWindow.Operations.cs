using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

public partial class MainWindow
{
    private async Task RunOperation(string description, Func<CancellationToken, Task> work, bool refresh = false)
    {
        if (operation is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        var pendingReview = filterTimer.IsEnabled || reviewCancellation is not null;
        filterTimer.Stop();
        reviewCancellation?.Cancel();
        StatusText.Text = description;
        UpdateControls();
        try
        {
            await work(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            StatusText.Text = "Đã dừng thao tác.";
        }
        catch (Exception ex) when (FileSafety.IsFileError(ex) ||
            ex is ArgumentException or InvalidOperationException or InvalidDataException or NotSupportedException or System.Text.Json.JsonException or OverflowException)
        {
            StatusText.Text = $"Không hoàn tất. {ex.Message}";
            MessageBox.Show(this, ex.Message, "Không hoàn tất", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            operation = null;
            UpdateControls();
            if (refresh || pendingReview)
                QueueReview(immediate: true);
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Chọn ổ đĩa hoặc thư mục để quét" };
        if (Directory.Exists(PathBox.Text))
            dialog.InitialDirectory = PathBox.Text;
        if (dialog.ShowDialog(this) == true)
            PathBox.Text = dialog.FolderName;
    }

    private async void Scan_Click(object sender, RoutedEventArgs e) => await ScanPath(PathBox.Text);

    private async void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        await ScanPath(PathBox.Text);
    }

    private async void RescanFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = ReviewGrid.SelectedItems.Count == 1 && ReviewGrid.SelectedItem is ReviewRow row
            ? row.Folder?.Path ?? Path.GetDirectoryName(row.Path) : scope?.Path;
        if (path is not null)
            await ScanPath(path);
    }

    private Task ScanPath(string path)
    {
        var requested = path.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(requested) || !Path.IsPathFullyQualified(requested))
        {
            StatusText.Text = "Nhập đường dẫn đầy đủ của ổ đĩa hoặc thư mục, ví dụ D:\\.";
            return Task.CompletedTask;
        }
        return RunOperation("Đang quét thư mục…", async token =>
        {
            var progress = new Progress<ScanProgress>(value =>
            {
                if (!token.IsCancellationRequested && operation?.Token == token)
                    StatusText.Text = $"Đã đọc {value.Files:N0} tệp · {value.Folders:N0} thư mục · {value.Path}";
            });
            var result = await Task.Run(() => new StorageScanner().Scan(requested, token, progress), token);
            PathBox.Text = result.Root.Path;
            SetSnapshot(result, fromJson: false);
            StatusText.Text = $"Đã quét {result.Root.FileCount:N0} tệp" +
                (result.IssueCount > 0 ? $" · {result.IssueCount:N0} mục bỏ qua" : "");
        }, refresh: true);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (operation is null)
            return;
        operation.Cancel();
        CancelButton.IsEnabled = false;
        StatusText.Text = "Đang dừng…";
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Mở bản quét", Filter = "Bản quét JSON (*.json)|*.json" };
        if (dialog.ShowDialog(this) == true)
            await ImportSnapshot(dialog.FileName);
    }

    private Task ImportSnapshot(string path) => RunOperation("Đang mở bản quét JSON…", async token =>
    {
        var result = await Task.Run(() => SnapshotJson.LoadAsync(path, token), token);
        PathBox.Text = result.Root.Path;
        SetSnapshot(result, fromJson: true);
        StatusText.Text = $"Đã nhập bản quét ngày {ReviewText.Date(result.CapturedAtUtc)}. " +
            "Tệp được đối chiếu với ổ đĩa khi bạn yêu cầu chuyển vào Thùng rác.";
    }, refresh: true);

    private async void ExportJson_Click(object sender, RoutedEventArgs e)
    {
        if (snapshot is null)
            return;
        var dialog = new SaveFileDialog
        {
            Title = "Lưu bản quét", Filter = "Bản quét JSON (*.json)|*.json",
            FileName = $"storage-{DateTime.Now:yyyy-MM-dd-HHmm}.json"
        };
        if (dialog.ShowDialog(this) == true)
            await ExportSnapshot(dialog.FileName);
    }

    private void PreferredFolders_Click(object sender, RoutedEventArgs e)
    {
        ReloadPreferredFolders();
        var currentFolder = ReviewGrid.SelectedItems.Count == 1 && ReviewGrid.SelectedItem is ReviewRow { Folder: { } selected }
            ? selected.Path : scope?.Path;
        var dialog = new PreferredFoldersWindow(cleanupQueue.PreferredFolders, currentFolder,
            preferredSettings, preferredLoadError) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        preferredLoadError = null;
        var removed = ApplyPreferredFolders(dialog.SavedFolders);
        StatusText.Text = removed > 0
            ? $"Đã lưu ưu tiên và bỏ {removed:N0} tệp được giữ khỏi review."
            : $"Đã lưu {dialog.SavedFolders.Paths.Count:N0} thư mục ưu tiên.";
    }

    private bool ReloadPreferredFolders(bool showError = false)
    {
        try
        {
            var saved = preferredSettings.Load();
            preferredLoadError = null;
            var removed = ApplyPreferredFolders(saved);
            if (removed > 0)
                StatusText.Text = $"Đã bỏ {removed:N0} tệp thuộc thư mục ưu tiên khỏi review.";
            return true;
        }
        catch (Exception ex) when (FileSafety.IsFileError(ex) ||
            ex is ArgumentException or InvalidDataException or System.Text.Json.JsonException)
        {
            preferredLoadError = $"Không đọc được thư mục ưu tiên. {ex.Message}";
            StatusText.Text = preferredLoadError;
            UpdateControls();
            if (showError)
                MessageBox.Show(this, $"{preferredLoadError}\nMở Thư mục ưu tiên và lưu lại danh sách để tiếp tục.",
                    "Thư mục ưu tiên giữ", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private int ApplyPreferredFolders(PreferredFolders folders)
    {
        var removed = 0;
        if (!folders.Paths.SequenceEqual(cleanupQueue.PreferredFolders.Paths, StringComparer.OrdinalIgnoreCase))
        {
            removed = cleanupQueue.SetPreferredFolders(folders);
            foreach (var path in cleanupFailures.Keys.Where(folders.Contains).ToArray())
                cleanupFailures.Remove(path);
            if (snapshot is not null)
            {
                treeBounds = null;
                ReplaceTree(null);
                QueueReview(immediate: true);
            }
        }
        UpdateControls();
        return removed;
    }

    private Task ExportSnapshot(string path)
    {
        var result = snapshot!;
        return RunOperation("Đang lưu toàn bộ bản quét…", async token =>
        {
            await Task.Run(() => SnapshotJson.SaveAsync(result, path, token), token);
            StatusText.Text = $"Đã lưu bản quét JSON · {path}";
        });
    }

    private async void Csv_Click(object sender, RoutedEventArgs e)
    {
        var rows = ReviewGrid.Items.OfType<ReviewRow>().ToArray();
        var dialog = new SaveFileDialog { Title = "Xuất bảng hiện tại", Filter = "CSV (*.csv)|*.csv", FileName = "storage-review.csv" };
        if (dialog.ShowDialog(this) != true)
            return;
        await RunOperation("Đang ghi CSV…", async token =>
        {
            // Open the chosen destination only once every row has been written successfully.
            var temporary = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, $".storage-{Guid.NewGuid():N}.tmp");
            var created = false;
            try
            {
                await Task.Run(async () =>
                {
                    await using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    created = true;
                    await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
                    await writer.WriteLineAsync("Loại,Tên,Đường dẫn,Dung lượng byte,Số tệp,Sửa gần nhất UTC,Mở gần nhất UTC,Thiếu dữ liệu");
                    foreach (var row in rows)
                    {
                        token.ThrowIfCancellationRequested();
                        await writer.WriteLineAsync(string.Join(',',
                            row.File is null ? "Thư mục" : "Tệp", ReviewText.Csv(row.Name), ReviewText.Csv(row.Path),
                            row.Bytes.ToString(CultureInfo.InvariantCulture),
                            row.Folder?.FileCount.ToString(CultureInfo.InvariantCulture) ?? "",
                            row.ModifiedUtc?.ToString("O", CultureInfo.InvariantCulture) ?? "",
                            row.AccessedUtc?.ToString("O", CultureInfo.InvariantCulture) ?? "",
                            row.Folder?.IsPartial == true ? "Có" : ""));
                    }
                }, token);
                token.ThrowIfCancellationRequested();
                File.Move(temporary, dialog.FileName, overwrite: true);
                created = false;
                StatusText.Text = $"Đã xuất {rows.Length:N0} mục · {dialog.FileName}";
            }
            finally
            {
                if (created)
                    File.Delete(temporary);
            }
        });
    }

    private async void QuickDuplicates_Click(object sender, RoutedEventArgs e) => await FindDuplicates(DuplicateMode.Sampled);
    private async void VerifyDuplicates_Click(object sender, RoutedEventArgs e) => await FindDuplicates(DuplicateMode.Verified);

    private Task FindDuplicates(DuplicateMode mode)
    {
        if (scope is not { } folder)
            return Task.CompletedTask;
        var minimum = DuplicateMinimum.SelectedIndex switch
        {
            0 => 0, 2 => 100 * ReviewText.MiB, 3 => 1024 * ReviewText.MiB, _ => ReviewText.MiB
        };
        return RunOperation("Đang gom các tệp có cùng kích thước…", async token =>
        {
            var progress = new Progress<DuplicateProgress>(value =>
            {
                if (!token.IsCancellationRequested && operation?.Token == token)
                    StatusText.Text = $"{value.Stage} · {value.Checked:N0}/{value.Candidates:N0} tệp cùng kích thước";
            });
            duplicates = await Task.Run(() => new DuplicateFinder().Find(
                folder.DescendantsAndSelf().SelectMany(item =>
                {
                    token.ThrowIfCancellationRequested();
                    return item.Files;
                }).Where(file => file.Bytes >= minimum), mode, token, progress), token);
            DuplicateGroups.ItemsSource = duplicates.Groups.Select((group, index) => new GroupChoice(group, index + 1)).ToArray();
            DuplicateGroups.SelectedIndex = duplicates.Groups.Count > 0 ? 0 : -1;
            StatusText.Text = $"Có {duplicates.Groups.Count:N0} nhóm" +
                (mode == DuplicateMode.Verified ? " đã xác minh" : " khớp mẫu") +
                (duplicates.IssueCount > 0 ? $" · {duplicates.IssueCount:N0} lỗi đọc" : "");
            ShowDuplicateRows();
        });
    }

    private void InvalidateDuplicates()
    {
        duplicates = null;
        DuplicateGroups.ItemsSource = null;
    }

    private void DuplicateMinimum_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready)
            return;
        InvalidateDuplicates();
        ShowDuplicateRows();
    }

    private void DuplicateGroups_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ready && view == ReviewView.Duplicates)
            ShowDuplicateRows();
    }

    private void ShowDuplicateRows()
    {
        if (view != ReviewView.Duplicates)
            return;
        var selected = (DuplicateGroups.SelectedItem as GroupChoice)?.Group;
        DuplicateHint.Text = selected?.Mode switch
        {
            DuplicateMode.Verified => $"Đã khớp SHA-256 toàn tệp · {ReviewText.Size(selected.ExtraLogicalBytes)} bản sao tính theo dung lượng logic. Chừa lại một bản.",
            DuplicateMode.Sampled => "Khớp mẫu đầu, giữa và cuối. Dùng “Tìm và xác minh” để kiểm tra toàn bộ nội dung.",
            _ => "Tìm trong thư mục đang chọn và các thư mục con. Mẫu đọc tối đa 192 KiB mỗi tệp cùng kích thước."
        };
        var preferred = cleanupQueue.PreferredFolders;
        SetRows(selected?.Files.Select(file => new ReviewRow(null, file, preferred)).ToArray() ?? [],
            snapshot is null ? "Quét hoặc nhập bản quét để tìm tệp trùng."
            : duplicates is null ? "Chọn cách tìm tệp trùng." : "Không có nhóm tệp phù hợp.");
    }

    private async void DuplicateDetails_Click(object sender, RoutedEventArgs e)
    {
        if (duplicates is not { } result || !ReloadPreferredFolders(showError: true))
            return;
        var selected = (DuplicateGroups.SelectedItem as GroupChoice)?.Group;
        var dialog = new DuplicateReviewWindow(result, selected, cleanupQueue, RevealPath, ReplaceDuplicateGroup) { Owner = this };
        dialog.ShowDialog();
        UpdateControls();
        if (dialog.OpenReviewRequested)
            await ShowCleanupReview();
    }

    private void ReplaceDuplicateGroup(DuplicateGroup oldGroup, DuplicateResult verified)
    {
        if (duplicates is not { } current || !current.Groups.Contains(oldGroup))
            return;
        var groups = current.Groups.SelectMany(group => group == oldGroup ? verified.Groups : [group])
            .OrderByDescending(group => group.ExtraLogicalBytes).ToArray();
        duplicates = new DuplicateResult(groups, current.Issues.Concat(verified.Issues).Take(500).ToArray(),
            current.IssueCount + verified.IssueCount, current.SampledBytes + verified.SampledBytes,
            current.FullHashedBytes + verified.FullHashedBytes);
        DuplicateGroups.ItemsSource = groups.Select((group, index) => new GroupChoice(group, index + 1)).ToArray();
        DuplicateGroups.SelectedIndex = Array.IndexOf(groups, verified.Groups.FirstOrDefault() ?? groups.FirstOrDefault());
        ShowDuplicateRows();
    }

    private void QueueFiles_Click(object sender, RoutedEventArgs e)
    {
        var files = SelectedFiles().DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var queueable = files.Where(IsQueueable).ToArray();
        var keeper = view == ReviewView.Duplicates ? RetainedCopy(queueable) : null;
        if (updatingReview || snapshot is null || queueable.Length == 0 || files.Length != ReviewGrid.SelectedItems.Count ||
            (view == ReviewView.Duplicates && keeper is null))
            return;

        var count = queueable.Count(file => cleanupQueue.TryAdd(new CleanupCandidate(file, keeper,
            keeper is null ? "Đã chọn khi duyệt" : "Trùng SHA-256 toàn tệp")));
        StatusText.Text = $"Đã thêm {count:N0}/{files.Length:N0} tệp vào review." +
            (count < files.Length ? " Một số mục đã có trong danh sách, được giữ lại hoặc được bảo vệ." : "");
        UpdateControls();
    }

    private async void ReviewQueue_Click(object sender, RoutedEventArgs e) => await ShowCleanupReview();

    private async Task ShowCleanupReview()
    {
        if (!ReloadPreferredFolders(showError: true))
            return;
        var dialog = new CleanupReviewWindow(cleanupQueue, cleanupFailures, RevealPath) { Owner = this };
        var confirmed = dialog.ShowDialog() == true;
        UpdateControls();
        if (confirmed && ReloadPreferredFolders(showError: true))
            await RecycleReviewedFiles();
    }

    private Task RecycleReviewedFiles()
    {
        if (snapshot is not { } currentSnapshot || cleanupQueue.Items.Count == 0)
            return Task.CompletedTask;
        var candidates = cleanupQueue.Items.ToArray();
        var preferred = cleanupQueue.PreferredFolders;
        return RunOperation("Đang đối chiếu các tệp đã xác nhận với ổ đĩa…", async token =>
        {
            var (requests, rejected) = await Task.Run(() => CheckSelectedFiles(candidates, preferred, token), token);
            token.ThrowIfCancellationRequested();
            var owner = new WindowInteropHelper(this).Handle;
            var moved = new List<ScannedFile>();
            var attempted = 0;
            foreach (var (request, keeper) in requests)
            {
                if (token.IsCancellationRequested)
                    break;
                StatusText.Text = $"Đang xử lý {++attempted:N0}/{requests.Count:N0} · {request.File.Path}";
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (token.IsCancellationRequested)
                    break;
                try
                {
                    // Keep a readable copy stable until Windows finishes this file operation.
                    using var retained = keeper is null ? null : LockRetainedCopy(keeper, request);
                    if (keeper is not null && !await Task.Run(() => DuplicateFinder.HaveSameBytes(keeper, request.File, token), token))
                        throw new IOException("Nội dung hiện tại không còn khớp với bản giữ lại.");
                    token.ThrowIfCancellationRequested();
                    RecycleBin.Move(request, owner);
                    moved.Add(request.File);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (FileSafety.IsFileError(ex) || ex is COMException or ArgumentException or InvalidOperationException)
                {
                    rejected[request.File.Path] = ex.Message;
                }
            }
            if (moved.Count > 0)
            {
                var directoryWrites = await Task.Run(() => ReadChangedDirectories(moved));
                await reviewGate.WaitAsync();
                try
                {
                    currentSnapshot.RemoveFiles(moved, directoryWrites);
                    foreach (var file in moved)
                    {
                        cleanupQueue.Remove(file.Path);
                        cleanupFailures.Remove(file.Path);
                    }
                    editedSnapshot = true;
                    InvalidateDuplicates();
                    treeBounds = null;
                    ReplaceTree(null);
                    UpdateSummary();
                }
                finally
                {
                    reviewGate.Release();
                }
            }
            foreach (var (path, reason) in rejected)
                cleanupFailures[path] = reason;
            StatusText.Text = $"Đã chuyển {moved.Count:N0} tệp vào Thùng rác" +
                (rejected.Count > 0 ? $" · {rejected.Count:N0} mục bỏ qua" : "") +
                (token.IsCancellationRequested ? " · đã dừng" : "");
            if (rejected.Count > 0)
                ShowDetails("Các tệp đã bỏ qua", StatusText.Text, rejected.Select(item => $"{item.Key} · {item.Value}"));
        }, refresh: true);
    }

    private static Dictionary<string, DateTime> ReadChangedDirectories(IEnumerable<ScannedFile> files)
    {
        var timestamps = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var path in files.Select(file => Path.GetDirectoryName(file.Path)).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            try
            {
                FileSafety.CheckDirectoryPath(path);
                timestamps[path] = Directory.GetLastWriteTimeUtc(path);
            }
            catch (Exception ex) when (FileSafety.IsFileError(ex))
            {
            }
        }
        return timestamps;
    }

    private static (List<(RecycleRequest Request, ScannedFile? Keeper)> Requests, Dictionary<string, string> Rejected)
        CheckSelectedFiles(IEnumerable<CleanupCandidate> candidates, PreferredFolders preferred, CancellationToken token)
    {
        var requests = new List<(RecycleRequest, ScannedFile?)>();
        var rejected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                requests.Add((RecycleRequest.Prepare(candidate.File, preferred), candidate.RetainedCopy));
            }
            catch (Exception ex) when (FileSafety.IsFileError(ex) || ex is ArgumentException)
            {
                rejected[candidate.File.Path] = ex.Message;
            }
        }
        return (requests, rejected);
    }

    private static SafeFileHandle LockRetainedCopy(ScannedFile keeper, RecycleRequest request)
    {
        FileSafety.CheckCurrentFile(keeper);
        var handle = File.OpenHandle(keeper.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            FileSafety.CheckCurrentFile(keeper);
            var id = FileIdentity.Read(request.File.Path, out var links, checkProtectedPath: true);
            if (links > 1 || FileIdentity.Read(keeper.Path) == id)
                throw new IOException("Tệp là hard link. Chuyển một tên của nó không giải phóng một bản sao.");
            DuplicateFileSafety.CheckDataStreams(request.File.Path);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (ReviewGrid.SelectedItem is not ReviewRow row)
            return;
        Launch(() =>
        {
            if (row.File is { } file)
                FileSafety.CheckCurrentFile(file);
            else
                FileSafety.CheckDirectoryPath(row.Path);
            return new ProcessStartInfo(row.Path) { UseShellExecute = true };
        });
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (ReviewGrid.SelectedItem is not ReviewRow row)
            return;
        RevealPath(row.Path);
    }

    private void RevealPath(string path) =>
        Launch(() => new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });

    private void WindowsStorage_Click(object sender, RoutedEventArgs e) =>
        Launch(() => new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true });

    private void Launch(Func<ProcessStartInfo> configure)
    {
        try
        {
            using var process = Process.Start(configure());
        }
        catch (Exception ex) when (FileSafety.IsFileError(ex) || ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "Không thể mở", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Issues_Click(object sender, RoutedEventArgs e)
    {
        if (snapshot is null)
            return;
        var issues = snapshot.Issues.Select(issue => $"{issue.Path} · {issue.Reason}");
        var count = snapshot.IssueCount;
        if (view == ReviewView.Duplicates && duplicates is { } result)
        {
            issues = issues.Concat(result.Issues.Select(issue => $"{issue.Path} · {issue.Reason}"));
            count += result.IssueCount;
        }
        var entries = issues.ToArray();
        ShowDetails("Chi tiết các mục bỏ qua",
            $"Có {count:N0} mục bị bỏ qua hoặc lỗi đọc. Hiển thị {entries.Length:N0} mục.",
            entries);
    }

    private void ShowDetails(string title, string summary, IEnumerable<string> entries)
    {
        var dialog = new Window
        {
            Title = title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 760, Height = 435, MinWidth = 480, MinHeight = 300,
            ShowInTaskbar = false, FontFamily = FontFamily, FontSize = FontSize
        };
        var layout = new DockPanel { Margin = new Thickness(15) };
        var description = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(description, Dock.Top);
        layout.Children.Add(description);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(buttons);
        var dismiss = new Button
        {
            Content = "Đóng", IsCancel = true, IsDefault = true,
            Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0)
        };
        buttons.Children.Add(dismiss);
        var list = new ListBox { ItemsSource = entries.ToArray() };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        layout.Children.Add(list);
        dialog.Content = layout;
        dialog.Loaded += (_, _) => dismiss.Focus();
        dialog.ShowDialog();
    }
}
