using System;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace GameSaveBackup;

public partial class MainWindow : Window
{
    private NativeMethods.SubclassProc _subclassProc;
    private bool _subclassInstalled;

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
}
