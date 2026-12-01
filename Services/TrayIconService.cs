using System;
using System.IO;
using System.Runtime.InteropServices;
using GameSaveBackup.Models;
using Microsoft.UI.Xaml;

namespace GameSaveBackup.Services;

public sealed class TrayIconService
{
    private const int MenuOpen = 1000;
    private const int MenuExit = 9999;
    private const int MenuTaskBase = 2000;

    private readonly Window _window;
    private readonly IntPtr _hwnd;
    private readonly NativeMethods.SubclassProc _subclassProc;
    private IntPtr _icon;
    private bool _subclassInstalled;
    private bool _iconInstalled;

    public TrayIconService(Window window)
    {
        _window = window;
        _hwnd = new IntPtr(unchecked((long)window.AppWindow.Id.Value));
        _subclassProc = OnWindowMessage;
    }

    public void Initialize()
    {
        _subclassInstalled = NativeMethods.SetWindowSubclass(_hwnd, _subclassProc, IntPtr.Zero, IntPtr.Zero);
        if (!_subclassInstalled) AppLogger.Write("窗口消息钩子安装失败: " + Marshal.GetLastWin32Error());

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        _icon = NativeMethods.LoadImage(IntPtr.Zero, iconPath, NativeMethods.IMAGE_ICON, 32, 32, NativeMethods.LR_LOADFROMFILE);
        if (_icon == IntPtr.Zero)
        {
            AppLogger.Write("托盘图标加载失败: " + Marshal.GetLastWin32Error());
            return;
        }

        NativeMethods.NotifyIconData data = CreateIconData();
        _iconInstalled = NativeMethods.ShellNotifyIcon(NativeMethods.NIM_ADD, ref data);
        if (!_iconInstalled) AppLogger.Write("托盘图标注册失败: " + Marshal.GetLastWin32Error());
    }

    public void Shutdown()
    {
        if (_iconInstalled)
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
        if (_subclassInstalled)
        {
            NativeMethods.RemoveWindowSubclass(_hwnd, _subclassProc, IntPtr.Zero);
            _subclassInstalled = false;
        }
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

    private IntPtr OnWindowMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr idSubclass, IntPtr refData)
    {
        if (msg == NativeMethods.WM_CLOSE)
        {
            _window.AppWindow.Hide();
            return IntPtr.Zero;
        }

        if (msg == NativeMethods.WM_APP_TRAY)
        {
            uint mouseMessage = (uint)lParam.ToInt64();
            if (mouseMessage == NativeMethods.WM_LBUTTONDBLCLK) OpenHome();
            else if (mouseMessage == NativeMethods.WM_RBUTTONUP) ShowMenu();
            return IntPtr.Zero;
        }

        return NativeMethods.DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private void OpenHome()
    {
        _window.AppWindow.Show();
        _window.Activate();
    }

    private void ShowMenu()
    {
        IntPtr menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, new IntPtr(MenuOpen), "打开主页");
        NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, IntPtr.Zero, null);

        var tasks = App.Instance.Config.Tasks;
        for (int i = 0; i < tasks.Count; i++)
        {
            BackupTask task = tasks[i];
            uint flags = NativeMethods.MF_STRING | (task.IsEnabled ? NativeMethods.MF_CHECKED : 0u);
            NativeMethods.AppendMenu(menu, flags, new IntPtr(MenuTaskBase + i), task.Name);
        }
        if (tasks.Count > 0) NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, IntPtr.Zero, null);
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, new IntPtr(MenuExit), "退出");

        NativeMethods.GetCursorPos(out NativeMethods.Point point);
        NativeMethods.SetForegroundWindow(_hwnd);
        int command = NativeMethods.TrackPopupMenuEx(menu, NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD, point.X, point.Y, _hwnd, IntPtr.Zero);
        NativeMethods.DestroyMenu(menu);
        NativeMethods.PostMessage(_hwnd, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        HandleCommand(command);
    }

    private void HandleCommand(int command)
    {
        if (command == MenuOpen)
        {
            OpenHome();
            return;
        }
        if (command == MenuExit)
        {
            App.Instance.ExitApp();
            return;
        }
        if (command < MenuTaskBase) return;

        int index = command - MenuTaskBase;
        var tasks = App.Instance.Config.Tasks;
        if (index < 0 || index >= tasks.Count) return;
        tasks[index].IsEnabled = !tasks[index].IsEnabled;
        _ = App.Instance.SaveConfigAsync();
    }
}
