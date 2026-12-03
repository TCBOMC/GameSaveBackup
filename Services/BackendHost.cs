using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameSaveBackup.Models;

namespace GameSaveBackup.Services;

internal static class BackendHost
{
    private const string MutexName = @"Local\GameSaveBackup.Backend.SingleInstance";

    public static void Run()
    {
        string dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameSaveBackup");
        Directory.CreateDirectory(dataDirectory);
        AppLogger.Configure(Path.Combine(dataDirectory, "backup.log"));
        AppLogger.Write("后端进程启动");
        new LocalizationService().Initialize(AppSettings.Load().Language);

        bool createdNew;
        using Mutex mutex = new Mutex(true, MutexName, out createdNew);
        if (!createdNew)
        {
            AppLogger.Write("已有备份后端实例，当前进程退出");
            return;
        }

        ConfigStore store = new ConfigStore(Path.Combine(dataDirectory, "config.json"));
        AppConfig config = store.Load();
        object sync = new object();
        ConfigVersion version = new ConfigVersion();
        BackupEngine engine = new BackupEngine(config, store, sync, version);
        ManualResetEventSlim fallbackExit = new ManualResetEventSlim(false);
        BackendTrayIconService tray = null;
        IpcServer ipc = null;

        Action exitBackend = () =>
        {
            ipc?.Stop();
            engine?.Stop();
            tray?.PostQuit();
            fallbackExit.Set();
        };

        tray = new BackendTrayIconService(() => config, id => ToggleTask(id, config, store, sync, version), OpenFrontend, exitBackend);
        bool trayReady = tray.Initialize();
        ipc = new IpcServer(request => HandleRequestAsync(request, config, store, sync, version, engine, exitBackend));
        ipc.Start();
        engine.Start(AppSettings.Load().BackupIntervalSeconds);

        try
        {
            if (trayReady) tray.Run();
            else fallbackExit.Wait();
        }
        finally
        {
            exitBackend();
            tray.Dispose();
            ipc.Dispose();
            fallbackExit.Dispose();
            AppLogger.Write("后端进程退出");
        }
    }

    private static Task<IpcProtocol.Response> HandleRequestAsync(IpcProtocol.Request request, AppConfig config, ConfigStore store, object sync, ConfigVersion version, BackupEngine engine, Action exitBackend)
    {
        try
        {
            switch (request.Type)
            {
                case IpcProtocol.Ping:
                    return Task.FromResult(new IpcProtocol.Response { Ok = true, ConfigVersion = version.Value });
                case IpcProtocol.GetTasks:
                    lock (sync)
                    {
                        Dictionary<string, int> copies = new Dictionary<string, int>();
                        foreach (BackupTask task in config.Tasks) copies[task.Id] = BackupPaths.CountCopies(task);
                        return Task.FromResult(new IpcProtocol.Response { Ok = true, Tasks = config.Tasks.ToList(), ConfigVersion = version.Value, BackupCopies = copies });
                    }
                case IpcProtocol.SetTasks:
                    lock (sync)
                    {
                        config.Tasks.Clear();
                        foreach (BackupTask task in request.Tasks ?? new System.Collections.Generic.List<BackupTask>())
                        {
                            if (string.IsNullOrEmpty(task.Id)) task.Id = Guid.NewGuid().ToString("N");
                            config.Tasks.Add(task);
                        }
                        store.Save(config);
                        version.Bump();
                    }
                    Dictionary<string, int> savedCopies = new Dictionary<string, int>();
                    foreach (BackupTask task in config.Tasks) savedCopies[task.Id] = BackupPaths.CountCopies(task);
                    return Task.FromResult(new IpcProtocol.Response { Ok = true, ConfigVersion = version.Value, BackupCopies = savedCopies });
                case IpcProtocol.ToggleTask:
                    ToggleTask(request.Id, config, store, sync, version);
                    return Task.FromResult(new IpcProtocol.Response { Ok = true, ConfigVersion = version.Value });
                case IpcProtocol.GetTaskBackupTimes:
                    lock (sync)
                    {
                        BackupTask target = config.Tasks.FirstOrDefault(item => item.Id == request.Id);
                        if (target == null)
                            return Task.FromResult(new IpcProtocol.Response { Ok = false, Error = "任务不存在: " + request.Id });
                        return Task.FromResult(new IpcProtocol.Response { Ok = true, BackupTimes = BackupPaths.CollectBackupTimes(target) });
                    }
                case IpcProtocol.GetInterval:
                    return Task.FromResult(new IpcProtocol.Response { Ok = true, IntervalSeconds = engine.IntervalSeconds });
                case IpcProtocol.SetInterval:
                    engine.SetInterval(request.IntervalSeconds);
                    return Task.FromResult(new IpcProtocol.Response { Ok = true });
                case IpcProtocol.ExitBackend:
                    Task.Run(async () =>
                    {
                        await Task.Delay(200);
                        exitBackend();
                    });
                    return Task.FromResult(new IpcProtocol.Response { Ok = true });
                default:
                    return Task.FromResult(new IpcProtocol.Response { Ok = false, Error = "未知请求: " + request.Type });
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write("处理后端请求失败: " + ex.Message);
            return Task.FromResult(new IpcProtocol.Response { Ok = false, Error = ex.Message });
        }
    }

    private static void ToggleTask(string id, AppConfig config, ConfigStore store, object sync, ConfigVersion version)
    {
        lock (sync)
        {
            BackupTask task = config.Tasks.FirstOrDefault(item => item.Id == id);
            if (task == null) return;
            task.IsEnabled = !task.IsEnabled;
            store.Save(config);
            version.Bump();
        }
    }

    private static void OpenFrontend()
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath,
                UseShellExecute = false,
                WorkingDirectory = AppContext.BaseDirectory
            };
            Process.Start(info);
        }
        catch (Exception ex)
        {
            AppLogger.Write("启动前端失败: " + ex.Message);
        }
    }
}
