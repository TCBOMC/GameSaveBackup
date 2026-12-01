using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;

namespace GameSaveBackup;

public partial class MainWindow : Window
{
    private NativeMethods.SubclassProc _subclassProc;
    private bool _subclassInstalled;
    private BackupTask _anchorTask;

    public MainWindow()
    {
        InitializeComponent();
        SetBackdrop();
        TaskList.ItemsSource = App.Instance.Config.Tasks;
        App.Instance.Config.Tasks.CollectionChanged += Tasks_CollectionChanged;
        UpdateEmptyState();
        SetWindowIcon();
        AppWindow.Resize(new SizeInt32(1516, 1057));
        InstallMinSizeHook();
        Closed += MainWindow_Closed;
    }

    private void InstallMinSizeHook()
    {
        IntPtr hwnd = new IntPtr(unchecked((long)AppWindow.Id.Value));
        _subclassProc = OnWindowMessage;
        _subclassInstalled = NativeMethods.SetWindowSubclass(hwnd, _subclassProc, IntPtr.Zero, IntPtr.Zero);
        if (!_subclassInstalled) AppLogger.Write("主页窗口最小尺寸钩子安装失败: " + Marshal.GetLastWin32Error());
    }

    private IntPtr OnWindowMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr idSubclass, IntPtr refData)
    {
        if (msg == NativeMethods.WM_GETMINMAXINFO && lParam != IntPtr.Zero)
        {
            NativeMethods.MinMaxInfo info = Marshal.PtrToStructure<NativeMethods.MinMaxInfo>(lParam);
            info.ptMinTrackSize.X = 1042;
            info.ptMinTrackSize.Y = 793;
            Marshal.StructureToPtr(info, lParam, false);
            return IntPtr.Zero;
        }
        return NativeMethods.DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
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
            AppLogger.Write("云母背景设置失败: " + ex.Message);
        }
    }

    private void SetWindowIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            AppWindow.SetIcon(iconPath);
        }
        catch (Exception ex)
        {
            AppLogger.Write("窗口图标设置失败: " + ex.Message);
        }
    }

    private void Tasks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateEmptyState();
        UpdateSelectionButtons();
    }

    private void UpdateEmptyState()
    {
        bool empty = App.Instance.Config.Tasks.Count == 0;
        EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        TaskList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.OpenEditor(null);
    }

    private void EditButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BackupTask task) App.Instance.OpenEditor(task);
    }

    private void Card_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // 卡片内部的按钮、开关不触发选中
        if (e.OriginalSource is DependencyObject source && HasInteractiveAncestor(source)) return;
        if ((sender as FrameworkElement)?.DataContext is not BackupTask task) return;

        var tasks = App.Instance.Config.Tasks;
        bool ctrl = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);
        int index = tasks.IndexOf(task);
        if (index < 0) return;

        if (shift && _anchorTask != null)
        {
            int anchor = tasks.IndexOf(_anchorTask);
            if (anchor >= 0)
            {
                int start = Math.Min(anchor, index);
                int end = Math.Max(anchor, index);
                for (int i = 0; i < tasks.Count; i++) tasks[i].IsSelected = i >= start && i <= end;
            }
        }
        else if (ctrl)
        {
            task.IsSelected = !task.IsSelected;
            _anchorTask = task;
        }
        else
        {
            foreach (BackupTask item in tasks) item.IsSelected = false;
            task.IsSelected = true;
            _anchorTask = task;
        }
        UpdateSelectionButtons();
    }

    private void SelectCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        UpdateSelectionButtons();
    }

    private bool HasInteractiveAncestor(DependencyObject source)
    {
        DependencyObject current = source;
        while (current != null)
        {
            if (current is ButtonBase || current is ToggleSwitch) return true;
            if (ReferenceEquals(current, TaskList)) return false;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private static bool IsKeyDown(VirtualKey key)
    {
        return InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    }

    private void SelectAll_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        foreach (BackupTask task in App.Instance.Config.Tasks) task.IsSelected = true;
        UpdateSelectionButtons();
        args.Handled = true;
    }

    private void UpdateSelectionButtons()
    {
        bool any = App.Instance.Config.Tasks.Any(t => t.IsSelected);
        EnableSelectedButton.IsEnabled = any;
        StopSelectedButton.IsEnabled = any;
        DeleteSelectedButton.IsEnabled = any;
    }

    private void EnableSelected_Click(object sender, RoutedEventArgs e)
    {
        foreach (BackupTask task in App.Instance.Config.Tasks.Where(t => t.IsSelected)) task.IsEnabled = true;
    }

    private void StopSelected_Click(object sender, RoutedEventArgs e)
    {
        foreach (BackupTask task in App.Instance.Config.Tasks.Where(t => t.IsSelected)) task.IsEnabled = false;
    }

    private async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = App.Instance.Config.Tasks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0) return;

        ContentDialog dialog = new ContentDialog
        {
            Title = "删除任务",
            Content = $"确定删除选中的 {selected.Count} 个备份任务吗？已生成的备份文件不会被删除。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        };
        ContentDialogResult result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        var tasks = App.Instance.Config.Tasks;
        foreach (BackupTask task in selected) tasks.Remove(task);
        _anchorTask = null;
        App.Instance.SaveConfig();
        UpdateSelectionButtons();
    }
}
