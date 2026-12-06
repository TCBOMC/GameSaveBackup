using System;
using System.Collections.Generic;
using System.ComponentModel;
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
using Windows.Storage;
using Windows.System;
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

    /// <summary>
    /// 时间轴布局：按 6h 切块，含"现在"的首块强制保留，连续无活动的块合并成省略区并压缩成固定宽度，
    /// 对外提供 hour→x 的非线性映射与省略区折线位置。主页与详情页时间轴共用。
    /// </summary>
    private sealed class TimelineLayout
    {
        // 省略区压缩后的宽度必须大于 6h 主刻度的标签宽度（76），否则两端日期标签会重叠
        private const double GapWidth = 88;
        private readonly List<(int startHour, int endHour, double startX, double endX, bool isGap)> _runs;

        public double TotalWidth { get; }
        public IReadOnlyList<(double startX, double endX)> Gaps { get; }

        public TimelineLayout(int spanHours, HashSet<int> activeHours)
        {
            int blockCount = Math.Max(1, spanHours / 6);
            bool[] omit = new bool[blockCount];
            for (int b = 1; b < blockCount; b++)
            {
                bool hasActivity = false;
                for (int h = b * 6; h < b * 6 + 6; h++)
                {
                    if (activeHours.Contains(h)) { hasActivity = true; break; }
                }
                omit[b] = !hasActivity;
            }

            List<(int start, int end, bool gap)> logical = new List<(int, int, bool)>();
            for (int b = 0; b < blockCount;)
            {
                bool gap = omit[b];
                int end = b;
                while (end + 1 < blockCount && omit[end + 1] == gap) end++;
                logical.Add((b * 6, (end + 1) * 6, gap));
                b = end + 1;
            }

            double rawWidth = spanHours * HourWidth;
            double cursor = rawWidth;
            List<(int, int, double, double, bool)> runs = new List<(int, int, double, double, bool)>();
            List<(double, double)> gaps = new List<(double, double)>();
            foreach ((int start, int end, bool gap) in logical)
            {
                double width = gap ? GapWidth : (end - start) * HourWidth;
                double startX = cursor;
                double endX = cursor - width;
                runs.Add((start, end, startX, endX, gap));
                if (gap) gaps.Add((endX, startX));
                cursor = endX;
            }

            double offset = cursor;
            _runs = runs.Select(r => (r.Item1, r.Item2, r.Item3 - offset, r.Item4 - offset, r.Item5)).ToList();
            Gaps = gaps.Select(g => (g.Item1 - offset, g.Item2 - offset)).ToList();
            TotalWidth = rawWidth - offset;
        }

        public double HourToX(int hour) => HourToX((double)hour);

        /// <summary>精确到秒的时间→x：小时数用 double 保留小数部分，在同一 run 内线性插值，折叠区按端点处理。</summary>
        public double HourToX(double hours)
        {
            if (hours < 0) hours = 0;
            foreach ((int startHour, int endHour, double startX, double endX, bool isGap) in _runs)
            {
                if (hours < startHour || hours > endHour) continue;
                double span = endHour - startHour;
                return span <= 0 ? startX : startX - (hours - startHour) * (startX - endX) / span;
            }
            return TotalWidth;
        }

        /// <summary>x→小时数的反向映射，用于点击横条时定位最近副本；折叠区按其端点小时线性反推。</summary>
        public double XToHour(double x)
        {
            foreach ((int startHour, int endHour, double startX, double endX, bool isGap) in _runs)
            {
                if (x < endX || x > startX) continue;
                double spanX = startX - endX;
                double spanHours = endHour - startHour;
                return spanX <= 0 || spanHours <= 0 ? startHour : startHour + (startX - x) * spanHours / spanX;
            }
            return 0;
        }

        public bool IsGapInterior(int hour)
        {
            foreach ((int startHour, int endHour, double startX, double endX, bool isGap) in _runs)
            {
                if (isGap && hour > startHour && hour < endHour) return true;
            }
            return false;
        }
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

    private sealed class RestoreCopyChoice
    {
        public string DisplayText { get; set; }
        public string BackupFileName { get; set; }
        public DateTime Time { get; set; }
    }

    private sealed class RestoreFileRow : INotifyPropertyChanged
    {
        private RestoreCopyChoice _selectedCopy;
        public string FileName { get; set; }
        public string SourcePath { get; set; }
        public string BackupFolderPath { get; set; }
        public List<RestoreCopyChoice> Copies { get; set; } = new List<RestoreCopyChoice>();
        public RestoreCopyChoice SelectedCopy
        {
            get => _selectedCopy;
            set
            {
                if (_selectedCopy == value) return;
                _selectedCopy = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedCopy)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SizeText)));
            }
        }
        public string SizeText
        {
            get
            {
                string text = Copies.Count + " " + LocalizationService.Instance.Get("个副本");
                if (SelectedCopy == null || string.IsNullOrWhiteSpace(BackupFolderPath)) return text;
                string path = Path.Combine(BackupPaths.GetBackupDirectory(BackupFolderPath, SourcePath), SelectedCopy.BackupFileName);
                try
                {
                    long length = new FileInfo(path).Length;
                    return FormatSize(length) + " · " + text;
                }
                catch
                {
                    return text;
                }
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public event Action<BackupTask> TaskCardClicked;
    public event Action RequestGlobalScope;

    private BackupTask _detailTask;
    private DateTime _detailTimelineNow;
    private TimelineLayout _detailTimelineLayout;
    private readonly List<string> _detailTimelineFileNames = new List<string>();

    public HomePage()
    {
        InitializeComponent();
        App.Instance.TaskChanged += OnTaskChanged;
        GlobalTimelineScroller.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Timeline_PointerWheelChanged), true);
        FileTimelineScroller.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Timeline_PointerWheelChanged), true);
        _ = LoadGlobalTimelineAsync();
    }

    private void OnTaskChanged(BackupTask task)
    {
        if (_detailTask == task)
        {
            DetailIconBrush.ImageSource = task.IconSource;
            DetailName.Text = task.Name;
        }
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
        IEnumerable<BackupTimeEntry> everyCopy = allCopies.SelectMany(c => c);
        int spanHours = ComputeSpanHours(everyCopy, now);
        TimelineLayout layout = new TimelineLayout(spanHours, CollectActiveHours(everyCopy, now));
        BuildAxis(AxisHeader, now, spanHours, layout);
        BuildBars(BarsHost, allCopies, now, layout, 84, index => Palette[index % Palette.Length]);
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
        // 轴只延伸到包含最早副本的那个 6h 块的左边界：该块内必有活动，更早的空块不再纳入跨度
        return Math.Max(6, (maxHour / 6 + 1) * 6);
    }

    /// <summary>把副本时间换算成距现在的整点小时集合，供时间轴判断哪些 6h 块有活动。</summary>
    private static HashSet<int> CollectActiveHours(IEnumerable<BackupTimeEntry> copies, DateTime now)
    {
        HashSet<int> hours = new HashSet<int>();
        foreach (BackupTimeEntry copy in copies)
        {
            int hour = (int)Math.Floor((now - copy.Time).TotalHours);
            if (hour < 0) hour = 0;
            hours.Add(hour);
        }
        return hours;
    }

    private static void BuildAxis(Canvas host, DateTime now, int spanHours, TimelineLayout layout)
    {
        host.Children.Clear();
        double totalWidth = layout.TotalWidth;
        host.Width = totalWidth;

        Brush accent = new SolidColorBrush(Color.FromArgb(255, 0, 120, 212));
        TextBlock nowLabel = new TextBlock { Text = LocalizationService.Instance.Get("现在"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = accent, Width = 100, TextAlignment = Microsoft.UI.Xaml.TextAlignment.Right };
        Canvas.SetLeft(nowLabel, totalWidth - 100);
        Canvas.SetTop(nowLabel, 50);
        host.Children.Add(nowLabel);

        for (int hour = 0; hour <= spanHours; hour++)
        {
            if (layout.IsGapInterior(hour)) continue;
            bool major = hour % 6 == 0;
            double tickHeight = major ? 14 : 6;
            Border tick = new Border
            {
                Width = 1,
                Height = tickHeight,
                Background = new SolidColorBrush(major ? Color.FromArgb(255, 130, 140, 150) : Color.FromArgb(255, 190, 196, 202))
            };
            double x = layout.HourToX(hour);
            Canvas.SetLeft(tick, x);
            Canvas.SetTop(tick, 76 - tickHeight);
            host.Children.Add(tick);

            if (!major) continue;
            DateTime point = now.AddHours(-hour);
            // 镜像原标签位置，使标签跟着刻度一起翻转，两端都不溢出画布
            double distRight = totalWidth - x;
            double oldLeft = Math.Clamp(distRight - 34, 0, Math.Max(0, totalWidth - 76));
            double labelLeft = totalWidth - oldLeft - 76;
            TextBlock dateLabel = new TextBlock { Text = point.ToString("yyyy-MM-dd"), FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(255, 110, 118, 126)) };
            if (hour == 0) { dateLabel.Width = 100; dateLabel.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Right; }
            Canvas.SetLeft(dateLabel, hour == 0 ? totalWidth - 100 : labelLeft);
            Canvas.SetTop(dateLabel, 2);
            host.Children.Add(dateLabel);
            TextBlock hourLabel = new TextBlock { Text = point.ToString("HH") + LocalizationService.Instance.Get("时"), FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(255, 110, 118, 126)) };
            if (hour == 0) { hourLabel.Width = 100; hourLabel.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Right; }
            Canvas.SetLeft(hourLabel, hour == 0 ? totalWidth - 100 : labelLeft);
            Canvas.SetTop(hourLabel, 20);
            host.Children.Add(hourLabel);
        }

        Brush breakBrush = new SolidColorBrush(Color.FromArgb(255, 130, 140, 150));
        foreach ((double startX, double endX) in layout.Gaps)
        {
            double cx = (startX + endX) / 2;
            // 断点标记：两条平行斜线各穿过一条向外延伸的水平线，斜线底端 y=76 与大刻度下边缘对齐
            Microsoft.UI.Xaml.Shapes.Line[] marks =
            {
                new Microsoft.UI.Xaml.Shapes.Line { X1 = cx - 9, Y1 = 76, X2 = cx - 1, Y2 = 62, Stroke = breakBrush, StrokeThickness = 1.5 },
                new Microsoft.UI.Xaml.Shapes.Line { X1 = cx - 21, Y1 = 69, X2 = cx - 5, Y2 = 69, Stroke = breakBrush, StrokeThickness = 1.5 },
                new Microsoft.UI.Xaml.Shapes.Line { X1 = cx + 1, Y1 = 76, X2 = cx + 9, Y2 = 62, Stroke = breakBrush, StrokeThickness = 1.5 },
                new Microsoft.UI.Xaml.Shapes.Line { X1 = cx + 5, Y1 = 69, X2 = cx + 21, Y2 = 69, Stroke = breakBrush, StrokeThickness = 1.5 },
            };
            foreach (Microsoft.UI.Xaml.Shapes.Line mark in marks) host.Children.Add(mark);
        }
    }

    private static void BuildBars(StackPanel host, List<List<BackupTimeEntry>> rows, DateTime now, TimelineLayout layout, double rowHeight, Func<int, Color> colorPicker, Action<int, double> barClicked = null)
    {
        host.Children.Clear();
        double totalWidth = layout.TotalWidth;
        for (int index = 0; index < rows.Count; index++)
        {
            Canvas row = new Canvas { Height = rowHeight, Width = totalWidth, Margin = new Thickness(0, 0, 0, 8) };
            SolidColorBrush brush = new SolidColorBrush(colorPicker(index));
            foreach (ActivitySegment segment in BuildSegments(rows[index], now))
            {
                // 横条右边界在 StartHour 刻度、左边界在 EndHour+1 刻度；用映射换算，含省略区时自动缩窄
                double right = layout.HourToX(segment.StartHour);
                double left = layout.HourToX(segment.EndHour + 1);
                double width = Math.Max(HourWidth, right - left);
                Border bar = new Border
                {
                    Width = width,
                    Height = 32,
                    CornerRadius = new CornerRadius(7),
                    Background = brush
                };
                TextBlock label = new TextBlock
                {
                    Text = segment.Count + " " + LocalizationService.Instance.Get("份"),
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                bar.Child = label;

                DateTime from = now.AddHours(-segment.EndHour);
                DateTime to = now.AddHours(-segment.StartHour);
                ToolTipService.SetToolTip(bar, from.ToString("yyyy-MM-dd HH:mm") + " ~ " + to.ToString("yyyy-MM-dd HH:mm") + " · " + segment.Count + " " + LocalizationService.Instance.Get("份备份"));
                if (barClicked != null)
                {
                    int rowIndex = index;
                    bar.Tapped += (s, e) => barClicked(rowIndex, e.GetPosition(row).X);
                }
                Canvas.SetLeft(bar, left);
                Canvas.SetTop(bar, (rowHeight - 32) / 2);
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

    /// <summary>在指定文件行画选中副本的时间竖条：白色、细、两端圆润、带阴影，每行只保留一个。</summary>
    private static void SetSelectionMarker(Canvas row, DateTime? time, DateTime now, TimelineLayout layout, double rowHeight)
    {
        const string markerTag = "SelectionMarker";
        for (int i = row.Children.Count - 1; i >= 0; i--)
        {
            if (row.Children[i] is FrameworkElement element && Equals(element.Tag, markerTag)) row.Children.RemoveAt(i);
        }
        if (!time.HasValue) return;

        double x = layout.HourToX((now - time.Value).TotalHours);
        const double markerWidth = 4;
        const double markerHeight = 42;
        double markerTop = (rowHeight - markerHeight) / 2;

        // 三层半透明黑由外向内叠加，形成四周均匀的柔和阴影
        (double width, double height, byte alpha)[] shadowLayers =
        {
            (12, 50, 18),
            (9, 46, 32),
            (6, 44, 55)
        };
        foreach ((double width, double height, byte alpha) in shadowLayers)
        {
            Border shadow = new Border
            {
                Tag = markerTag,
                Width = width,
                Height = height,
                CornerRadius = new CornerRadius(width / 2),
                Background = new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0)),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(shadow, x - width / 2);
            Canvas.SetTop(shadow, markerTop + (markerHeight - height) / 2);
            row.Children.Add(shadow);
        }

        Border marker = new Border
        {
            Tag = markerTag,
            Width = markerWidth,
            Height = markerHeight,
            CornerRadius = new CornerRadius(markerWidth / 2),
            Background = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(marker, x - markerWidth / 2);
        Canvas.SetTop(marker, markerTop);
        row.Children.Add(marker);
    }

    /// <summary>下拉框切换副本时，只更新对应文件行的竖条。</summary>
    private void RestoreRow_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RestoreFileRow.SelectedCopy) || sender is not RestoreFileRow row) return;
        if (_detailTimelineLayout == null) return;
        int index = _detailTimelineFileNames.IndexOf(row.FileName);
        if (index < 0 || index >= FileBarsHost.Children.Count) return;
        if (FileBarsHost.Children[index] is not Canvas canvas) return;
        SetSelectionMarker(canvas, row.SelectedCopy?.Time, _detailTimelineNow, _detailTimelineLayout, 84);
    }

    /// <summary>点击文件时间轴横条：定位到该文件时间最接近点击位置的副本并设为选中。</summary>
    private void FileBar_Clicked(int rowIndex, double clickX)
    {
        if (_detailTimelineLayout == null || rowIndex < 0 || rowIndex >= _detailTimelineFileNames.Count) return;
        if (RestoreRows.ItemsSource is not List<RestoreFileRow> restoreRows) return;
        string fileName = _detailTimelineFileNames[rowIndex];
        RestoreFileRow row = restoreRows.FirstOrDefault(r => r.FileName == fileName);
        if (row == null || row.Copies.Count == 0) return;

        double hours = Math.Max(0, _detailTimelineLayout.XToHour(clickX));
        DateTime target = _detailTimelineNow.AddHours(-hours);
        RestoreCopyChoice nearest = row.Copies.OrderBy(c => Math.Abs((c.Time - target).TotalSeconds)).First();
        row.SelectedCopy = nearest;
    }

    /// <summary>进入详情页时按当前每个文件的选中副本批量画出竖条。</summary>
    private void ApplySelectionMarkers()
    {
        if (_detailTimelineLayout == null || RestoreRows.ItemsSource is not List<RestoreFileRow> restoreRows) return;
        foreach (RestoreFileRow row in restoreRows)
        {
            int index = _detailTimelineFileNames.IndexOf(row.FileName);
            if (index < 0 || index >= FileBarsHost.Children.Count) continue;
            if (FileBarsHost.Children[index] is not Canvas canvas) continue;
            SetSelectionMarker(canvas, row.SelectedCopy?.Time, _detailTimelineNow, _detailTimelineLayout, 84);
        }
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
                        BuildRestoreRows(task, copies);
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
            BuildRestoreRows(task, copies);
            BuildFileChart(task, copies);
            BuildFileTimeline(task, copies);
        }
        catch (Exception ex)
        {
            AppLogger.Write("详情页渲染失败: " + ex);
        }
    }

    /// <summary>详情卡片里的副本选择区：每个存档文件一行，下拉框列出该文件所有副本（最新在前）。</summary>
    private void BuildRestoreRows(BackupTask task, List<BackupTimeEntry> copies)
    {
        RestoreRows.ItemsSource = null;
        List<RestoreFileRow> rows = new List<RestoreFileRow>();
        foreach (SourceFileEntry file in task.Files)
        {
            string fileName = Path.GetFileName(file.Path);
            List<BackupTimeEntry> fileCopies = copies
                .Where(c => c.SourceFileName == fileName)
                .OrderByDescending(c => c.Time)
                .ToList();
            if (fileCopies.Count == 0) continue;

            List<RestoreCopyChoice> choices = new List<RestoreCopyChoice>();
            for (int i = 0; i < fileCopies.Count; i++)
            {
                BackupTimeEntry entry = fileCopies[i];
                string label = entry.Time.ToString("yyyy-MM-dd HH:mm");
                if (i == 0) label += " " + LocalizationService.Instance.Get("（最新）");
                choices.Add(new RestoreCopyChoice { DisplayText = label, BackupFileName = entry.FileName, Time = entry.Time });
            }
            RestoreFileRow row = new RestoreFileRow
            {
                FileName = fileName,
                SourcePath = file.Path,
                BackupFolderPath = task.BackupFolderPath,
                Copies = choices,
                SelectedCopy = choices[0]
            };
            row.PropertyChanged += RestoreRow_PropertyChanged;
            rows.Add(row);
        }
        RestoreRows.ItemsSource = rows;
        RestoreEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
    }

    private async void CopyChoice_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RestoreFileRow row || row.SelectedCopy == null) return;
        bool ok = await ClipboardCopyService.CopySpecificAsync(row.BackupFolderPath, row.FileName, row.SelectedCopy.BackupFileName);
        LocalizationService loc = LocalizationService.Instance;
        string message = ok
            ? string.Format(loc.Get("已复制 {0} 的 {1} 副本到剪贴板"), row.FileName, row.SelectedCopy.DisplayText)
            : loc.Get("没有找到可复制的副本");
        ContentDialog dialog = new ContentDialog
        {
            Title = loc.Get("复制副本"),
            Content = message,
            CloseButtonText = loc.Get("确定"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private async void DeleteChoice_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RestoreFileRow row || row.SelectedCopy == null || _detailTask == null) return;
        LocalizationService loc = LocalizationService.Instance;
        ContentDialog confirm = new ContentDialog
        {
            Title = loc.Get("删除副本"),
            Content = string.Format(loc.Get("确定删除 {0} 的 {1} 副本吗？此操作不可撤销"), row.FileName, row.SelectedCopy.DisplayText),
            PrimaryButtonText = loc.Get("删除"),
            CloseButtonText = loc.Get("取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;

        (bool ok, string error) = await App.Instance.DeleteBackupCopyAsync(_detailTask.Id, row.FileName, row.SelectedCopy.BackupFileName);
        if (ok)
        {
            await ShowDetailAsync(_detailTask, false); // 刷新副本列表、数量与时间轴
            return;
        }
        string failMessage = loc.Get("删除副本失败");
        if (!string.IsNullOrWhiteSpace(error)) failMessage += "\n" + error;
        ContentDialog fail = new ContentDialog
        {
            Title = loc.Get("删除副本"),
            Content = failMessage,
            CloseButtonText = loc.Get("确定"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        await fail.ShowAsync();
    }

    private async void CopyAllChoices_Click(object sender, RoutedEventArgs e)
    {
        if (RestoreRows.ItemsSource is not List<RestoreFileRow> rows || rows.Count == 0) return;
        List<(string backupFolderPath, string sourceFileName, string backupFileName)> selections = new List<(string, string, string)>();
        foreach (RestoreFileRow row in rows)
        {
            if (row.SelectedCopy == null) continue;
            selections.Add((row.BackupFolderPath, row.FileName, row.SelectedCopy.BackupFileName));
        }
        bool ok = await ClipboardCopyService.CopySelectedAsync(selections);
        LocalizationService loc = LocalizationService.Instance;
        string message = ok
            ? string.Format(loc.Get("已复制 {0} 个文件的选中副本到剪贴板"), selections.Count)
            : loc.Get("没有找到可复制的副本");
        ContentDialog dialog = new ContentDialog
        {
            Title = loc.Get("复制副本"),
            Content = message,
            CloseButtonText = loc.Get("确定"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private async void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        string path = _detailTask?.BackupFolderPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            AppLogger.Write("备份文件夹不存在: " + path);
            LocalizationService loc = LocalizationService.Instance;
            ContentDialog dialog = new ContentDialog
            {
                Title = loc.Get("打开备份文件夹"),
                Content = loc.Get("备份文件夹不存在或无法访问"),
                CloseButtonText = loc.Get("确定"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };
            await dialog.ShowAsync();
            return;
        }
        try
        {
            StorageFolder folder = await StorageFolder.GetFolderFromPathAsync(path);
            await Launcher.LaunchFolderAsync(folder);
        }
        catch (Exception ex)
        {
            AppLogger.Write("打开备份文件夹失败: " + path + ": " + ex.Message);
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

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e) => CardHoverHelper.Enter(sender as Border);

    private void Card_PointerExited(object sender, PointerRoutedEventArgs e) => CardHoverHelper.Leave(sender as Border);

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

    /// <summary>飞行卡片：XAML 预定义结构，ThemeResource 自动跟随主题；此处只填内容并绑定动画字段。</summary>
    private void CreateFlyCard(BackupTask task, Rect homeRect, Rect detailRect, string copiesText, string lastText, bool forward)
    {
        _flyShell = FlyShell;
        _flyContentTransform = FlyContentTransform;
        _flyIcon = FlyIcon;
        _flyGap = FlyGap;
        _flyName = FlyName;
        _flyTextGap = FlyTextGap;
        _flyInfoHost = FlyInfoHost;
        _flyHomeInfo = FlyHomeInfo;
        _flyDetailInfo = FlyDetailInfo;
        _flyEdit = FlyEdit;
        _flyEditIcon = FlyEditIcon;
        _flyEditTransform = FlyEditTransform;

        FlyIconBrush.ImageSource = task.IconSource;
        FlyName.Text = task.Name;
        FlyHomeLast.Text = LocalizationService.Instance.Get("最近 ") + lastText;
        FlyHomeCopies.Text = copiesText + " " + LocalizationService.Instance.Get("份副本");
        FlyDetailPath.Text = LocalizationService.Instance.Get("备份目录：") + task.BackupFolderPath;
        FlyDetailFiles.Text = LocalizationService.Instance.Get("存档文件：") + string.Join("、", task.Files.Select(f => Path.GetFileName(f.Path)));
        FlyDetailCopies.Text = LocalizationService.Instance.Get("副本数：") + copiesText + "  " + LocalizationService.Instance.Get("最近备份：") + lastText;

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
        _detailTimelineLayout = null;
        _detailTimelineFileNames.Clear();
        if (copies.Count == 0) return;

        DateTime now = DateTime.Now;
        int spanHours = ComputeSpanHours(copies, now);
        TimelineLayout layout = new TimelineLayout(spanHours, CollectActiveHours(copies, now));
        _detailTimelineNow = now;
        _detailTimelineLayout = layout;
        BuildAxis(FileAxisHeader, now, spanHours, layout);

        List<List<BackupTimeEntry>> rows = new List<List<BackupTimeEntry>>();
        foreach (SourceFileEntry file in task.Files)
        {
            string fileName = Path.GetFileName(file.Path);
            _detailTimelineFileNames.Add(fileName);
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
        BuildBars(FileBarsHost, rows, now, layout, 84, index => Palette[index % Palette.Length], FileBar_Clicked);
        ApplySelectionMarkers();
        ScrollToNow(FileTimelineScroller);
    }
}
