using System;
using System.IO;
using System.Runtime.InteropServices;
using GameSaveBackup.Models;

namespace GameSaveBackup.Services;

internal sealed class BackendTrayIconService : IDisposable
{
    private const string ClassName = "GameSaveBackupBackendTray";
    private const int MenuOpen = 1000;
    private const int MenuStartup = 1500;
    private const int MenuExit = 9999;
    private const int MenuTaskBase = 2000;

    private readonly Func<AppConfig> _configProvider;
    private readonly Action<string> _toggleTask;
    private readonly Action _openFrontend;
    private readonly Action _exitBackend;
    private readonly NativeMethods.WndProc _wndProc;
    private IntPtr _hwnd;
    private IntPtr _icon;
    private bool _iconInstalled;
    private bool _disposed;

    public BackendTrayIconService(Func<AppConfig> configProvider, Action<string> toggleTask, Action openFrontend, Action exitBackend)
    {
        _configProvider = configProvider;
        _toggleTask = toggleTask;
        _openFrontend = openFrontend;
        _exitBackend = exitBackend;
        _wndProc = OnWindowMessage;
    }

    public bool Initialize()
    {
        IntPtr instance = NativeMethods.GetModuleHandle(null);
        NativeMethods.WndClass windowClass = new NativeMethods.WndClass
        {
            style = 0,
            lpfnWndProc = _wndProc,
            cbClsExtra = 0,
            cbWndExtra = 0,
            hInstance = instance,
            hIcon = IntPtr.Zero,
            hCursor = IntPtr.Zero,
            hbrBackground = IntPtr.Zero,
            lpszMenuName = null,
            lpszClassName = ClassName
        };
        if (NativeMethods.RegisterClassW(ref windowClass) == 0)
        {
            AppLogger.Write("托盘隐藏窗口类注册失败: " + Marshal.GetLastWin32Error());
            return false;
        }

        _hwnd = NativeMethods.CreateWindowExW(0, ClassName, "GameSaveBackup 托盘窗口", 0, 0, 0, 0, 0, NativeMethods.HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            AppLogger.Write("托盘隐藏窗口创建失败: " + Marshal.GetLastWin32Error());
            return false;
        }

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        _icon = NativeMethods.LoadImage(IntPtr.Zero, iconPath, NativeMethods.IMAGE_ICON, 32, 32, NativeMethods.LR_LOADFROMFILE);
        if (_icon == IntPtr.Zero)
        {
            AppLogger.Write("托盘图标加载失败: " + Marshal.GetLastWin32Error());
            return false;
        }

        NativeMethods.NotifyIconData data = CreateIconData();
        _iconInstalled = NativeMethods.ShellNotifyIcon(NativeMethods.NIM_ADD, ref data);
        if (!_iconInstalled) AppLogger.Write("托盘图标注册失败: " + Marshal.GetLastWin32Error());
        return _iconInstalled;
    }

    public void Run()
    {
        while (NativeMethods.GetMessageW(out NativeMethods.Msg message, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessageW(ref message);
        }
    }

    public void PostQuit()
    {
        if (_hwnd != IntPtr.Zero) NativeMethods.PostMessage(_hwnd, NativeMethods.WM_APP_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    private NativeMethods.NotifyIconData CreateIconData()
    {
        return new NativeMethods.NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NotifyIconData>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = NativeMethods.WM_APP_TRAY,
            hIcon = _icon,
            szTip = "游戏存档自动备份"
        };
    }

    private IntPtr OnWindowMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_APP_TRAY)
        {
            uint mouseMessage = (uint)lParam.ToInt64();
            if (mouseMessage == NativeMethods.WM_LBUTTONDBLCLK) _openFrontend();
            else if (mouseMessage == NativeMethods.WM_RBUTTONUP) ShowMenu();
            return IntPtr.Zero;
        }
        if (msg == NativeMethods.WM_APP_QUIT || msg == NativeMethods.WM_DESTROY)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }
        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        IntPtr menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        LocalizationService loc = LocalizationService.Instance;
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, new IntPtr(MenuOpen), loc.Get("打开主页"));
        NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, IntPtr.Zero, null);

        var tasks = _configProvider().Tasks;
        for (int i = 0; i < tasks.Count; i++)
        {
            BackupTask task = tasks[i];
            uint flags = NativeMethods.MF_STRING | (task.IsEnabled ? NativeMethods.MF_CHECKED : 0u);
            NativeMethods.AppendMenu(menu, flags, new IntPtr(MenuTaskBase + i), task.Name ?? string.Empty);
        }
        NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, IntPtr.Zero, null);
        uint startupFlags = NativeMethods.MF_STRING | (AppSettings.IsStartupEnabled() ? NativeMethods.MF_CHECKED : 0u);
        NativeMethods.AppendMenu(menu, startupFlags, new IntPtr(MenuStartup), loc.Get("开机自启"));
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, new IntPtr(MenuExit), loc.Get("退出"));

        NativeMethods.GetCursorPos(out NativeMethods.Point point);
        NativeMethods.SetForegroundWindow(_hwnd);
        int command = NativeMethods.TrackPopupMenuEx(menu, NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD, point.X, point.Y, _hwnd, IntPtr.Zero);
        NativeMethods.DestroyMenu(menu);
        NativeMethods.PostMessage(_hwnd, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        HandleCommand(command, tasks);
    }

    private void HandleCommand(int command, System.Collections.ObjectModel.ObservableCollection<BackupTask> tasks)
    {
        if (command == MenuOpen)
        {
            _openFrontend();
            return;
        }
        if (command == MenuStartup)
        {
            AppSettings.ToggleStartup();
            return;
        }
        if (command == MenuExit)
        {
            _exitBackend();
            return;
        }
        if (command < MenuTaskBase) return;
        int index = command - MenuTaskBase;
        if (index < 0 || index >= tasks.Count) return;
        _toggleTask(tasks[index].Id);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_iconInstalled && _hwnd != IntPtr.Zero)
        {
            NativeMethods.NotifyIconData data = CreateIconData();
            NativeMethods.ShellNotifyIcon(NativeMethods.NIM_DELETE, ref data);
            _iconInstalled = false;
        }
        if (_icon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }
}
