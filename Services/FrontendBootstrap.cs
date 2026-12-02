using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using GameSaveBackup.Models;

namespace GameSaveBackup.Services;

internal static class FrontendBootstrap
{
    public static AppConfig Connect(out IpcClient client, out int configVersion)
    {
        client = new IpcClient();
        try
        {
            client.Connect(700);
        }
        catch
        {
            StartBackend();
            for (int i = 0; i < 25 && !client.IsConnected; i++)
            {
                try
                {
                    client.Connect(300);
                }
                catch
                {
                    Thread.Sleep(200);
                }
            }
            if (!client.IsConnected)
            {
                client.Dispose();
                throw new InvalidOperationException("无法连接备份后端。");
            }
        }

        IpcProtocol.Response response = client.Send(new IpcProtocol.Request { Type = IpcProtocol.GetTasks });
        if (!response.Ok)
        {
            client.Dispose();
            throw new InvalidOperationException("后端读取任务失败: " + response.Error);
        }

        AppConfig config = new AppConfig();
        foreach (BackupTask task in response.Tasks ?? new List<BackupTask>())
        {
            if (response.BackupCopies != null && response.BackupCopies.TryGetValue(task.Id, out int copies)) task.BackupCopies = copies;
            config.Tasks.Add(task);
        }
        configVersion = response.ConfigVersion;
        return config;
    }

    private static void StartBackend()
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath,
                Arguments = "--backend",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory
            };
            Process.Start(info);
            AppLogger.Write("后端未运行，已请求启动");
        }
        catch (Exception ex)
        {
            AppLogger.Write("启动后端失败: " + ex.Message);
        }
    }
}
