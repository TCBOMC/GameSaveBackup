using System;
using System.IO;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Xaml;

namespace GameSaveBackup;

public partial class App : Application
{
    public static App Instance { get; private set; }

    public AppConfig Config { get; private set; }
    public MainWindow HomeWindow { get; private set; }
    public BackupEngine BackupEngine { get; private set; }
    public TrayIconService Tray { get; private set; }
    public string DataDirectory { get; private set; }
    public string IconsDirectory { get; private set; }

    private ConfigStore _store;

    public App()
    {
        Instance = this;
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        DataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameSaveBackup");
        IconsDirectory = Path.Combine(DataDirectory, "Icons");
        Directory.CreateDirectory(IconsDirectory);
        AppLogger.Configure(Path.Combine(DataDirectory, "backup.log"));
        AppLogger.Write("程序启动");

        _store = new ConfigStore(Path.Combine(DataDirectory, "config.json"));
        Config = _store.Load();
        BackupEngine = new BackupEngine(Config, _store);

        HomeWindow = new MainWindow();
        HomeWindow.Activate();

        Tray = new TrayIconService(HomeWindow);
        Tray.Initialize();
        BackupEngine.Start();
    }

    public void SaveConfig()
    {
        if (Config == null || _store == null) return;
        _store.Save(Config);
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
        BackupEngine?.Stop();
        Tray?.Shutdown();
        Exit();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        AppLogger.Write("未处理异常: " + e.Exception);
        e.Handled = true;
    }
}
