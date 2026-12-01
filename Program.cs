using System;
using System.IO;
using System.Threading;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace GameSaveBackup;

public static class AppEntry
{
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
        global::WinRT.ComWrappersSupport.InitializeComWrappers();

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
