using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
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
    private NativeMethods.SubclassProc _subclassProc;
    private bool _subclassInstalled;
    private string _iconPath;

    public TaskEditorWindow(BackupTask task)
    {
        InitializeComponent();
        SetBackdrop();
        _editing = task != null;
        _task = task;

        string title = LocalizationService.Instance.Get(_editing ? "编辑备份任务" : "新建备份任务");
        Title = title;
        TitleText.Text = title;
        DeleteButton.Visibility = _editing ? Visibility.Visible : Visibility.Collapsed;
        FileList.ItemsSource = _files;

        AppWindow.Resize(new SizeInt32(600, 900));
        CenterWindow();
        SetWindowIcon();
        InstallMinSizeHook();
        Closed += TaskEditorWindow_Closed;

        if (_editing)
        {
            NameBox.Text = task.Name ?? string.Empty;
            FolderBox.Text = task.BackupFolderPath ?? string.Empty;
            MaxBackupsBox.Value = task.MaxBackups > 0 ? task.MaxBackups : 60;
            _iconPath = task.IconPath;
            if (!string.IsNullOrEmpty(_iconPath) && File.Exists(_iconPath)) IconPreviewBrush.ImageSource = new BitmapImage(new Uri(_iconPath));
            foreach (SourceFileEntry file in task.Files)
            {
                _files.Add(new SourceFileEntry { Path = file.Path, LastHash = file.LastHash });
            }
        }
    }

    private void InstallMinSizeHook()
    {
        IntPtr hwnd = new IntPtr(unchecked((long)AppWindow.Id.Value));
        _subclassProc = OnWindowMessage;
        _subclassInstalled = NativeMethods.SetWindowSubclass(hwnd, _subclassProc, IntPtr.Zero, IntPtr.Zero);
        if (!_subclassInstalled) AppLogger.Write("编辑器窗口最小尺寸钩子安装失败: " + Marshal.GetLastWin32Error());
    }

    private IntPtr OnWindowMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr idSubclass, IntPtr refData)
    {
        if (msg == NativeMethods.WM_GETMINMAXINFO && lParam != IntPtr.Zero)
        {
            NativeMethods.MinMaxInfo info = Marshal.PtrToStructure<NativeMethods.MinMaxInfo>(lParam);
            info.ptMinTrackSize.X = 600;
            info.ptMinTrackSize.Y = 900;
            Marshal.StructureToPtr(info, lParam, false);
            return IntPtr.Zero;
        }
        return NativeMethods.DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private void TaskEditorWindow_Closed(object sender, WindowEventArgs args)
    {
        if (!_subclassInstalled) return;
        IntPtr hwnd = new IntPtr(unchecked((long)AppWindow.Id.Value));
        NativeMethods.RemoveWindowSubclass(hwnd, _subclassProc, IntPtr.Zero);
        _subclassInstalled = false;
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
            IconPreviewBrush.ImageSource = new BitmapImage(new Uri(target));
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
            await ShowMessage(Loc("提示"), Loc("请选择有效的备份文件夹。"));
            return;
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
