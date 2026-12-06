using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace GameSaveBackup;

public sealed partial class TaskEditorWindow : Window
{
    private readonly bool _editing;
    private readonly BackupTask _task;
    private readonly ObservableCollection<SourceFileEntry> _files = new ObservableCollection<SourceFileEntry>();
    private string _iconPath;
    private string _defaultBackupFolder;
    private string _lastAutoFolder;
    private char _originalIconInitial;

    public TaskEditorWindow(BackupTask task)
    {
        InitializeComponent();
        SetBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ApplyTheme();
        RootGrid.ActualThemeChanged += (_, _) => TitleBarHelper.ApplySystemThemeToCaptionButtons(this, RootGrid.ActualTheme);
        _editing = task != null;
        _task = task;

        string title = LocalizationService.Instance.Get(_editing ? "编辑备份任务" : "新建备份任务");
        Title = title;
        AppTitleBar.Title = title;
        DeleteButton.Visibility = _editing ? Visibility.Visible : Visibility.Collapsed;
        FileList.ItemsSource = _files;

        // 逻辑像素（DIP）：WinUI 按当前显示器 DPI 自动换算，避免不同缩放下窗口大小不一致
        // 逻辑像素(DIP)：原 150% 缩放物理像素 600×900 除以 1.5
        Width = 400;
        Height = 600;
        MinWidth = 400;
        MinHeight = 600;
        SetWindowIcon();
        Activated += TaskEditorWindow_Activated;

        if (_editing)
        {
            NameBox.Text = task.Name ?? string.Empty;
            FolderBox.Text = task.BackupFolderPath ?? string.Empty;
            MaxBackupsBox.Value = task.MaxBackups > 0 ? task.MaxBackups : 60;
            _iconPath = task.IconPath;
            _originalIconInitial = TaskIconGenerator.GetInitial(task.Name);
            UpdateIconPreview(_iconPath);
            foreach (SourceFileEntry file in task.Files)
            {
                _files.Add(new SourceFileEntry { Path = file.Path, LastHash = file.LastHash });
            }
        }
        else
        {
            _defaultBackupFolder = AppSettings.Load().DefaultBackupFolder;
            try
            {
                Directory.CreateDirectory(_defaultBackupFolder);
            }
            catch (Exception ex)
            {
                AppLogger.Write("创建默认备份目录失败: " + ex.Message);
            }
            FolderBox.Text = _defaultBackupFolder;
            NameBox.TextChanged += NameBox_TextChanged;
        }
    }

    // 只在新建任务且路径仍是默认目录（或上次自动拼出的目录）时跟随任务名更新
    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string current = FolderBox.Text.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(current, _defaultBackupFolder, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(current, _lastAutoFolder, StringComparison.OrdinalIgnoreCase)) return;
        string name = BackupPaths.SanitizeFileName(NameBox.Text.Trim());
        string folder = string.IsNullOrEmpty(name) ? _defaultBackupFolder : Path.Combine(_defaultBackupFolder, name);
        FolderBox.Text = folder;
        _lastAutoFolder = folder;
    }

    private bool _centered;

    private void TaskEditorWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (_centered) return;
        _centered = true;
        // 延后一轮消息循环，确保 Width/Height 已应用、AppWindow.Size 是换算后的真实尺寸
        DispatcherQueue.GetForCurrentThread().TryEnqueue(CenterWindow);
    }

    private void ApplyTheme()
    {
        string theme = AppSettings.Load().Theme;
        RootGrid.RequestedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        TitleBarHelper.ApplySystemThemeToCaptionButtons(this, RootGrid.ActualTheme);
    }

    private void SetBackdrop()
    {
        try
        {
            SystemBackdrop = new MicaBackdrop();
        }
        catch (Exception ex)
        {
            AppLogger.Write("编辑器云母背景设置失败: " + ex.Message);
        }
    }

    private void SetWindowIcon()
    {
        try
        {
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        }
        catch (Exception ex)
        {
            AppLogger.Write("编辑器图标设置失败: " + ex.Message);
        }
    }

    private void UpdateIconPreview(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        BitmapImage image = new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache };
        image.UriSource = new Uri(path);
        IconPreviewBrush.ImageSource = image;
    }

    private void CenterWindow()
    {
        DisplayArea area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        if (area == null) return;
        int left = area.WorkArea.X + Math.Max(0, (area.WorkArea.Width - AppWindow.Size.Width) / 2);
        int top = area.WorkArea.Y + Math.Max(0, (area.WorkArea.Height - AppWindow.Size.Height) / 2);
        AppWindow.Move(new PointInt32(left, top));
    }

    private async void PickIcon_Click(object sender, RoutedEventArgs e)
    {
        FileOpenPicker picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".ico");
        picker.FileTypeFilter.Add(".bmp");
        picker.FileTypeFilter.Add(".exe");
        picker.FileTypeFilter.Add(".dll");
        picker.FileTypeFilter.Add(".lnk");
        InitializeWithWindow.Initialize(picker, new IntPtr(unchecked((long)AppWindow.Id.Value)));

        StorageFile file = await picker.PickSingleFileAsync();
        if (file == null) return;
        try
        {
            string extension = Path.GetExtension(file.Path).ToLowerInvariant();
            string target;
            if (extension == ".exe" || extension == ".dll" || extension == ".lnk")
            {
                target = await IconExtractor.ExtractAsync(file.Path, App.Instance.IconsDirectory);
            }
            else
            {
                target = Path.Combine(App.Instance.IconsDirectory, Guid.NewGuid().ToString("N") + extension);
                File.Copy(file.Path, target, true);
            }
            _iconPath = target;
            UpdateIconPreview(target);
        }
        catch (Exception ex)
        {
            await ShowMessage(LocalizationService.Instance.Get("图标提取失败"), ex.Message);
        }
    }

    private async void PickFolder_Click(object sender, RoutedEventArgs e)
    {
        FolderPicker picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, new IntPtr(unchecked((long)AppWindow.Id.Value)));

        StorageFolder folder = await picker.PickSingleFolderAsync();
        if (folder != null) FolderBox.Text = folder.Path;
    }

    private async void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        FileOpenPicker picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, new IntPtr(unchecked((long)AppWindow.Id.Value)));

        IReadOnlyList<StorageFile> picked = await picker.PickMultipleFilesAsync();
        foreach (StorageFile file in picked)
        {
            if (_files.Any(item => string.Equals(item.Path, file.Path, StringComparison.OrdinalIgnoreCase))) continue;
            _files.Add(new SourceFileEntry { Path = file.Path });
        }
    }

    private void RemoveFile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SourceFileEntry entry) _files.Remove(entry);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        string folder = FolderBox.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            await ShowMessage(Loc("提示"), Loc("请填写任务名称。"));
            return;
        }
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            string root = _defaultBackupFolder ?? AppSettings.BuiltInBackupFolder;
            bool underBackupRoot = AppSettings.IsUnderBackupRoot(folder, AppSettings.BuiltInBackupFolder) || AppSettings.IsUnderBackupRoot(folder, root);
            if (string.IsNullOrEmpty(folder) || !underBackupRoot)
            {
                await ShowMessage(Loc("提示"), Loc("请选择有效的备份文件夹。"));
                return;
            }
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex)
            {
                AppLogger.Write("创建备份目录失败: " + folder + ": " + ex.Message);
                await ShowMessage(Loc("提示"), Loc("请选择有效的备份文件夹。"));
                return;
            }
        }
        if (_files.Count == 0)
        {
            await ShowMessage(Loc("提示"), Loc("请至少添加一个要备份的原文件。"));
            return;
        }

        int maxBackups = (int)Math.Round(MaxBackupsBox.Value);
        if (maxBackups < 1 || maxBackups > 10000)
        {
            await ShowMessage(Loc("提示"), Loc("最多保留副本数需在 1 到 10000 之间。"));
            return;
        }

        bool needsGeneratedIcon = string.IsNullOrEmpty(_iconPath)
            || (_editing && TaskIconGenerator.IsGenerated(_iconPath) && TaskIconGenerator.GetInitial(name) != _originalIconInitial);
        if (needsGeneratedIcon)
        {
            string existing = TaskIconGenerator.IsGenerated(_iconPath) ? _iconPath : null;
            _iconPath = TaskIconGenerator.Generate(name, App.Instance.IconsDirectory, existing);
        }

        BackupTask task = _editing ? _task : new BackupTask();
        task.Name = name;
        task.BackupFolderPath = folder;
        task.MaxBackups = maxBackups;
        task.IconPath = _iconPath;
        task.RefreshIcon();

        ObservableCollection<SourceFileEntry> files = new ObservableCollection<SourceFileEntry>();
        foreach (SourceFileEntry file in _files)
        {
            string oldHash = _task?.Files.FirstOrDefault(item => string.Equals(item.Path, file.Path, StringComparison.OrdinalIgnoreCase))?.LastHash;
            files.Add(new SourceFileEntry { Path = file.Path, LastHash = string.IsNullOrEmpty(file.LastHash) ? oldHash : file.LastHash });
        }
        task.Files = files;

        if (!_editing) App.Instance.Config.Tasks.Add(task);
        await App.Instance.SaveConfigAsync();
        App.Instance.NotifyTaskChanged(task);
        Close();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        ContentDialog dialog = new ContentDialog
        {
            Title = Loc("删除任务"),
            Content = Loc("确定删除这个备份任务吗？已生成的备份文件不会被删除。"),
            PrimaryButtonText = Loc("删除"),
            CloseButtonText = Loc("取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        };
        ContentDialogResult result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        App.Instance.Config.Tasks.Remove(_task);
        await App.Instance.SaveConfigAsync();
        App.Instance.NotifyTaskChanged(_task);
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static string Loc(string key) => LocalizationService.Instance.Get(key);

    private async Task ShowMessage(string title, string message)
    {
        ContentDialog dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = Loc("确定"),
            XamlRoot = Content.XamlRoot
        };
        await dialog.ShowAsync();
    }
}
