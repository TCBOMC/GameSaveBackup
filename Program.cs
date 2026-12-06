using System;
using System.IO;
using System.Threading;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace GameSaveBackup;

public static class AppEntry
{
    private const string SingleInstanceKey = "GameSaveBackup.MainWindow";

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--backend", StringComparison.OrdinalIgnoreCase))
        {
            BackendHost.Run();
            return;
        }

        string dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameSaveBackup");
        Directory.CreateDirectory(dataDirectory);
        AppLogger.Configure(Path.Combine(dataDirectory, "backup.log"));
        AppLogger.Write("前端进程启动");
        int aumidResult = NativeMethods.SetCurrentProcessExplicitAppUserModelID(TaskbarIdentity.AppId);
        AppLogger.Write("设置 AppUserModelID: " + aumidResult);
        global::WinRT.ComWrappersSupport.InitializeComWrappers();

        try
        {
            AppInstance current = AppInstance.GetCurrent();
            AppInstance instance = AppInstance.FindOrRegisterForKey(SingleInstanceKey);
            if (!instance.IsCurrent)
            {
                try
                {
                    instance.RedirectActivationToAsync(current.GetActivatedEventArgs()).GetAwaiter().GetResult();
                    AppLogger.Write("已有主窗口，已请求激活并退出当前实例");
                }
                catch (Exception ex)
                {
                    AppLogger.Write("激活已有窗口失败: " + ex.Message);
                }
                return;
            }
            current.Activated += (_, _) =>
            {
                App.Instance?.HomeWindow?.DispatcherQueue.TryEnqueue(() => App.Instance?.HomeWindow?.BringToFront());
            };
        }
        catch (Exception ex)
        {
            AppLogger.Write("单实例初始化失败，按多实例运行: " + ex.Message);
        }

        AppConfig config;
        IpcClient client;
        int configVersion;
        try
        {
            config = FrontendBootstrap.Connect(out client, out configVersion);
        }
        catch (Exception ex)
        {
            AppLogger.Write("连接后端失败，以空任务列表启动前端: " + ex.Message);
            config = new AppConfig();
            client = new IpcClient();
            configVersion = -1;
        }

        Application.Start(_ =>
        {
            DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
            new App(config, client, configVersion);
        });
    }
}
