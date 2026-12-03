using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using GameSaveBackup.Models;
using GameSaveBackup.Pages;
using GameSaveBackup.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Graphics;

namespace GameSaveBackup;

public partial class MainWindow : Window
{
    private NativeMethods.SubclassProc _subclassProc;
    private bool _subclassInstalled;
    private bool _closing;
    private AppSettings _settings;
    private OverlappedPresenter _windowPresenter;
    private OverlappedPresenterState _windowState;
    private readonly ObservableCollection<string> _scopeOptions = new ObservableCollection<string>();
    private readonly HashSet<BackupTask> _watchedTasks = new HashSet<BackupTask>();
    private string _taskFilter = string.Empty;
    private HomePage _homePage;
    private bool _suppressScopeApply;
    private AutoSuggestBox _searchBox;

    public MainWindow()
    {
        InitializeComponent();
        _searchBox = new AutoSuggestBox
        {
            MaxWidth = 580,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            PlaceholderText = LocalizationService.Instance.Get("搜索任务"),
            QueryIcon = new SymbolIcon(Symbol.Find)
        };
        _searchBox.TextChanged += SearchBox_TextChanged;
        _settings = AppSettings.Load();
        SetWindowIcon();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.Resize(new SizeInt32(1591, 1084));
        InstallMinSizeHook();
        Closed += MainWindow_Closed;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            _windowPresenter = presenter;
            _windowState = presenter.State;
            AdjustNavigationViewMargin(true);
            AppWindow.Changed += (_, _) => AdjustNavigationViewMargin();
        }
        ApplyTheme(_settings.Theme);
        ApplyNavigationStyle(_settings.NavigationStyle);
        ScopeComboBox.ItemsSource = _scopeOptions;
        ScopeComboBox.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(ScopeComboBox_PointerWheelChanged), true);
        RefreshScopeOptions();
        foreach (BackupTask task in App.Instance.Config.Tasks)
        {
            task.PropertyChanged += ScopeTask_PropertyChanged;
            _watchedTasks.Add(task);
        }
        App.Instance.Config.Tasks.CollectionChanged += ConfigTasks_CollectionChanged;
        RootFrame.Navigate(typeof(HomePage));
        _homePage = RootFrame.Content as HomePage;
        AttachHomePage();
        NavView.SelectedItem = HomeItem;
        ApplyTitle();
    }

    private void ApplyTitle()
    {
        string appTitle = LocalizationService.Instance.Get("游戏存档自动备份");
        Title = appTitle;
        AppTitleBar.Title = appTitle;
    }

    private void AttachHomePage()
    {
        if (_homePage == null) return;
        _homePage.TaskCardClicked -= HomePage_TaskCardClicked;
        _homePage.RequestGlobalScope -= HomePage_RequestGlobalScope;
        _homePage.TaskCardClicked += HomePage_TaskCardClicked;
        _homePage.RequestGlobalScope += HomePage_RequestGlobalScope;
    }

    private void HomePage_TaskCardClicked(BackupTask task)
    {
        ScopeComboBox.SelectedItem = task.Name;
    }

    private void RefreshScopeDisplay()
    {
        string global = LocalizationService.Instance.Get("全局");
        string selected = ScopeComboBox.SelectedItem as string;
        bool wasGlobal = selected == null || selected == "全局" || selected == "All Tasks";
        _suppressScopeApply = true;
        RefreshScopeOptions();
        ScopeComboBox.SelectedItem = wasGlobal ? global : (selected != null && _scopeOptions.Contains(selected) ? selected : global);
        _suppressScopeApply = false;
    }

    private void HomePage_RequestGlobalScope()
    {
        _suppressScopeApply = true;
        ScopeComboBox.SelectedItem = LocalizationService.Instance.Get("全局");
        _suppressScopeApply = false;
    }

    private void ScopeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressScopeApply) return;
        string scope = ScopeComboBox.SelectedItem as string;
        if (!string.IsNullOrEmpty(scope)) _homePage?.ApplyScope(scope);
    }

    private void ScopeComboBox_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (AppTitleBar.Content != ScopeComboBox || _scopeOptions.Count == 0) return;
        int delta = e.GetCurrentPoint(ScopeComboBox).Properties.MouseWheelDelta;
        if (delta == 0) return;
        int index = ScopeComboBox.SelectedIndex;
        if (index < 0) index = 0;
        int next = index - Math.Sign(delta);
        ScopeComboBox.SelectedIndex = Math.Clamp(next, 0, _scopeOptions.Count - 1);
        e.Handled = true;
    }

    private void ConfigTasks_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (BackupTask task in e.NewItems.OfType<BackupTask>())
            {
                task.PropertyChanged -= ScopeTask_PropertyChanged;
                task.PropertyChanged += ScopeTask_PropertyChanged;
                _watchedTasks.Add(task);
            }
        }
        if (e.OldItems != null)
        {
            foreach (BackupTask task in e.OldItems.OfType<BackupTask>())
            {
                task.PropertyChanged -= ScopeTask_PropertyChanged;
                _watchedTasks.Remove(task);
            }
        }
        RefreshScopeOptions();
    }

    private void ScopeTask_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BackupTask.Name)) RefreshScopeOptions();
    }

    private void RefreshScopeOptions()
    {
        string global = LocalizationService.Instance.Get("全局");
        string selected = ScopeComboBox.SelectedItem as string;
        if (selected == "全局" || selected == "All Tasks") selected = global;
        _scopeOptions.Clear();
        _scopeOptions.Add(global);
        foreach (BackupTask task in App.Instance.Config.Tasks) _scopeOptions.Add(task.Name);
        ScopeComboBox.SelectedItem = selected != null && _scopeOptions.Contains(selected) ? selected : global;
    }

    private void AdjustNavigationViewMargin(bool force = false)
    {
        if (_windowPresenter == null || (_windowPresenter.State == _windowState && !force)) return;
        NavView.Margin = _windowPresenter.State == OverlappedPresenterState.Maximized ? new Thickness(0, -1, 0, 0) : new Thickness(0, -2, 0, 0);
        _windowState = _windowPresenter.State;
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
            info.ptMinTrackSize.X = 1117;
            info.ptMinTrackSize.Y = 820;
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

    public void ApplyTheme(string theme)
    {
        RootGrid.RequestedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
    }

    public void ApplyNavigationStyle(string style)
    {
        NavView.PaneDisplayMode = style == "Top" ? NavigationViewPaneDisplayMode.Top : NavigationViewPaneDisplayMode.Auto;
        NavView.IsPaneOpen = false;
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item) return;
        Type pageType = item.Tag?.ToString() switch
        {
            "Home" => typeof(HomePage),
            "Tasks" => typeof(TasksPage),
            "Settings" => typeof(SettingsPage),
            _ => null
        };
        if (pageType != null && RootFrame.CurrentSourcePageType != pageType) RootFrame.Navigate(pageType);
        bool isTasks = item.Tag?.ToString() == "Tasks";
        bool isHome = item.Tag?.ToString() == "Home";
        AppTitleBar.Content = isHome ? ScopeComboBox : _searchBox;
        if (isHome)
        {
            RefreshScopeOptions();
            _homePage = RootFrame.Content as HomePage;
            AttachHomePage();
            _homePage?.ApplyScope(ScopeComboBox.SelectedItem as string ?? "全局");
        }
        if (isTasks && RootFrame.Content is TasksPage tasksPage) tasksPage.ApplyFilter(_taskFilter);
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        _taskFilter = sender.Text ?? string.Empty;
        if (RootFrame.Content is TasksPage tasksPage) tasksPage.ApplyFilter(_taskFilter);
    }

    private void NavView_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        AppTitleBar.IsPaneToggleButtonVisible = sender.PaneDisplayMode != NavigationViewPaneDisplayMode.Top;
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    public void RefreshLocalization()
    {
        ApplyTitle();
        _searchBox.PlaceholderText = LocalizationService.Instance.Get("搜索任务");
        RefreshScopeDisplay();
        if (RootFrame.Content is TasksPage tasksPage) tasksPage.RefreshLocalization();
        if (RootFrame.Content is HomePage homePage) homePage.RefreshLocalization();
    }
}
