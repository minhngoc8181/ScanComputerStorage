using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

public partial class DuplicateReviewWindow : Window
{
    private readonly List<DuplicateGroup> groups;
    private readonly CleanupQueue queue;
    private readonly PreferredFolders preferred;
    private readonly Action<string> reveal;
    private readonly Action<DuplicateGroup, DuplicateResult> updateGroups;
    private readonly Dictionary<DuplicateGroup, FileAssessment[]> assessed = [];
    private readonly Dictionary<DuplicateGroup, ScannedFile> chosenKeepers = [];
    private CancellationTokenSource? inspection;
    private CancellationTokenSource? verification;
    private DuplicateGroup? current;
    private FileAssessment[] assessments = [];
    private FileAssessment? keeper;
    private long sampledBytes;
    private long fullHashedBytes;
    private bool ready;
    internal bool OpenReviewRequested { get; private set; }

    internal DuplicateReviewWindow(DuplicateResult result, DuplicateGroup? selected, CleanupQueue queue,
        Action<string> reveal, Action<DuplicateGroup, DuplicateResult> updateGroups)
    {
        this.queue = queue;
        preferred = queue.PreferredFolders;
        this.reveal = reveal;
        this.updateGroups = updateGroups;
        groups = result.Groups.ToList();
        sampledBytes = result.SampledBytes;
        fullHashedBytes = result.FullHashedBytes;
        InitializeComponent();
        ready = true;
        UpdateScanSummary();
        ShowGroups(selected);
        UpdateActions();
    }

    private void ShowGroups(DuplicateGroup? selected)
    {
        Groups.ItemsSource = groups.Select((group, index) => new GroupChoice(group, index + 1)).ToArray();
        Groups.SelectedIndex = selected is not null ? groups.IndexOf(selected) : groups.Count > 0 ? 0 : -1;
    }

    private async void Groups_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready)
            return;
        inspection?.Cancel();
        current = (Groups.SelectedItem as GroupChoice)?.Group;
        assessments = [];
        keeper = null;
        FilesGrid.ItemsSource = null;
        Fingerprint.Text = current?.Fingerprint ?? "";
        ActionStatus.Text = "";
        if (current is null)
        {
            GroupSummary.Text = "Không còn nhóm tệp khớp.";
            UpdateActions();
            return;
        }
        var group = current;
        if (group.Mode == DuplicateMode.Sampled)
        {
            GroupSummary.Text = "Khớp mẫu. Hãy xác minh nhóm để nhận đề xuất.";
            FilesGrid.ItemsSource = group.Files.Select(file => new DuplicateDetailRow(file,
                preferred.Contains(file.Path) ? "Ưu tiên giữ" : "Khớp mẫu", "")).ToArray();
            UpdateActions();
            return;
        }
        if (assessed.TryGetValue(group, out var cached))
        {
            assessments = cached;
            ShowAssessments(group);
            return;
        }
        GroupSummary.Text = "Đã khớp SHA-256 toàn tệp. Đang kiểm tra đường dẫn và hard link…";
        UpdateActions();
        using var cancellation = new CancellationTokenSource();
        inspection = cancellation;
        try
        {
            var results = await Task.Run(() => Assess(group, preferred, cancellation.Token), cancellation.Token);
            if (!cancellation.IsCancellationRequested && current == group)
            {
                assessed[group] = results;
                assessments = results;
                ShowAssessments(group);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (inspection == cancellation)
                inspection = null;
        }
    }

    private static FileAssessment[] Assess(DuplicateGroup group, PreferredFolders preferred, CancellationToken token)
    {
        var results = new List<FileAssessment>(group.Files.Count);
        foreach (var file in group.Files)
        {
            token.ThrowIfCancellationRequested();
            var priority = preferred.Rank(file.Path);
            try
            {
                FileSafety.CheckCurrentFile(file);
                uint links;
                FileIdentity id;
                if (preferred.Paths.Count == 0)
                {
                    id = FileIdentity.Read(file.Path, out links);
                }
                else
                {
                    id = FileIdentity.ReadWithPath(file.Path, out links, out var resolved);
                    priority = Math.Min(priority, preferred.Rank(resolved));
                }
                if (priority != int.MaxValue)
                {
                    results.Add(new FileAssessment(file, id, priority, false, "Tệp thuộc thư mục ưu tiên giữ."));
                    continue;
                }
                if (links > 1)
                {
                    results.Add(new FileAssessment(file, id, priority, false, $"Hard link với {links:N0} đường dẫn. Giữ nguyên mục này."));
                    continue;
                }
                try
                {
                    FileSafety.CheckRecyclable(file);
                    FileIdentity.Read(file.Path, checkProtectedPath: true);
                    DuplicateFileSafety.CheckDataStreams(file.Path);
                    results.Add(new FileAssessment(file, id, priority, true, ""));
                }
                catch (Exception ex) when (FileSafety.IsFileError(ex) || ex is ArgumentException)
                {
                    results.Add(new FileAssessment(file, id, priority, false, ex.Message));
                }
            }
            catch (Exception ex) when (FileSafety.IsFileError(ex) || ex is ArgumentException)
            {
                results.Add(new FileAssessment(file, null, priority, false, ex.Message));
            }
        }
        return results.ToArray();
    }

    private void ShowAssessments(DuplicateGroup group)
    {
        var eligibleKeepers = assessments.Where(row => row.Identity is not null && !queue.Contains(row.File.Path)).ToArray();
        var preferred = chosenKeepers.GetValueOrDefault(group);
        keeper = eligibleKeepers.FirstOrDefault(row => row.File == preferred) ??
            eligibleKeepers.OrderBy(row => row.Priority).ThenBy(row => LooksLikeCopy(row.File)).ThenBy(row => row.File.CreatedUtc)
                .ThenBy(row => row.File.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault();

        var proposed = Suggestions().ToHashSet();
        var proposalBytes = proposed.Sum(row => row.File.Bytes);
        GroupSummary.Text = $"Đã khớp SHA-256 toàn tệp · {proposed.Count:N0} đề xuất · {ReviewText.Size(proposalBytes)} theo kích thước tệp";
        FileDetail.Text = keeper is null ? "Cần có một bản còn đọc được và nằm ngoài danh sách review." :
            $"Bản giữ lại: {keeper.File.Path}";
        FilesGrid.ItemsSource = assessments.Select(row => new DuplicateDetailRow(row.File,
            row == keeper ? (row.Priority != int.MaxValue ? "Giữ (ưu tiên)" : "Giữ lại") :
            row.Priority != int.MaxValue ? "Ưu tiên giữ" :
            queue.Contains(row.File.Path) ? "Đã vào review" : queue.IsRetained(row.File.Path) ? "Đang được giữ" :
            proposed.Contains(row) ? "Đề xuất dọn" : "Để nguyên", row == keeper
                ? "Bản tham chiếu được giữ. Có thể chọn một bản khác." : row.Reason)).ToArray();
        UpdateActions();
    }

    private static bool LooksLikeCopy(ScannedFile file)
    {
        var name = Path.GetFileNameWithoutExtension(file.Name);
        var suffix = name.LastIndexOf(" (", StringComparison.Ordinal);
        return name.EndsWith(" - Copy", StringComparison.OrdinalIgnoreCase) ||
            (suffix >= 0 && name.EndsWith(')') && uint.TryParse(name.AsSpan(suffix + 2, name.Length - suffix - 3), out _)) ||
            file.Path.Split(Path.DirectorySeparatorChar).Any(part =>
                part.Equals("Downloads", StringComparison.OrdinalIgnoreCase) || part.Equals("Temp", StringComparison.OrdinalIgnoreCase));
    }

    private IEnumerable<FileAssessment> Suggestions() => keeper is null ? [] :
        assessments.Where(row => row.CanQueue && row.Identity != keeper.Identity &&
            !queue.Contains(row.File.Path) && !queue.IsRetained(row.File.Path));

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        if (current is not { } group || FilesGrid.SelectedItem is not DuplicateDetailRow row ||
            queue.Contains(row.File.Path) || !assessments.Any(item => item.File == row.File && item.Identity is not null))
            return;
        chosenKeepers[group] = row.File;
        ShowAssessments(group);
    }

    private void QueueSuggestions_Click(object sender, RoutedEventArgs e)
    {
        if (current is not { Mode: DuplicateMode.Verified } group || keeper is not { } keep)
            return;
        var proposed = Suggestions().ToArray();
        var added = proposed.Count(row => queue.TryAdd(new CleanupCandidate(row.File, keep.File, "Trùng SHA-256 toàn tệp")));
        ShowAssessments(group);
        ActionStatus.Text = $"Đã thêm {added:N0}/{proposed.Length:N0} tệp vào review.";
    }

    private async void VerifyGroup_Click(object sender, RoutedEventArgs e)
    {
        if (current is not { Mode: DuplicateMode.Sampled } group || verification is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        verification = cancellation;
        UpdateActions();
        try
        {
            GroupSummary.Text = "Đang xác minh nội dung của nhóm…";
            var result = await Task.Run(() => new DuplicateFinder().Find(group.Files, DuplicateMode.Verified, cancellation.Token),
                cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            var position = groups.IndexOf(group);
            groups.RemoveAt(position);
            groups.InsertRange(position, result.Groups);
            sampledBytes += result.SampledBytes;
            fullHashedBytes += result.FullHashedBytes;
            UpdateScanSummary();
            updateGroups(group, result);
            ShowGroups(result.Groups.FirstOrDefault() ?? groups.FirstOrDefault());
            ActionStatus.Text = result.Groups.Count == 0 ? $"Không có nhóm trùng đã xác minh · {result.IssueCount:N0} lỗi đọc."
                : $"Đã xác minh {result.Groups.Count:N0} nhóm · {result.IssueCount:N0} lỗi đọc.";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            verification = null;
            UpdateActions();
        }
    }

    private void FilesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready)
            return;
        FileDetail.Text = FilesGrid.SelectedItem is DuplicateDetailRow row
            ? $"{row.File.Path}\nMở theo Windows: {ReviewText.Date(row.File.AccessedUtc)}  {row.Detail}".TrimEnd() :
            keeper is not null ? $"Bản giữ lại: {keeper.File.Path}" : "";
        UpdateActions();
    }

    private void UpdateActions()
    {
        var idle = verification is null;
        Groups.IsEnabled = idle;
        VerifyButton.IsEnabled = idle && current?.Mode == DuplicateMode.Sampled;
        var selected = FilesGrid.SelectedItems.Count == 1 ? FilesGrid.SelectedItem as DuplicateDetailRow : null;
        LocationButton.IsEnabled = idle && selected is not null;
        KeepButton.IsEnabled = idle && selected is not null && !queue.Contains(selected.File.Path) &&
            assessments.Any(row => row.File == selected.File && row.Identity is not null);
        QueueSuggestionsButton.IsEnabled = idle && Suggestions().Any();
        OpenQueueButton.IsEnabled = idle && queue.Items.Count > 0;
    }

    private void UpdateScanSummary() =>
        ScanSummary.Text = $"Đã đọc mẫu {ReviewText.Size(sampledBytes)} · Đọc thêm để xác minh {ReviewText.Size(fullHashedBytes)}";

    private void OpenQueue_Click(object sender, RoutedEventArgs e)
    {
        OpenReviewRequested = true;
        Close();
    }

    private void Location_Click(object sender, RoutedEventArgs e)
    {
        if (FilesGrid.SelectedItem is DuplicateDetailRow row)
            reveal(row.File.Path);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        inspection?.Cancel();
        verification?.Cancel();
    }

    private sealed record FileAssessment(ScannedFile File, FileIdentity? Identity, int Priority, bool CanQueue, string Reason);

    private sealed record DuplicateDetailRow(ScannedFile File, string Action, string Detail)
    {
        public string Size => ReviewText.Size(File.Bytes);
        public string Modified => ReviewText.Date(File.ModifiedUtc);
        public string Created => ReviewText.Date(File.CreatedUtc);
    }
}
