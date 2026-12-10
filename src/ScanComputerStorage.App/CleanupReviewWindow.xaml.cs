using System.Windows;
using System.Windows.Controls;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

public partial class CleanupReviewWindow : Window
{
    private readonly CleanupQueue queue;
    private readonly Dictionary<string, string> failures;
    private readonly Action<string> reveal;

    internal CleanupReviewWindow(CleanupQueue queue, Dictionary<string, string> failures, Action<string> reveal)
    {
        this.queue = queue;
        this.failures = failures;
        this.reveal = reveal;
        InitializeComponent();
        RefreshQueue();
    }

    private void RefreshQueue()
    {
        var rows = queue.Items.Select(item => new CleanupRow(item, failures.GetValueOrDefault(item.File.Path))).ToArray();
        QueueGrid.ItemsSource = rows;
        QueueSummary.Text = rows.Length > 0
            ? $"{rows.Length:N0} tệp · {ReviewText.Size(rows.Sum(row => (decimal)row.Candidate.File.Bytes))}. Các tệp được kiểm tra lại sau nút xác nhận bên dưới."
            : "Chọn tệp hoặc thêm đề xuất tệp trùng từ cửa sổ chính.";
        ConfirmButton.IsEnabled = rows.Length > 0;
        UpdateSelection();
    }

    private void QueueGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RemoveButton is not null)
            UpdateSelection();
    }

    private void UpdateSelection()
    {
        RemoveButton.IsEnabled = QueueGrid.SelectedItems.Count > 0;
        LocationButton.IsEnabled = QueueGrid.SelectedItems.Count == 1;
        SelectedDetail.Text = QueueGrid.SelectedItem is CleanupRow row
            ? $"{row.Candidate.File.Path}\n{row.Detail}".TrimEnd()
            : "Tệp vẫn chiếm dung lượng khi còn trong Thùng rác.";
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in QueueGrid.SelectedItems.OfType<CleanupRow>().ToArray())
        {
            queue.Remove(row.Candidate.File.Path);
            failures.Remove(row.Candidate.File.Path);
        }
        RefreshQueue();
    }

    private void Location_Click(object sender, RoutedEventArgs e)
    {
        if (QueueGrid.SelectedItem is CleanupRow row)
            reveal(row.Candidate.File.Path);
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (queue.Items.Count > 0)
            DialogResult = true;
    }

    private sealed record CleanupRow(CleanupCandidate Candidate, string? Failure)
    {
        public string Size => ReviewText.Size(Candidate.File.Bytes);
        public string Status => Failure is null ? "Chờ xác nhận" : "Đã bỏ qua";
        public string Detail => Failure ?? (Candidate.RetainedCopy is { } keep ? $"Bản giữ lại: {keep.Path}" : "");
    }
}
