using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer filterTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly SemaphoreSlim reviewGate = new(1);
    private readonly Dictionary<ReviewView, FilterFields> filters = [];
    private readonly CleanupQueue cleanupQueue = new();
    private readonly PreferredFolderSettings preferredSettings;
    private readonly Dictionary<string, string> cleanupFailures = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? operation;
    private CancellationTokenSource? reviewCancellation;
    private StorageSnapshot? snapshot;
    private ScannedFolder? scope;
    private FolderNode? rootNode;
    private DuplicateResult? duplicates;
    private ReviewView view;
    private bool ready;
    private bool settingControls;
    private bool replacingTree;
    private bool updatingReview;
    private bool imported;
    private bool editedSnapshot;
    private string? preferredLoadError;
    private (bool Enabled, long Min, long Max)? treeBounds;

    public MainWindow() : this(PreferredFolderSettings.LocalPath)
    {
    }

    internal MainWindow(string settingsPath)
    {
        preferredSettings = new PreferredFolderSettings(settingsPath);
        InitializeComponent();
        PathBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        filterTimer.Tick += FilterTimer_Tick;
        filters[ReviewView.LargeFiles] = new FilterFields("", "100", "", "", "180", 2, true);
        ready = true;
        ReloadPreferredFolders();
        UpdateControls();
    }

    private void SetSnapshot(StorageSnapshot result, bool fromJson)
    {
        reviewCancellation?.Cancel();
        snapshot = result;
        scope = result.Root;
        imported = fromJson;
        editedSnapshot = false;
        InvalidateDuplicates();
        treeBounds = null;
        ReplaceTree(null);
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (snapshot is null)
            return;
        var root = snapshot.Root;
        TotalSize.Text = ReviewText.Size(root.Bytes) + (root.IsPartial ? " *" : "");
        TotalFiles.Text = root.FileCount.ToString("N0");
        TotalFolders.Text = root.FolderCount.ToString("N0");
        var origin = imported ? "Nhập JSON" : "Quét trực tiếp";
        var updated = editedSnapshot ? " · đã cập nhật các tệp vừa chuyển" : "";
        TotalSize.ToolTip = $"{origin} · {ReviewText.Date(snapshot.CapturedAtUtc)}{updated}\n" +
            $"Dung lượng logic: {root.Bytes:N0} byte" +
            (root.IsPartial ? "\n* Kết quả thiếu dữ liệu do có mục bị bỏ qua." : "");
    }

    private void View_Checked(object sender, RoutedEventArgs e)
    {
        if (!ready || settingControls)
            return;
        if (view != ReviewView.Duplicates)
            filters[view] = ReadFields();
        view = sender == DuplicatesView ? ReviewView.Duplicates : sender == LargeFoldersView ? ReviewView.LargeFolders
            : sender == LargeFilesView ? ReviewView.LargeFiles : ReviewView.Explorer;
        settingControls = true;
        var duplicateView = view == ReviewView.Duplicates;
        var folderView = view == ReviewView.LargeFolders;
        FileFilters.Visibility = duplicateView ? Visibility.Collapsed : Visibility.Visible;
        DuplicateControls.Visibility = duplicateView ? Visibility.Visible : Visibility.Collapsed;
        RecursiveBox.Visibility = view == ReviewView.Explorer ? Visibility.Visible : Visibility.Collapsed;
        ExtensionFilter.Visibility = AgeFilter.Visibility = DateFilter.Visibility = folderView
            ? Visibility.Hidden : Visibility.Visible;
        AccessedColumn.Visibility = folderView ? Visibility.Collapsed : Visibility.Visible;
        if (!duplicateView)
            ApplyFields(filters.GetValueOrDefault(view, FilterFields.Empty));
        settingControls = false;
        SetRows([], "Đang cập nhật…");
        UpdateControls();
        QueueReview(immediate: true);
    }

    private sealed record FilterFields(string Search, string Min, string Max, string Extensions, string Days, int Basis, bool Recursive)
    {
        public static FilterFields Empty { get; } = new("", "", "", "", "", 0, false);
    }

    private FilterFields ReadFields() => new(SearchBox.Text, MinimumBox.Text, MaximumBox.Text, ExtensionBox.Text,
        AgeBox.Text, AgeBasisBox.SelectedIndex, RecursiveBox.IsChecked == true);

    private void ApplyFields(FilterFields value)
    {
        SearchBox.Text = value.Search;
        MinimumBox.Text = value.Min;
        MaximumBox.Text = value.Max;
        ExtensionBox.Text = value.Extensions;
        AgeBox.Text = value.Days;
        AgeBasisBox.SelectedIndex = value.Basis;
        RecursiveBox.IsChecked = value.Recursive;
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        settingControls = true;
        ApplyFields(FilterFields.Empty with { Recursive = RecursiveBox.IsChecked == true });
        settingControls = false;
        QueueReview(immediate: true);
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => QueueReview();
    private void TreeFilter_Click(object sender, RoutedEventArgs e) => QueueReview(immediate: true);

    private void QueueReview(bool immediate = false)
    {
        if (!ready || settingControls || operation is not null)
            return;
        filterTimer.Stop();
        reviewCancellation?.Cancel();
        if (view == ReviewView.Duplicates)
        {
            ShowDuplicateRows();
            return;
        }
        updatingReview = snapshot is not null;
        UpdateControls();
        if (immediate)
            RefreshReview();
        else
            filterTimer.Start();
    }

    private void FilterTimer_Tick(object? sender, EventArgs e)
    {
        filterTimer.Stop();
        RefreshReview();
    }

    private async void RefreshReview()
    {
        if (view == ReviewView.Duplicates || operation is not null)
            return;
        if (snapshot is null || scope is null)
        {
            SetRows([], "Chọn ổ đĩa hoặc thư mục, sau đó bấm Quét hoặc Nhập JSON.");
            return;
        }

        var fields = ReadFields();
        if (!ReviewText.TryBytes(fields.Min, 0, out var minimum) ||
            !ReviewText.TryBytes(fields.Max, long.MaxValue, out var maximum) || minimum > maximum)
        {
            FilterHint.Text = "Nhập khoảng dung lượng hợp lệ theo MiB.";
            SetRows([], "Bộ lọc dung lượng chưa hợp lệ.");
            return;
        }
        int days = 0;
        if (view != ReviewView.LargeFolders && !string.IsNullOrWhiteSpace(fields.Days) &&
            (!int.TryParse(fields.Days, out days) || days < 1 || days > 36500))
        {
            FilterHint.Text = "Nhập số ngày từ 1 đến 36.500.";
            SetRows([], "Bộ lọc ngày chưa hợp lệ.");
            return;
        }

        FilterHint.Text = view switch
        {
            ReviewView.LargeFolders => "Thư mục cha đã gồm dung lượng các thư mục con.",
            ReviewView.LargeFiles => "Ngày mở phụ thuộc thiết lập Windows.",
            _ => days > 0 && fields.Basis > 0 ? "Ngày mở phụ thuộc thiết lập Windows." : ""
        };
        var extensions = fields.Extensions.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(extension => extension[0] == '.' ? extension : "." + extension).ToArray();
        var filter = new ReviewFilter(minimum, maximum, fields.Search.Trim(), extensions,
            days > 0 ? DateTime.UtcNow.AddDays(-days) : null, (FileAgeBasis)fields.Basis);
        var target = scope;
        var root = snapshot.Root;
        var activeView = view;
        var preferred = cleanupQueue.PreferredFolders;
        var bounds = TreeFilterBox.IsChecked == true ? (true, minimum, maximum) : (false, 0L, long.MaxValue);
        var rebuild = treeBounds != bounds;
        var cancellation = new CancellationTokenSource();
        reviewCancellation = cancellation;
        try
        {
            var prepared = await Task.Run(async () =>
            {
                await reviewGate.WaitAsync(cancellation.Token);
                try
                {
                    var visible = rebuild && bounds.Item1
                        ? FilterTree(root, target, filter, cancellation.Token)
                        : null;
                    var rows = BuildRows(target, activeView, filter, fields.Recursive, preferred, cancellation.Token);
                    return (visible, rows);
                }
                finally
                {
                    reviewGate.Release();
                }
            }, cancellation.Token);
            if (cancellation.IsCancellationRequested || reviewCancellation != cancellation || operation is not null)
                return;
            if (rebuild)
            {
                treeBounds = bounds;
                ReplaceTree(prepared.visible);
            }
            SetRows(prepared.rows, "Không có mục phù hợp với bộ lọc.");
        }
        catch (OperationCanceledException)
        {
            // A newer filter or snapshot is already in flight.
        }
        finally
        {
            if (reviewCancellation == cancellation)
                reviewCancellation = null;
            cancellation.Dispose();
        }
    }

    private static HashSet<ScannedFolder> FilterTree(ScannedFolder root, ScannedFolder active, ReviewFilter filter, CancellationToken token)
    {
        var included = new HashSet<ScannedFolder> { root };
        IncludeBranch(active);
        foreach (var folder in root.DescendantsAndSelf())
        {
            token.ThrowIfCancellationRequested();
            if (filter.MatchesSize(folder.Bytes))
                IncludeBranch(folder);
        }
        return included;

        void IncludeBranch(ScannedFolder folder)
        {
            for (ScannedFolder? ancestor = folder; ancestor is not null && included.Add(ancestor); ancestor = ancestor.Parent)
            {
            }
        }
    }

    private static ReviewRow[] BuildRows(ScannedFolder folder, ReviewView activeView, ReviewFilter filter,
        bool recursive, PreferredFolders preferred, CancellationToken token)
    {
        var rows = new List<ReviewRow>();
        if (activeView is ReviewView.Explorer or ReviewView.LargeFolders)
        {
            var folders = activeView == ReviewView.Explorer ? folder.Folders : folder.DescendantsAndSelf().Skip(1);
            foreach (var item in folders)
            {
                token.ThrowIfCancellationRequested();
                if (filter.MatchesSize(item.Bytes) && item.Path.Contains(filter.Search, StringComparison.OrdinalIgnoreCase))
                    rows.Add(new ReviewRow(item, null, preferred));
            }
        }
        if (activeView != ReviewView.LargeFolders)
        {
            var folders = activeView == ReviewView.LargeFiles || recursive ? folder.DescendantsAndSelf() : [folder];
            foreach (var item in folders)
            {
                token.ThrowIfCancellationRequested();
                foreach (var file in item.Files)
                {
                    token.ThrowIfCancellationRequested();
                    if (filter.Includes(file))
                        rows.Add(new ReviewRow(null, file, preferred));
                }
            }
        }
        return rows.OrderBy(row => row.File is not null).ThenByDescending(row => row.Bytes)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void SetRows(IEnumerable<ReviewRow> rows, string emptyMessage)
    {
        updatingReview = false;
        ReviewGrid.Items.SortDescriptions.Clear();
        foreach (var column in ReviewGrid.Columns)
            column.SortDirection = null;
        ReviewGrid.ItemsSource = rows;
        EmptyText.Text = emptyMessage;
        EmptyText.Visibility = ReviewGrid.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateControls();
    }

    private void ReplaceTree(HashSet<ScannedFolder>? visible)
    {
        if (snapshot is null)
            return;
        replacingTree = true;
        rootNode = new FolderNode(snapshot.Root, visible, cleanupQueue.PreferredFolders) { IsExpanded = true };
        FolderTree.ItemsSource = new[] { rootNode };
        SetTreeSelection(scope ?? snapshot.Root);
        replacingTree = false;
        UpdateControls();
    }

    private void SetTreeSelection(ScannedFolder folder)
    {
        if (rootNode is null)
            return;
        var path = new Stack<ScannedFolder>();
        for (var ancestor = folder; ancestor.Parent is not null; ancestor = ancestor.Parent)
            path.Push(ancestor);
        var node = rootNode;
        while (path.TryPop(out var next))
        {
            var child = node.Children.FirstOrDefault(item => item.Folder == next);
            if (child is null)
                break;
            node.IsExpanded = true;
            node = child;
        }
        if (node.Folder == folder)
            node.IsSelected = true;
    }

    private void Navigate(ScannedFolder folder)
    {
        if (scope != folder)
        {
            scope = folder;
            InvalidateDuplicates();
            SetRows([], "Đang mở thư mục…");
        }
        SetTreeSelection(folder);
        UpdateControls();
        QueueReview(immediate: true);
    }

    private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!replacingTree && e.NewValue is FolderNode node && node.Folder != scope)
            Navigate(node.Folder);
    }

    private void Root_Click(object sender, RoutedEventArgs e)
    {
        if (snapshot is not null)
            Navigate(snapshot.Root);
    }

    private void Parent_Click(object sender, RoutedEventArgs e)
    {
        if (scope?.Parent is { } parent)
            Navigate(parent);
    }

    private void ReviewGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ready)
            UpdateControls();
    }

    private void ReviewGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(ReviewGrid, source) is DataGridRow { Item: ReviewRow { Folder: { } folder } })
            Navigate(folder);
    }

    private ScannedFile[] SelectedFiles() => ReviewGrid.SelectedItems.OfType<ReviewRow>()
        .Select(row => row.File).OfType<ScannedFile>().ToArray();

    private bool IsQueueable(ScannedFile file) =>
        !cleanupQueue.PreferredFolders.Contains(file.Path) && !FileSafety.IsProtected(file);

    private ScannedFile? RetainedCopy(IReadOnlyList<ScannedFile> selected)
    {
        if (DuplicateGroups.SelectedItem is not GroupChoice { Group: { Mode: DuplicateMode.Verified } group })
            return null;
        var paths = selected.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return group.Files.Where(file => !paths.Contains(file.Path) && !cleanupQueue.Contains(file.Path))
            .OrderBy(file => cleanupQueue.PreferredFolders.Rank(file.Path)).FirstOrDefault();
    }

    private void UpdateControls()
    {
        if (!ready)
            return;
        var idle = operation is null;
        var hasSnapshot = snapshot is not null;
        BrowseButton.IsEnabled = ScanButton.IsEnabled = ImportButton.IsEnabled = PathBox.IsEnabled = idle;
        FileFilters.IsEnabled = FolderTree.IsEnabled = DuplicateMinimum.IsEnabled = idle;
        ExplorerView.IsEnabled = LargeFilesView.IsEnabled = LargeFoldersView.IsEnabled = DuplicatesView.IsEnabled = idle;
        DuplicateGroups.IsEnabled = idle && DuplicateGroups.Items.Count > 0;
        DuplicateDetailsButton.IsEnabled = idle && duplicates?.Groups.Count > 0;
        ReviewQueueButton.IsEnabled = idle;
        ReviewQueueButton.Content = $"Review ({cleanupQueue.Items.Count:N0})";
        PreferredFoldersButton.IsEnabled = idle;
        PreferredFoldersButton.Content = preferredLoadError is null
            ? $"Thư mục ưu tiên ({cleanupQueue.PreferredFolders.Paths.Count:N0})" : "Thư mục ưu tiên (!)";
        PreferredFoldersButton.ToolTip = preferredLoadError ?? "Chọn các thư mục cần giữ khi dọn.";
        CancelButton.IsEnabled = !idle && operation?.IsCancellationRequested == false;
        BusyBar.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        ExportJsonButton.IsEnabled = RootButton.IsEnabled = idle && hasSnapshot;
        TreeFilterBox.IsEnabled = idle && hasSnapshot && view != ReviewView.Duplicates;
        ParentButton.IsEnabled = idle && scope?.Parent is not null;
        QuickDuplicates.IsEnabled = VerifyDuplicates.IsEnabled = idle && scope is not null;
        IssuesButton.IsEnabled = idle && (snapshot?.IssueCount > 0 || (view == ReviewView.Duplicates && duplicates?.IssueCount > 0));
        var issueCount = (snapshot?.IssueCount ?? 0) + (view == ReviewView.Duplicates ? duplicates?.IssueCount ?? 0 : 0);
        IssuesButton.Content = issueCount > 0 ? $"Mục bỏ qua: {issueCount:N0}" : "Chi tiết quét";
        CsvButton.IsEnabled = idle && !updatingReview && ReviewGrid.Items.Count > 0;
        ScopeText.Text = scope is null ? "" : $"{scope.Path}   ·   {ReviewText.Size(scope.Bytes)}" +
            (scope.IsPartial ? " *" : "") + (imported ? $"   ·   JSON {ReviewText.Date(snapshot!.CapturedAtUtc)}" : "");

        var files = SelectedFiles();
        var queueable = files.Where(IsQueueable).ToArray();
        var oneRow = ReviewGrid.SelectedItems.Count == 1;
        OpenButton.IsEnabled = RevealButton.IsEnabled = idle && oneRow;
        RescanFolderButton.IsEnabled = idle && scope is not null;
        QueueFilesButton.IsEnabled = idle && !updatingReview && queueable.Length > 0 && files.Length == ReviewGrid.SelectedItems.Count &&
            (view != ReviewView.Duplicates || RetainedCopy(queueable) is not null);
        QueueFilesButton.ToolTip = view == ReviewView.Duplicates
            ? "Cần xác minh toàn bộ nhóm và chừa lại ít nhất một bản." : "Thêm tệp vào danh sách chờ xác nhận.";
        SelectionText.Text = files.Length > 0
            ? $"{files.Length:N0} tệp đã chọn · {ReviewText.Size(files.Sum(file => file.Bytes))}"
            : $"{ReviewGrid.Items.Count:N0} mục";
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (operation is not null)
        {
            e.Cancel = true;
            Cancel_Click(this, new RoutedEventArgs());
            return;
        }
        filterTimer.Stop();
        reviewCancellation?.Cancel();
    }
}
