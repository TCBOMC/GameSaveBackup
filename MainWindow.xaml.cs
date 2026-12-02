using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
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
    private bool _marqueeDragging;
    private uint _marqueePointerId = uint.MaxValue;
    private Windows.Foundation.Point _marqueeOrigin;
    private bool _marqueeAdditive;
    private bool _closing;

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
        if (_subclassInstalled)
        {
            IntPtr hwnd = new IntPtr(unchecked((long)AppWindow.Id.Value));
            NativeMethods.RemoveWindowSubclass(hwnd, _subclassProc, IntPtr.Zero);
            _subclassInstalled = false;
        }
        if (!_closing)
        {
            _closing = true;
            App.Instance.ExitApp();
        }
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

    private void CardArea_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        AppLogger.Write($"框选诊断: PointerPressed device={e.Pointer.PointerDeviceType}, src={e.OriginalSource?.GetType().Name}, id={e.Pointer.PointerId}");
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        if (e.OriginalSource is DependencyObject source && HasInteractiveAncestor(source)) { AppLogger.Write("框选诊断: 交互控件祖先，跳过"); return; }
        var pressedPoint = e.GetCurrentPoint(CardArea);
        if (!pressedPoint.Properties.IsLeftButtonPressed) { AppLogger.Write("框选诊断: 非左键，跳过"); return; }
        _marqueePointerId = e.Pointer.PointerId;
        _marqueeOrigin = pressedPoint.Position;
        _marqueeDragging = false;
        AppLogger.Write($"框选诊断: 记录起点 origin=({_marqueeOrigin.X:F0},{_marqueeOrigin.Y:F0})");
    }

    private void CardArea_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _marqueePointerId) return;
        var currentPoint = e.GetCurrentPoint(CardArea);
        if (!currentPoint.Properties.IsLeftButtonPressed)
        {
            _marqueePointerId = uint.MaxValue;
            _marqueeDragging = false;
            SelectionCanvas.Visibility = Visibility.Collapsed;
            return;
        }
        Windows.Foundation.Point current = currentPoint.Position;

        if (!_marqueeDragging)
        {
            double dx0 = current.X - _marqueeOrigin.X;
            double dy0 = current.Y - _marqueeOrigin.Y;
            const double DragThresholdSquared = 12.0 * 12.0;
            if (dx0 * dx0 + dy0 * dy0 < DragThresholdSquared) return;
            AppLogger.Write($"框选诊断: 开始拖动 delta=({dx0:F0},{dy0:F0})");
            _marqueeDragging = true;
            _marqueeAdditive = IsKeyDown(VirtualKey.Control) || IsKeyDown(VirtualKey.Shift);
            if (!_marqueeAdditive)
            {
                foreach (BackupTask item in App.Instance.Config.Tasks) item.IsSelected = false;
                _anchorTask = null;
            }
            if (sender is UIElement captureTarget) captureTarget.CapturePointer(e.Pointer);
            SelectionCanvas.Visibility = Visibility.Visible;
        }

        double left = Math.Min(_marqueeOrigin.X, current.X);
        double top = Math.Min(_marqueeOrigin.Y, current.Y);
        double width = Math.Abs(current.X - _marqueeOrigin.X);
        double height = Math.Abs(current.Y - _marqueeOrigin.Y);
        Canvas.SetLeft(SelectionBox, left);
        Canvas.SetTop(SelectionBox, top);
        SelectionBox.Width = width;
        SelectionBox.Height = height;

        Windows.Foundation.Rect selectionRect = new Windows.Foundation.Rect(left, top, width, height);
        var tasks = App.Instance.Config.Tasks;
        int hitCount = 0;
        for (int i = 0; i < tasks.Count; i++)
        {
            if (TaskList.ContainerFromIndex(i) is not FrameworkElement container) continue;
            FrameworkElement cardRoot = GetCardRoot(container);
            Windows.Foundation.Rect cardRect = cardRoot.TransformToVisual(CardArea).TransformBounds(new Windows.Foundation.Rect(0, 0, cardRoot.ActualWidth, cardRoot.ActualHeight));
            bool hit = RectsIntersect(selectionRect, cardRect);
            if (hit) hitCount++;
            if (i == 0) AppLogger.Write($"框选诊断: 框=({left:F0},{top:F0},{width:F0},{height:F0}) 卡片0=({cardRect.X:F0},{cardRect.Y:F0},{cardRect.Width:F0},{cardRect.Height:F0}) hit={hit}");
            if (hit) tasks[i].IsSelected = true;
            else if (!_marqueeAdditive) tasks[i].IsSelected = false;
        }
        AppLogger.Write($"框选诊断: 命中数={hitCount}");
        UpdateSelectionButtons();
    }

    private void CardArea_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _marqueePointerId) return;
        if (_marqueeDragging)
        {
            SelectionCanvas.Visibility = Visibility.Collapsed;
            if (sender is UIElement captureTarget) captureTarget.ReleasePointerCapture(e.Pointer);
        }
        _marqueeDragging = false;
        _marqueePointerId = uint.MaxValue;
    }

    private static FrameworkElement GetCardRoot(FrameworkElement container)
    {
        return FindCardBorder(container) ?? container;
    }

    private static FrameworkElement FindCardBorder(DependencyObject node)
    {
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            if (child is Border border && border.DataContext is BackupTask) return border;
            FrameworkElement found = FindCardBorder(child);
            if (found != null) return found;
        }
        return null;
    }

    private static bool RectsIntersect(Windows.Foundation.Rect a, Windows.Foundation.Rect b)
    {
        return a.X < b.X + b.Width && a.X + a.Width > b.X && a.Y < b.Y + b.Height && a.Y + a.Height > b.Y;
    }

    private bool HasInteractiveAncestor(DependencyObject source)
    {
        DependencyObject current = source;
        while (current != null)
        {
            if (current is ButtonBase || current is ToggleSwitch || current is ScrollBar || current is Thumb) return true;
            if (ReferenceEquals(current, TaskList)) return false;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private static bool IsKeyDown(VirtualKey key)
    {
        return InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!IsKeyDown(VirtualKey.Control)) return;
        if (e.Key == VirtualKey.A)
        {
            foreach (BackupTask task in App.Instance.Config.Tasks) task.IsSelected = true;
            UpdateSelectionButtons();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.C && CopySelectedButton.IsEnabled)
        {
            CopySelected();
            e.Handled = true;
        }
    }

    private void UpdateSelectionButtons()
    {
        bool any = App.Instance.Config.Tasks.Any(t => t.IsSelected);
        CopySelectedButton.IsEnabled = any;
        EnableSelectedButton.IsEnabled = any;
        StopSelectedButton.IsEnabled = any;
        DeleteSelectedButton.IsEnabled = any;
    }

    private void CopySelected_Click(object sender, RoutedEventArgs e)
    {
        CopySelected();
    }

    private void CopySelected()
    {
        var selected = App.Instance.Config.Tasks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0) return;
        _ = CopySelectedAsync(selected);
    }

    private async Task CopySelectedAsync(List<BackupTask> selected)
    {
        bool ok = await ClipboardCopyService.CopyAsync(selected);
        string message = ok
            ? (selected.Count == 1 ? "已复制该任务的最新副本到剪贴板" : "已复制 " + selected.Count + " 个任务的文件夹到剪贴板")
            : "没有找到可复制的副本";
        ContentDialog dialog = new ContentDialog
        {
            Title = "复制最新副本",
            Content = message,
            CloseButtonText = "确定",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        };
        await dialog.ShowAsync();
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
        await App.Instance.SaveConfigAsync();
        UpdateSelectionButtons();
    }
}
