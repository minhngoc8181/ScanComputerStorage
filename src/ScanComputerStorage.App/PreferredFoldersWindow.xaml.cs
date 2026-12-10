using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScanComputerStorage.Core;

namespace ScanComputerStorage.App;

public partial class PreferredFoldersWindow : Window
{
    private readonly ObservableCollection<string> folders;
    private readonly string? currentFolder;
    private readonly PreferredFolderSettings settings;

    internal PreferredFoldersWindow(PreferredFolders initial, string? currentFolder,
        PreferredFolderSettings settings, string? loadError)
    {
        this.currentFolder = currentFolder;
        this.settings = settings;
        folders = new ObservableCollection<string>(initial.Paths);
        SavedFolders = initial;
        InitializeComponent();
        AddCurrentButton.IsEnabled = currentFolder is not null;
        AddCurrentButton.ToolTip = currentFolder;
        StatusText.Text = loadError ?? "Danh sách được lưu trên máy này và dùng lại khi mở ứng dụng.";
        FolderList.ItemsSource = folders;
        UpdateSelection();
    }

    internal PreferredFolders SavedFolders { get; private set; }

    private void AddCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (currentFolder is not null)
            AddFolder(currentFolder);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Chọn thư mục ưu tiên giữ" };
        if (Directory.Exists(currentFolder))
            dialog.InitialDirectory = currentFolder!;
        if (dialog.ShowDialog(this) == true)
            AddFolder(dialog.FolderName);
    }

    private void AddFolder(string path)
    {
        try
        {
            var resolved = WindowsPath.ResolveDirectory(path);
            var existing = folders.FirstOrDefault(item => item.Equals(resolved, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                FolderList.SelectedItem = existing;
                StatusText.Text = "Thư mục này đã có trong danh sách.";
                return;
            }
            folders.Add(resolved);
            FolderList.SelectedItem = resolved;
            StatusText.Text = "Bấm Lưu ưu tiên để áp dụng.";
        }
        catch (Exception ex) when (FileSafety.IsFileError(ex) || ex is ArgumentException)
        {
            StatusText.Text = $"Không thêm được thư mục. {ex.Message}";
        }
    }

    private void FolderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UpButton is not null)
            UpdateSelection();
    }

    private void UpdateSelection()
    {
        var index = FolderList.SelectedIndex;
        UpButton.IsEnabled = index > 0;
        DownButton.IsEnabled = index >= 0 && index + 1 < folders.Count;
        RemoveButton.IsEnabled = index >= 0;
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveSelection(-1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveSelection(1);

    private void MoveSelection(int direction)
    {
        var index = FolderList.SelectedIndex;
        var next = index + direction;
        if (index < 0 || next < 0 || next >= folders.Count)
            return;
        folders.Move(index, next);
        FolderList.SelectedIndex = next;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var index = FolderList.SelectedIndex;
        if (index < 0)
            return;
        folders.RemoveAt(index);
        FolderList.SelectedIndex = Math.Min(index, folders.Count - 1);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var saved = new PreferredFolders(folders);
            settings.Save(saved);
            SavedFolders = saved;
            DialogResult = true;
        }
        catch (Exception ex) when (FileSafety.IsFileError(ex) || ex is ArgumentException or InvalidDataException)
        {
            StatusText.Text = $"Không lưu được danh sách. {ex.Message}";
        }
    }
}
