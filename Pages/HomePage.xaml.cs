using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Charts;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI;
using ChartSamples = Microsoft.UI.Xaml.Controls.Charts.Samples;

namespace GameSaveBackup.Pages;

public sealed partial class HomePage : Page
{
    private const string GlobalScope = "全局";
    private static bool IsGlobalScope(string scope) => string.IsNullOrEmpty(scope) || scope == GlobalScope || scope == LocalizationService.Instance.Get("全局");
    private const double HourWidth = 40;
    private const int FlyDurationMs = 240;
    private const double FlyPadding = 14;     // 飞行卡片内边距
    private const double HomePadding = 12;    // 主页卡片内边距（HomePage.xaml）
    private const double DetailPadding = 24;  // 详情卡片内边距（HomePage.xaml）
    private const double HomeIconRadius = 11;    // 主页卡片图标圆角（HomePage.xaml）
    private const double DetailIconRadius = 20;  // 详情卡片图标圆角（HomePage.xaml）

    private bool _isFlying;
    private Border _originCard;
    private Border _flyShell;
    private TranslateTransform _flyContentTransform;
    private Microsoft.UI.Xaml.Shapes.Rectangle _flyIcon;
    private Border _flyGap;
    private TextBlock _flyName;
    private Border _flyTextGap;       // 标题与详细信息之间的间距（主页3 / 详情8）
    private Border _flyInfoHost;      // 信息区高度（主页2行35 / 详情3行67）
    private StackPanel _flyHomeInfo;
    private StackPanel _flyDetailInfo;
    private Button _flyEdit;              // 飞行卡片右侧编辑按钮
    private FontIcon _flyEditIcon;
    private TranslateTransform _flyEditTransform; // 补偿两端 padding 差，让按钮右边缘贴合真实卡片

    private static readonly Color[] Palette =
    {
        Color.FromArgb(255, 0, 120, 212),
        Color.FromArgb(255, 16, 124, 116),
        Color.FromArgb(255, 135, 100, 184),
        Color.FromArgb(255, 192, 84, 47),
        Color.FromArgb(255, 0, 153, 188),
        Color.FromArgb(255, 114, 129, 141),
        Color.FromArgb(255, 194, 57, 139),
        Color.FromArgb(255, 63, 124, 81)
    };

    private sealed class ActivitySegment
    {
        public int StartHour;
        public int EndHour;
        public int Count;
    }

    /// <summary>概览卡片视图：真实任务 + 从后端现场取回的副本时间。</summary>
    private sealed class TaskRow
    {
        public BackupTask Task { get; set; }
        public List<BackupTimeEntry> Copies { get; set; } = new List<BackupTimeEntry>();
        public ImageSource IconSource => Task.IconSource;
        public string Name => Task.Name;
        public int CopyCount => Copies.Count;
        public DateTime? LastBackupTime => Copies.Count == 0 ? (DateTime?)null : Copies.Max(c => c.Time);

        public string LastBackupText
        {
            get
            {
                DateTime? last = LastBackupTime;
                if (!last.HasValue) return LocalizationService.Instance.Get("暂无备份");
                DateTime value = last.Value;
                DateTime today = DateTime.Today;
                if (value.Date == today) return LocalizationService.Instance.Get("今天 ") + value.ToString("HH:mm");
                if (value.Date == today.AddDays(-1)) return LocalizationService.Instance.Get("昨天 ") + value.ToString("HH:mm");
                return value.ToString("MM-dd HH:mm");
            }
        }
    }

    public event Action<BackupTask> TaskCardClicked;
    public event Action RequestGlobalScope;

    private BackupTask _detailTask;

    public HomePage()
    {
        InitializeComponent();
        GlobalTimelineScroller.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Timeline_PointerWheelChanged), true);
        FileTimelineScroller.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Timeline_PointerWheelChanged), true);
        _ = LoadGlobalTimelineAsync();
    }

    private async Task LoadGlobalTimelineAsync()
    {
        List<BackupTask> tasks = App.Instance.Config.Tasks
            .Where(t => t.IsEnabled)
            .ToList();

        List<TaskRow> rows = new List<TaskRow>();
        foreach (BackupTask task in tasks)
        {
            List<BackupTimeEntry> copies = await App.Instance.GetTaskBackupTimesAsync(task);
            rows.Add(new TaskRow { Task = task, Copies = copies });
        }
        rows = rows.OrderByDescending(r => r.LastBackupTime ?? DateTime.MinValue).ToList();

        TaskCards.ItemsSource = rows;
        GlobalSubtitle.Text = rows.Count == 0
            ? LocalizationService.Instance.Get("当前没有正在备份的任务")
            : string.Format(LocalizationService.Instance.Get(" {0} 个正在备份的任务 · 横条为活跃时间段，数字为该段备份份数 · 时间轴右端为现在，向左为过去"), rows.Count);

        bool hasTasks = rows.Count > 0;
        TimelineArea.Visibility = hasTasks ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = hasTasks ? Visibility.Collapsed : Visibility.Visible;
        if (!hasTasks) return;

        DateTime now = DateTime.Now;
        List<List<BackupTimeEntry>> allCopies = rows.Select(r => r.Copies).ToList();
        int spanHours = ComputeSpanHours(allCopies.SelectMany(c => c), now);
        double totalWidth = spanHours * HourWidth;
        BuildAxis(AxisHeader, now, spanHours, totalWidth);
        BuildBars(BarsHost, allCopies, now, totalWidth, 84, index => Palette[index % Palette.Length]);
        ScrollToNow(GlobalTimelineScroller);
    }

    /// <summary>时间轴翻转后"现在"在最右，首次加载滚到最右端。</summary>
    private static void ScrollToNow(ScrollViewer scroller)
    {
        scroller.UpdateLayout();

        // 首次构建时 ScrollViewer 可能尚未完成布局，ExtentWidth 仍是旧值，
        // 直接 ChangeView 会滚到最左。等布局真正完成后再定位到最右端。
        void Scroll()
        {
            double max = scroller.ExtentWidth - scroller.ViewportWidth;
            if (max > 0) scroller.ChangeView(max, null, null, false);
        }

        if (scroller.ExtentWidth > scroller.ViewportWidth)
        {
            Scroll();
            return;
        }

        void OnLayoutUpdated(object sender, object e)
        {
            scroller.LayoutUpdated -= OnLayoutUpdated;
            Scroll();
        }
        scroller.LayoutUpdated += OnLayoutUpdated;
    }

    private static int ComputeSpanHours(IEnumerable<BackupTimeEntry> copies, DateTime now)
    {
        int maxHour = 0;
        foreach (BackupTimeEntry copy in copies)
        {
            int hour = (int)Math.Floor((now - copy.Time).TotalHours);
            if (hour > maxHour) maxHour = hour;
        }
        return Math.Max(24, (int)(Math.Ceiling((maxHour + 6) / 12.0) * 12));
    }

    private static void BuildAxis(Canvas host, DateTime now, int spanHours, double totalWidth)
    {
        host.Children.Clear();
        host.Width = totalWidth;

        Brush accent = new SolidColorBrush(Color.FromArgb(255, 0, 120, 212));
        TextBlock nowLabel = new TextBlock { Text = LocalizationService.Instance.Get("现在"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = accent };
        Canvas.SetLeft(nowLabel, Math.Max(0, totalWidth - 44));
        Canvas.SetTop(nowLabel, 50);
        host.Children.Add(nowLabel);

        for (int hour = 0; hour <= spanHours; hour++)
        {
            bool major = hour % 6 == 0;
            double tickHeight = major ? 14 : 6;
            Border tick = new Border
            {
                Width = 1,
                Height = tickHeight,
                Background = new SolidColorBrush(major ? Color.FromArgb(255, 130, 140, 150) : Color.FromArgb(255, 190, 196, 202))
            };
            Canvas.SetLeft(tick, totalWidth - hour * HourWidth);
            Canvas.SetTop(tick, 76 - tickHeight);
            host.Children.Add(tick);

            if (!major) continue;
            DateTime point = now.AddHours(-hour);
            // 镜像原标签位置，使标签跟着刻度一起翻转，两端都不溢出画布
            double oldLeft = Math.Clamp(hour * HourWidth - 34, 0, Math.Max(0, totalWidth - 76));
            double labelLeft = totalWidth - oldLeft - 76;
            TextBlock dateLabel = new TextBlock { Text = point.ToString("yyyy-MM-dd"), FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(255, 110, 118, 126)) };
            Canvas.SetLeft(dateLabel, labelLeft);
            Canvas.SetTop(dateLabel, 2);
            host.Children.Add(dateLabel);
            TextBlock hourLabel = new TextBlock { Text = point.ToString("HH") + LocalizationService.Instance.Get("时"), FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(255, 110, 118, 126)) };
            Canvas.SetLeft(hourLabel, labelLeft);
            Canvas.SetTop(hourLabel, 20);
            host.Children.Add(hourLabel);
        }
    }

    private static void BuildBars(StackPanel host, List<List<BackupTimeEntry>> rows, DateTime now, double totalWidth, double rowHeight, Func<int, Color> colorPicker)
    {
        host.Children.Clear();
        for (int index = 0; index < rows.Count; index++)
        {
            Canvas row = new Canvas { Height = rowHeight, Width = totalWidth, Margin = new Thickness(0, 0, 0, 8) };
            SolidColorBrush brush = new SolidColorBrush(colorPicker(index));
            foreach (ActivitySegment segment in BuildSegments(rows[index], now))
            {
                double width = (segment.EndHour - segment.StartHour + 1) * HourWidth;
                Border bar = new Border
                {
                    Width = width,
                    Height = 36,
                    CornerRadius = new CornerRadius(7),
                    Background = brush
                };
                TextBlock label = new TextBlock
                {
                    Text = segment.Count + " " + LocalizationService.Instance.Get("份"),
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                bar.Child = label;

                DateTime from = now.AddHours(-segment.EndHour);
                DateTime to = now.AddHours(-segment.StartHour);
                ToolTipService.SetToolTip(bar, from.ToString("yyyy-MM-dd HH:mm") + " ~ " + to.ToString("yyyy-MM-dd HH:mm") + " · " + segment.Count + " " + LocalizationService.Instance.Get("份备份"));
                // 镜像：横条左边缘 = 总宽 - 原左边缘 - 条宽；现在贴右，过去向左延伸
                Canvas.SetLeft(bar, totalWidth - segment.StartHour * HourWidth - width);
                Canvas.SetTop(bar, (rowHeight - 36) / 2);
                row.Children.Add(bar);
            }
            host.Children.Add(row);
        }
    }

    private static List<ActivitySegment> BuildSegments(IEnumerable<BackupTimeEntry> copies, DateTime now)
    {
        Dictionary<int, int> buckets = new Dictionary<int, int>();
        foreach (BackupTimeEntry copy in copies)
        {
            int hour = (int)Math.Floor((now - copy.Time).TotalHours);
            if (hour < 0) hour = 0;
            buckets.TryGetValue(hour, out int count);
            buckets[hour] = count + 1;
        }

        List<int> hours = buckets.Keys.OrderBy(h => h).ToList();
        List<ActivitySegment> segments = new List<ActivitySegment>();
        int position = 0;
        while (position < hours.Count)
        {
            int start = hours[position];
            int end = start;
            int count = buckets[start];
            position++;
            while (position < hours.Count && hours[position] == end + 1)
            {
                end = hours[position];
                count += buckets[end];
                position++;
            }
            segments.Add(new ActivitySegment { StartHour = start, EndHour = end, Count = count });
        }
        return segments;
    }

    public void RefreshLocalization()
    {
        if (DetailView.Visibility == Visibility.Visible && _detailTask != null) _ = ShowDetailAsync(_detailTask, false);
        else _ = LoadGlobalTimelineAsync();
    }

    /// <summary>由 MainWindow 的下拉栏调用：全局显示卡片，选中具体任务则显示详情。</summary>
    public void ApplyScope(string scope)
    {
        bool isGlobal = IsGlobalScope(scope);
        if (isGlobal)
        {
            // 任务→首页：仅当来源任务已启用（全局有卡片）才播放返回动画
            bool animate = DetailView.Visibility == Visibility.Visible && _detailTask != null && _detailTask.IsEnabled && !_isFlying;
            ReturnToGlobal(animate);
            if (!animate) _ = LoadGlobalTimelineAsync();
            return;
        }
        BackupTask task = App.Instance.Config.Tasks.FirstOrDefault(t => t.Name == scope);
        if (task == null)
        {
            ReturnToGlobal(false);
            _ = LoadGlobalTimelineAsync();
            return;
        }
        // 首页→任务才播动画；任务→任务（已在详情页）不播。任务必须在全局有卡片（已启用）。
        bool animateEnter = GlobalView.Visibility == Visibility.Visible && task.IsEnabled && !_isFlying;
        _ = ShowDetailAsync(task, animateEnter);
    }

    private async Task ShowDetailAsync(BackupTask task, bool animate)
    {
        try
        {
            Border sourceCard = animate ? FindCard(task) : null;
            Rect sourceRect = sourceCard != null ? GetRelativeBounds(sourceCard, RootGrid) : default;

            _detailTask = task;
            _originCard = sourceCard;

            DetailIconBrush.ImageSource = task.IconSource;
            DetailName.Text = task.Name;
            DetailPath.Text = task.BackupFolderPath;
            DetailFiles.Text = string.Join("、", task.Files.Select(f => Path.GetFileName(f.Path)));

            List<BackupTimeEntry> copies = await App.Instance.GetTaskBackupTimesAsync(task);
            if (_detailTask != task) return;
            DetailCopies.Text = copies.Count.ToString();
            DateTime? last = copies.Count == 0 ? (DateTime?)null : copies.Max(c => c.Time);
            DetailLast.Text = last.HasValue ? last.Value.ToString("yyyy-MM-dd HH:mm") : LocalizationService.Instance.Get("暂无备份");

            if (animate && sourceCard != null && sourceRect.Width > 0)
            {
                DetailView.Visibility = Visibility.Visible;
                DetailView.UpdateLayout();
                DetailView.ChangeView(null, 0, null, true);
                Rect detailRect = GetRelativeBounds(DetailCard, RootGrid);
                if (detailRect.Width > 0)
                {
                    GlobalView.Visibility = Visibility.Collapsed;
                    DetailContent.Opacity = 0;
                    DetailCard.Visibility = Visibility.Collapsed;
                    _isFlying = true;
                    CreateFlyCard(task, sourceRect, detailRect, copies.Count.ToString(), DetailLast.Text, true);
                    StartFly(sourceRect, detailRect, true, () =>
                    {
                        FinishFly();
                        DetailContent.Opacity = 1;
                        DetailCard.Visibility = Visibility.Visible;
                        DetailView.UpdateLayout();
                        BuildFileChart(task, copies);
                        BuildFileTimeline(task, copies);
                    });
                    return;
                }
            }

            GlobalView.Visibility = Visibility.Collapsed;
            DetailView.Visibility = Visibility.Visible;
            DetailContent.Opacity = 1;
            DetailCard.Visibility = Visibility.Visible;
            DetailView.UpdateLayout();
            BuildFileChart(task, copies);
            BuildFileTimeline(task, copies);
        }
        catch (Exception ex)
        {
            AppLogger.Write("详情页渲染失败: " + ex);
        }
    }

    /// <summary>时间轴横向滚动区内：横向滚轮保留横移，纵向滚轮交给外层页面滚动。</summary>
    private void Timeline_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(sender as UIElement);
        if (point.Properties.IsHorizontalMouseWheel) return;

        // 此处不能手动 ChangeView：事件冒泡到外层 ScrollViewer 后它自己会滚一次，
        // 再叠加手动转发就成了双倍速度。只需清除内部 ScrollViewer 可能设置的 Handled，
        // 让纵向滚轮事件正常冒泡到外层，由外层滚且只滚一次。
        e.Handled = false;
    }

    private void Card_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is Border border && border.DataContext is TaskRow row)
        {
            _originCard = border;
            TaskCardClicked?.Invoke(row.Task);
        }
    }

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e) => CardHoverHelper.Enter(sender as Border, true);

    private void Card_PointerExited(object sender, PointerRoutedEventArgs e) => CardHoverHelper.Leave(sender as Border, true);

    private void EditButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskRow row) App.Instance.OpenEditor(row.Task);
    }

    private void EditButton_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // 阻止编辑按钮的点击冒泡到卡片，避免同时打开详情
        e.Handled = true;
    }

    private void DetailEditButton_Click(object sender, RoutedEventArgs e)
    {
        if (_detailTask != null) App.Instance.OpenEditor(_detailTask);
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isFlying) return;
        if (_detailTask == null || DetailView.Visibility != Visibility.Visible)
        {
            RequestGlobalScope?.Invoke();
            return;
        }
        ReturnToGlobal(_detailTask.IsEnabled);
    }

    /// <summary>从详情返回全局：haveCard=true 时播放飞回原卡片的动画，否则直接切换。</summary>
    private void ReturnToGlobal(bool haveCard)
    {
        BackupTask task = _detailTask;
        if (task == null || DetailView.Visibility != Visibility.Visible)
        {
            RequestGlobalScope?.Invoke();
            return;
        }

        if (!haveCard)
        {
            DetailView.Visibility = Visibility.Collapsed;
            GlobalView.Visibility = Visibility.Visible;
            DetailContent.Opacity = 1;
            DetailCard.Visibility = Visibility.Visible;
            _detailTask = null;
            _originCard = null;
            RequestGlobalScope?.Invoke();
            return;
        }

        Rect detailRect = GetRelativeBounds(DetailCard, RootGrid);
        DetailContent.Opacity = 0;
        GlobalView.Visibility = Visibility.Visible;
        RootGrid.UpdateLayout();

        Border target = FindCard(task);
        if (target == null || detailRect.Width <= 0)
        {
            DetailView.Visibility = Visibility.Collapsed;
            DetailContent.Opacity = 1;
            _detailTask = null;
            _originCard = null;
            RequestGlobalScope?.Invoke();
            return;
        }

        Rect homeRect = GetRelativeBounds(target, RootGrid);
        target.Opacity = 0;
        DetailView.Visibility = Visibility.Collapsed;
        _isFlying = true;
        CreateFlyCard(task, homeRect, detailRect, DetailCopies.Text, DetailLast.Text, false);
        StartFly(detailRect, homeRect, false, () =>
        {
            target.Opacity = 1;
            FinishFly();
            DetailContent.Opacity = 1;
            DetailCard.Visibility = Visibility.Visible;
            _detailTask = null;
            _originCard = null;
            RequestGlobalScope?.Invoke();
        });
    }

    private static Rect GetRelativeBounds(FrameworkElement element, UIElement relativeTo)
    {
        GeneralTransform transform = element.TransformToVisual(relativeTo);
        Point point = transform.TransformPoint(new Point(0, 0));
        return new Rect((float)point.X, (float)point.Y, (float)element.ActualWidth, (float)element.ActualHeight);
    }

    private Border FindCard(BackupTask task)
    {
        if (_originCard != null && _originCard.DataContext is TaskRow origin && origin.Task == task) return _originCard;
        for (int i = 0; i < TaskCards.Items.Count; i++)
        {
            if (TaskCards.ContainerFromIndex(i) is UIElement container)
            {
                Border found = FindCardBorder(container, task);
                if (found != null) return found;
            }
        }
        return null;
    }

    private static Border FindCardBorder(DependencyObject node, BackupTask task)
    {
        if (node is Border border && border.DataContext is TaskRow row && row.Task == task) return border;
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            Border found = FindCardBorder(VisualTreeHelper.GetChild(node, i), task);
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>飞行卡片：单一元素结构，位置/尺寸/图标/字号各自做真实属性动画，不做整卡位图缩放。</summary>
    private void CreateFlyCard(BackupTask task, Rect homeRect, Rect detailRect, string copiesText, string lastText, bool forward)
    {
        Brush cardBg = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Brush ?? new SolidColorBrush(Color.FromArgb(255, 243, 243, 243));
        Brush cardBorder = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Brush ?? new SolidColorBrush(Color.FromArgb(255, 220, 220, 220));
        Brush secondary = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush ?? new SolidColorBrush(Color.FromArgb(255, 100, 100, 100));
        Brush primary = Application.Current.Resources["TextFillColorPrimaryBrush"] as Brush ?? new SolidColorBrush(Color.FromArgb(255, 20, 20, 20));

        // 图标等比填充，尺寸动画时按新边界重新绘制，不会被拉变形
        // 用 Rectangle 的 RadiusX/RadiusY 承载圆角，这两个是 double 属性，Storyboard 可直接驱动
        double initialRadius = forward ? HomeIconRadius : DetailIconRadius;
        _flyIcon = new Microsoft.UI.Xaml.Shapes.Rectangle
        {
            Width = 56,
            Height = 56,
            RadiusX = initialRadius,
            RadiusY = initialRadius,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = new ImageBrush { ImageSource = task.IconSource, Stretch = Stretch.UniformToFill }
        };
        Grid.SetColumn(_flyIcon, 0);

        // 图标与文字的间距单独成列：主页 14、详情 24，动画两端各自贴合真实卡片
        _flyGap = new Border { Width = 14 };
        Grid.SetColumn(_flyGap, 1);

        // 字号动画让文字真实重排，不靠缩放放大位图
        _flyName = new TextBlock
        {
            Text = task.Name,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = primary,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        // 信息区高度与标题间距都随动画变化，使文本块总高在两端精确等于真实卡片
        _flyHomeInfo = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        _flyHomeInfo.Children.Add(new TextBlock { Text = LocalizationService.Instance.Get("最近 ") + lastText, FontSize = 12, Foreground = secondary });
        _flyHomeInfo.Children.Add(new TextBlock { Text = copiesText + " " + LocalizationService.Instance.Get("份副本"), FontSize = 12, Foreground = secondary });

        _flyDetailInfo = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        _flyDetailInfo.Children.Add(new TextBlock { Text = LocalizationService.Instance.Get("备份目录：") + task.BackupFolderPath, FontSize = 13, Foreground = secondary, TextTrimming = TextTrimming.CharacterEllipsis });
        _flyDetailInfo.Children.Add(new TextBlock { Text = LocalizationService.Instance.Get("存档文件：") + string.Join("、", task.Files.Select(f => Path.GetFileName(f.Path))), FontSize = 13, Foreground = secondary, TextTrimming = TextTrimming.CharacterEllipsis });
        _flyDetailInfo.Children.Add(new TextBlock { Text = LocalizationService.Instance.Get("副本数：") + copiesText + "  " + LocalizationService.Instance.Get("最近备份：") + lastText, FontSize = 13, Foreground = secondary, TextTrimming = TextTrimming.CharacterEllipsis });

        Grid infoStack = new Grid();
        infoStack.Children.Add(_flyHomeInfo);
        infoStack.Children.Add(_flyDetailInfo);

        // 主页信息 2 行约 35px、详情信息 3 行约 67px，高度随动画变化
        _flyInfoHost = new Border { Child = infoStack, Height = forward ? 35 : 67 };
        // 标题与信息间距：主页卡片 Spacing=3、详情卡片 Spacing=8
        _flyTextGap = new Border { Height = forward ? 3 : 8 };

        StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_flyName);
        text.Children.Add(_flyTextGap);
        text.Children.Add(_flyInfoHost);
        Grid.SetColumn(text, 2);

        // 内容整体做位移补偿飞行卡片与真实卡片的 Padding 差，只平移不缩放
        _flyContentTransform = new TranslateTransform();
        Grid content = new Grid { RenderTransform = _flyContentTransform };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(_flyIcon);
        content.Children.Add(_flyGap);
        content.Children.Add(text);

        // 编辑按钮：content 的 translateX 为对齐左侧图标会带动右侧按钮反向偏移，用独立 transform 抵消
        _flyEditTransform = new TranslateTransform();
        _flyEditIcon = new FontIcon { Glyph = "\uE70F", FontSize = forward ? 15 : 18 };
        _flyEdit = new Button
        {
            Width = forward ? 32 : 40,
            Height = forward ? 32 : 40,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            RenderTransform = _flyEditTransform,
            Content = _flyEditIcon
        };
        Grid.SetColumn(_flyEdit, 3);
        content.Children.Add(_flyEdit);

        _flyShell = new Border
        {
            Width = homeRect.Width,
            Height = homeRect.Height,
            Padding = new Thickness(FlyPadding),
            Background = cardBg,
            BorderBrush = cardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = content,
            IsHitTestVisible = false
        };

        FlyCanvas.Children.Clear();
        FlyCanvas.Children.Add(_flyShell);
        FlyCanvas.Visibility = Visibility.Visible;
    }

    private void StartFly(Rect from, Rect to, bool forward, Action onDone)
    {
        Rect detailRect = forward ? to : from;
        Rect homeRect = forward ? from : to;
        double startX = forward ? homeRect.X : detailRect.X;
        double startY = forward ? homeRect.Y : detailRect.Y;
        double endX = forward ? detailRect.X : homeRect.X;
        double endY = forward ? detailRect.Y : homeRect.Y;
        double startIcon = forward ? 56 : 120;
        double endIcon = forward ? 120 : 56;
        double startRadius = forward ? HomeIconRadius : DetailIconRadius;
        double endRadius = forward ? DetailIconRadius : HomeIconRadius;
        double startFont = forward ? 14 : 24;
        double endFont = forward ? 24 : 14;
        // 飞行卡片 Padding=14，主页 12、详情 24；内容整体平移差值，切换回真实卡片时图标不跳
        double startShift = forward ? HomePadding - FlyPadding : DetailPadding - FlyPadding;
        double endShift = forward ? DetailPadding - FlyPadding : HomePadding - FlyPadding;
        double startGap = forward ? 14 : 24;
        double endGap = forward ? 24 : 14;
        double startTextGap = forward ? 3 : 8;
        double endTextGap = forward ? 8 : 3;
        double startInfoHeight = forward ? 35 : 67;
        double endInfoHeight = forward ? 67 : 35;
        double startEditSize = forward ? 32 : 40;
        double endEditSize = forward ? 40 : 32;
        double startEditFont = forward ? 15 : 18;
        double endEditFont = forward ? 18 : 15;
        // content 整体平移使左图标对齐，右侧按钮因此反向偏移 2 倍位移，用 -2*shift 抵消
        double startEditShift = -2 * startShift;
        double endEditShift = -2 * endShift;

        _flyContentTransform.X = startShift;
        _flyGap.Width = startGap;
        _flyTextGap.Height = startTextGap;
        _flyInfoHost.Height = startInfoHeight;
        _flyEditTransform.X = startEditShift;
        _flyEdit.Width = startEditSize;
        _flyEdit.Height = startEditSize;
        _flyEditIcon.FontSize = startEditFont;
        _flyShell.Width = forward ? homeRect.Width : detailRect.Width;
        _flyShell.Height = forward ? homeRect.Height : detailRect.Height;
        Canvas.SetLeft(_flyShell, startX);
        Canvas.SetTop(_flyShell, startY);
        _flyIcon.Width = startIcon;
        _flyIcon.Height = startIcon;
        _flyIcon.RadiusX = startRadius;
        _flyIcon.RadiusY = startRadius;
        _flyName.FontSize = startFont;
        _flyHomeInfo.Opacity = forward ? 1 : 0;
        _flyDetailInfo.Opacity = forward ? 0 : 1;

        Storyboard storyboard = new Storyboard();
        TimeSpan flyTime = TimeSpan.FromMilliseconds(FlyDurationMs);
        Duration duration = new Duration(flyTime);
        CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        // 位置走二次贝塞尔弧线，速度用缓入缓出；控制点取中点上方，形成自然的抛弧
        double distance = Math.Sqrt((endX - startX) * (endX - startX) + (endY - startY) * (endY - startY));
        double arc = Math.Min(distance * 0.2, 90);
        double controlX = (startX + endX) / 2 + arc * 0.35;
        double controlY = (startY + endY) / 2 - arc;
        AddFlyPathAnimation(storyboard, _flyShell, "(Canvas.Left)", startX, endX, controlX, flyTime);
        AddFlyPathAnimation(storyboard, _flyShell, "(Canvas.Top)", startY, endY, controlY, flyTime);
        AddFlyAnimation(storyboard, _flyShell, "Width", forward ? homeRect.Width : detailRect.Width, forward ? detailRect.Width : homeRect.Width, duration, ease);
        AddFlyAnimation(storyboard, _flyShell, "Height", forward ? homeRect.Height : detailRect.Height, forward ? detailRect.Height : homeRect.Height, duration, ease);
        AddFlyAnimation(storyboard, _flyIcon, "Width", startIcon, endIcon, duration, ease);
        AddFlyAnimation(storyboard, _flyIcon, "Height", startIcon, endIcon, duration, ease);
        AddFlyAnimation(storyboard, _flyIcon, "RadiusX", startRadius, endRadius, duration, ease);
        AddFlyAnimation(storyboard, _flyIcon, "RadiusY", startRadius, endRadius, duration, ease);
        AddFlyAnimation(storyboard, _flyName, "FontSize", startFont, endFont, duration, ease);
        AddFlyAnimation(storyboard, _flyContentTransform, "X", startShift, endShift, duration, ease);
        AddFlyAnimation(storyboard, _flyGap, "Width", startGap, endGap, duration, ease);
        AddFlyAnimation(storyboard, _flyTextGap, "Height", startTextGap, endTextGap, duration, ease);
        AddFlyAnimation(storyboard, _flyInfoHost, "Height", startInfoHeight, endInfoHeight, duration, ease);
        AddFlyAnimation(storyboard, _flyEdit, "Width", startEditSize, endEditSize, duration, ease);
        AddFlyAnimation(storyboard, _flyEdit, "Height", startEditSize, endEditSize, duration, ease);
        AddFlyAnimation(storyboard, _flyEditIcon, "FontSize", startEditFont, endEditFont, duration, ease);
        AddFlyAnimation(storyboard, _flyEditTransform, "X", startEditShift, endEditShift, duration, ease);

        Duration crossDuration = new Duration(TimeSpan.FromMilliseconds(110));
        TimeSpan crossBegin = TimeSpan.FromMilliseconds(75);
        AddFlyAnimation(storyboard, _flyHomeInfo, "(UIElement.Opacity)", forward ? 1 : 0, forward ? 0 : 1, crossDuration, null, crossBegin);
        AddFlyAnimation(storyboard, _flyDetailInfo, "(UIElement.Opacity)", forward ? 0 : 1, forward ? 1 : 0, crossDuration, null, crossBegin);

        storyboard.Completed += (_, _) =>
        {
            onDone?.Invoke();
        };
        storyboard.Begin();
    }

    /// <summary>二次贝塞尔路径动画：按缓入缓出时间采样，位置沿弧线运动。</summary>
    private static void AddFlyPathAnimation(Storyboard storyboard, DependencyObject target, string path, double start, double end, double control, TimeSpan duration)
    {
        DoubleAnimationUsingKeyFrames animation = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = true };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, path);

        const int steps = 24;
        for (int i = 0; i <= steps; i++)
        {
            double progress = EaseInOut((double)i / steps);
            double inverse = 1 - progress;
            double value = inverse * inverse * start + 2 * inverse * progress * control + progress * progress * end;
            TimeSpan keyTime = TimeSpan.FromTicks((long)(duration.Ticks * i / steps));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(keyTime), Value = value });
        }
        storyboard.Children.Add(animation);
    }

    private static double EaseInOut(double t)
    {
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    private static void AddFlyAnimation(Storyboard storyboard, DependencyObject target, string path, double from, double to, Duration duration, EasingFunctionBase ease, TimeSpan? beginTime = null)
    {
        // Width/Height/FontSize/Canvas.Left 都是依赖属性，必须显式允许依赖动画才会生效
        DoubleAnimation animation = new DoubleAnimation { From = from, To = to, Duration = duration, EnableDependentAnimation = true };
        if (ease != null) animation.EasingFunction = ease;
        if (beginTime.HasValue) animation.BeginTime = beginTime.Value;
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, path);
        storyboard.Children.Add(animation);
    }

    private void FinishFly()
    {
        FlyCanvas.Visibility = Visibility.Collapsed;
        FlyCanvas.Children.Clear();
        _flyShell = null;
        _flyContentTransform = null;
        _flyIcon = null;
        _flyGap = null;
        _flyName = null;
        _flyTextGap = null;
        _flyInfoHost = null;
        _flyHomeInfo = null;
        _flyDetailInfo = null;
        _flyEdit = null;
        _flyEditIcon = null;
        _flyEditTransform = null;
        _isFlying = false;
    }

    private static Brush HexBrush(string hex)
    {
        hex = hex.TrimStart('#');
        byte r = Convert.ToByte(hex.Substring(0, 2), 16);
        byte g = Convert.ToByte(hex.Substring(2, 2), 16);
        byte b = Convert.ToByte(hex.Substring(4, 2), 16);
        return new SolidColorBrush(Color.FromArgb(255, r, g, b));
    }

    /// <summary>柱状图：每个存档文件的副本数量。</summary>
    private void BuildFileChart(BackupTask task, List<BackupTimeEntry> copies)
    {
        FileChartHost.Children.Clear();
        List<string> fileNames = task.Files.Select(f => Path.GetFileName(f.Path)).ToList();
        if (fileNames.Count == 0) return;

        double[] counts = fileNames
            .Select(name => (double)copies.Count(c => c.SourceFileName == name))
            .ToArray();

        ChartSamples fileSamples = new ChartSamples { ItemsSource = fileNames };
        ChartSamples countSamples = new ChartSamples { ItemsSource = counts };

        CategoryAxis xAxis = new CategoryAxis { Label = LocalizationService.Instance.Get("存档文件") };
        LinearAxis yAxis = new LinearAxis { Label = LocalizationService.Instance.Get("副本数"), GridLines = GridLines.Major, Minimum = 0 };

        Chart chart = new Chart { Height = 300, ShowLegend = false };
        chart.Data.Add(fileSamples);
        chart.Data.Add(countSamples);
        chart.Axes.Add(xAxis);
        chart.Axes.Add(yAxis);
        chart.Series.Add(new BarSeries
        {
            Title = LocalizationService.Instance.Get("副本数"),
            Fill = HexBrush("#0078D4"),
            Orientation = BarOrientation.Vertical,
            ShowDataLabels = true,
            XAxis = xAxis,
            XValues = fileSamples,
            YAxis = yAxis,
            YValues = countSamples
        });
        FileChartHost.Children.Add(chart);
    }

    /// <summary>时间轴：每个存档文件一行，横条为该文件的备份活跃时间段。</summary>
    private void BuildFileTimeline(BackupTask task, List<BackupTimeEntry> copies)
    {
        FileTimelineLabels.Children.Clear();
        FileBarsHost.Children.Clear();
        if (copies.Count == 0) return;

        DateTime now = DateTime.Now;
        int spanHours = ComputeSpanHours(copies, now);
        double totalWidth = spanHours * HourWidth;
        BuildAxis(FileAxisHeader, now, spanHours, totalWidth);

        List<List<BackupTimeEntry>> rows = new List<List<BackupTimeEntry>>();
        foreach (SourceFileEntry file in task.Files)
        {
            string fileName = Path.GetFileName(file.Path);
            rows.Add(copies.Where(c => c.SourceFileName == fileName).ToList());
            Border label = new Border { Height = 84, Margin = new Thickness(0, 0, 12, 8), Padding = new Thickness(12, 0, 0, 0) };
            TextBlock text = new TextBlock
            {
                Text = fileName,
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 60, 66, 72)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.Child = text;
            FileTimelineLabels.Children.Add(label);
        }
        BuildBars(FileBarsHost, rows, now, totalWidth, 84, index => Palette[index % Palette.Length]);
        ScrollToNow(FileTimelineScroller);
    }
}
