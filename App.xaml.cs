using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Xaml;

namespace GameSaveBackup;

public partial class App : Application
{
    public static App Instance { get; private set; }

    public AppConfig Config { get; private set; }
    public MainWindow HomeWindow { get; private set; }
    public string DataDirectory { get; private set; }
    public string IconsDirectory { get; private set; }

    private readonly IpcClient _client;
    private readonly SemaphoreSlim _saveLock = new SemaphoreSlim(1, 1);
    private readonly DispatcherTimer _watchdog;
    private int _saveVersion;
    private int _pingFailures;
    private bool _exiting;

    public App(AppConfig config, IpcClient client)
    {
        Instance = this;
        Config = config;
        _client = client;
        DataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameSaveBackup");
        IconsDirectory = Path.Combine(DataDirectory, "Icons");
        Directory.CreateDirectory(IconsDirectory);
        InitializeComponent();
        UnhandledException += OnUnhandledException;
        foreach (BackupTask task in Config.Tasks)
        {
            task.RefreshIcon();
            AttachTask(task);
        }
        Config.Tasks.CollectionChanged += Tasks_CollectionChanged;
        _watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _watchdog.Tick += Watchdog_Tick;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        HomeWindow = new MainWindow();
        HomeWindow.Activate();
        _watchdog.Start();
    }

    private void Tasks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (BackupTask task in e.NewItems.OfType<BackupTask>()) AttachTask(task);
        }
        if (e.OldItems != null)
        {
            foreach (BackupTask task in e.OldItems.OfType<BackupTask>()) DetachTask(task);
        }
    }

    private void AttachTask(BackupTask task)
    {
        task.PropertyChanged -= Task_PropertyChanged;
        task.PropertyChanged += Task_PropertyChanged;
    }

    private void DetachTask(BackupTask task)
    {
        task.PropertyChanged -= Task_PropertyChanged;
    }

    private void Task_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BackupTask.IsEnabled)) _ = SaveConfigAsync();
    }

    public async Task SaveConfigAsync()
    {
        int version = Interlocked.Increment(ref _saveVersion);
        await Task.Delay(150);
        if (version != Volatile.Read(ref _saveVersion)) return;
        await _saveLock.WaitAsync();
        try
        {
            List<BackupTask> snapshot = Config.Tasks.ToList();
            IpcProtocol.Request request = new IpcProtocol.Request
            {
                Type = IpcProtocol.SetTasks,
                Tasks = snapshot
            };
            IpcProtocol.Response response = await Task.Run(() => _client.Send(request));
            if (!response.Ok) AppLogger.Write("保存配置到后端失败: " + response.Error);
        }
        catch (Exception ex)
        {
            AppLogger.Write("保存配置到后端异常: " + ex.Message);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private async void Watchdog_Tick(object sender, object e)
    {
        if (_exiting) return;
        bool alive = false;
        try
        {
            IpcProtocol.Response response = await Task.Run(() => _client.Send(new IpcProtocol.Request { Type = IpcProtocol.Ping }));
            alive = response.Ok;
        }
        catch (Exception ex)
        {
            AppLogger.Write("心跳检测后端异常: " + ex.Message);
        }
        if (_exiting) return;
        _pingFailures = alive ? 0 : _pingFailures + 1;
        if (_pingFailures >= 3)
        {
            AppLogger.Write("后端已退出，前端自动关闭");
            ExitApp();
        }
    }

    public void OpenEditor(BackupTask task)
    {
        IntPtr homeHwnd = new IntPtr(unchecked((long)HomeWindow.AppWindow.Id.Value));
        NativeMethods.EnableWindow(homeHwnd, false);

        TaskEditorWindow editor = new TaskEditorWindow(task);
        IntPtr editorHwnd = new IntPtr(unchecked((long)editor.AppWindow.Id.Value));
        NativeMethods.SetWindowLongPtr(editorHwnd, NativeMethods.GWLP_HWNDPARENT, homeHwnd);
        editor.Closed += (_, _) => NativeMethods.EnableWindow(homeHwnd, true);
        editor.Activate();
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _watchdog?.Stop();
        _client?.Dispose();
        Exit();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        AppLogger.Write("未处理异常: " + e.Exception);
        e.Handled = true;
    }
}
