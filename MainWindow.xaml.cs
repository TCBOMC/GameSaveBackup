using System;
using System.IO;
using System.Runtime.InteropServices;
using GameSaveBackup.Pages;
using GameSaveBackup.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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

    public MainWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        SetWindowIcon();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.Resize(new SizeInt32(1516, 1057));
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
        RootFrame.Navigate(typeof(TasksPage));
        NavView.SelectedItem = TasksItem;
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
    }

    private void NavView_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        AppTitleBar.IsPaneToggleButtonVisible = sender.PaneDisplayMode != NavigationViewPaneDisplayMode.Top;
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }
}
