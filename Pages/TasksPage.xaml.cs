using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace GameSaveBackup.Pages;

public sealed partial class TasksPage : Page
{
    private BackupTask _anchorTask;
    private bool _marqueeDragging;
    private uint _marqueePointerId = uint.MaxValue;
    private Windows.Foundation.Point _marqueeOrigin;
    private bool _marqueeAdditive;
    private readonly ObservableCollection<BackupTask> _visibleTasks = new ObservableCollection<BackupTask>();
    private readonly HashSet<BackupTask> _watchedTasks = new HashSet<BackupTask>();
    private string _filter = string.Empty;
    private int _intervalSeconds = AppSettings.DefaultBackupIntervalSeconds;

    public TasksPage()
    {
        InitializeComponent();
        TaskList.ItemsSource = _visibleTasks;
        App.Instance.Config.Tasks.CollectionChanged += Tasks_CollectionChanged;
        foreach (BackupTask task in App.Instance.Config.Tasks)
        {
            task.PropertyChanged += Task_PropertyChanged;
            _watchedTasks.Add(task);
        }
        ApplyFilter(string.Empty);
        Loaded += TasksPage_Loaded;
        Unloaded += TasksPage_Unloaded;
    }

    private async void TasksPage_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateSelectionButtons();
        _intervalSeconds = await App.Instance.GetBackupIntervalAsync();
        ApplyIntervalHint();
    }

    public void RefreshLocalization()
    {
        ApplyIntervalHint();
        UpdateEmptyState();
        UpdateSelectionButtons();
    }

    private void ApplyIntervalHint()
    {
        string suffix = LocalizationService.Instance.Get("检查一次文件哈希，内容有变化时自动生成备份");
        IntervalHint.Text = FormatIntervalText(_intervalSeconds) + suffix;
    }

    private static string FormatIntervalText(int seconds)
    {
        LocalizationService loc = LocalizationService.Instance;
        int hours = seconds / 3600;
        int minutes = seconds % 3600 / 60;
        int rest = seconds % 60;
        string text = loc.Get("每");
        if (hours > 0) text += hours + loc.Get("小时");
        if (minutes > 0) text += minutes + loc.Get("分");
        if (rest > 0) text += rest + loc.Get("秒");
        return text;
    }

    private void TasksPage_Unloaded(object sender, RoutedEventArgs e)
    {
        foreach (BackupTask task in _watchedTasks) task.PropertyChanged -= Task_PropertyChanged;
        _watchedTasks.Clear();
        App.Instance.Config.Tasks.CollectionChanged -= Tasks_CollectionChanged;
    }

    private void Task_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BackupTask.Name)) ApplyFilter(_filter);
    }

    private void Tasks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (BackupTask task in e.NewItems.OfType<BackupTask>())
            {
                task.PropertyChanged += Task_PropertyChanged;
                _watchedTasks.Add(task);
            }
        }
        if (e.OldItems != null)
        {
            foreach (BackupTask task in e.OldItems.OfType<BackupTask>())
            {
                task.PropertyChanged -= Task_PropertyChanged;
                _watchedTasks.Remove(task);
            }
        }
        ApplyFilter(_filter);
    }

    public void ApplyFilter(string query)
    {
        _filter = query ?? string.Empty;
        _visibleTasks.Clear();
        foreach (BackupTask task in App.Instance.Config.Tasks)
        {
            bool visible = _filter.Length == 0 || (task.Name ?? string.Empty).IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0;
            if (visible) _visibleTasks.Add(task);
            else if (task.IsSelected) task.IsSelected = false;
        }
        if (_anchorTask != null && !_visibleTasks.Contains(_anchorTask)) _anchorTask = null;
        UpdateEmptyState();
        UpdateSelectionButtons();
    }

    private void UpdateEmptyState()
    {
        bool noTasks = App.Instance.Config.Tasks.Count == 0;
        bool noMatches = !noTasks && _visibleTasks.Count == 0;
        LocalizationService loc = LocalizationService.Instance;
        if (noTasks) EmptyHint.Text = loc.Get("还没有备份任务，点击右上角“新建任务”开始。");
        else if (noMatches) EmptyHint.Text = string.Format(loc.Get("没有名称匹配“{0}”的任务。"), _filter);
        EmptyHint.Visibility = noTasks || noMatches ? Visibility.Visible : Visibility.Collapsed;
        TaskList.Visibility = _visibleTasks.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.OpenEditor(null);
    }

    private void EditButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BackupTask task) App.Instance.OpenEditor(task);
    }

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e) => CardHoverHelper.Enter(sender as Border, false);

    private void Card_PointerExited(object sender, PointerRoutedEventArgs e) => CardHoverHelper.Leave(sender as Border, false);

    private void Card_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // 卡片内部的按钮、开关不触发选中
        if (e.OriginalSource is DependencyObject source && HasInteractiveAncestor(source)) return;
        if ((sender as FrameworkElement)?.DataContext is not BackupTask task) return;

        var tasks = _visibleTasks;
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
                foreach (BackupTask item in _visibleTasks) item.IsSelected = false;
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
        var tasks = _visibleTasks;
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
            foreach (BackupTask task in _visibleTasks) task.IsSelected = true;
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
        bool any = _visibleTasks.Any(t => t.IsSelected);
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
        var selected = _visibleTasks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0) return;
        _ = CopySelectedAsync(selected);
    }

    private async Task CopySelectedAsync(List<BackupTask> selected)
    {
        LocalizationService loc = LocalizationService.Instance;
        bool ok = await ClipboardCopyService.CopyAsync(selected);
        string message = ok
            ? (selected.Count == 1 ? loc.Get("已复制该任务的最新副本到剪贴板") : string.Format(loc.Get("已复制 {0} 个任务的文件夹到剪贴板"), selected.Count))
            : loc.Get("没有找到可复制的副本");
        ContentDialog dialog = new ContentDialog
        {
            Title = loc.Get("复制最新副本"),
            Content = message,
            CloseButtonText = loc.Get("确定"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private void EnableSelected_Click(object sender, RoutedEventArgs e)
    {
        foreach (BackupTask task in _visibleTasks.Where(t => t.IsSelected)) task.IsEnabled = true;
    }

    private void StopSelected_Click(object sender, RoutedEventArgs e)
    {
        foreach (BackupTask task in _visibleTasks.Where(t => t.IsSelected)) task.IsEnabled = false;
    }

    private async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _visibleTasks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0) return;

        LocalizationService loc = LocalizationService.Instance;
        ContentDialog dialog = new ContentDialog
        {
            Title = loc.Get("删除任务"),
            Content = string.Format(loc.Get("确定删除选中的 {0} 个备份任务吗？已生成的备份文件不会被删除。"), selected.Count),
            PrimaryButtonText = loc.Get("删除"),
            CloseButtonText = loc.Get("取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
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
