using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using GameSaveBackup.Models;

namespace GameSaveBackup.Services;

public sealed class BackupEngine
{
    private readonly AppConfig _config;
    private readonly ConfigStore _store;
    private readonly object _sync;
    private readonly ConfigVersion _version;
    private Timer _timer;
    private int _running;
    private int _intervalSeconds = AppSettings.DefaultBackupIntervalSeconds;

    public BackupEngine(AppConfig config, ConfigStore store, object sync, ConfigVersion version)
    {
        _config = config;
        _store = store;
        _sync = sync;
        _version = version;
    }

    public void Start(int intervalSeconds = AppSettings.DefaultBackupIntervalSeconds)
    {
        _intervalSeconds = Math.Max(AppSettings.MinBackupIntervalSeconds, intervalSeconds);
        _timer = new Timer(OnTick, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(_intervalSeconds));
        AppLogger.Write("备份服务已启动，检查间隔 " + _intervalSeconds + " 秒");
    }

    public int IntervalSeconds => _intervalSeconds;

    public void SetInterval(int intervalSeconds)
    {
        _intervalSeconds = Math.Max(AppSettings.MinBackupIntervalSeconds, intervalSeconds);
        _timer?.Change(TimeSpan.FromSeconds(_intervalSeconds), TimeSpan.FromSeconds(_intervalSeconds));
        AppLogger.Write("备份检查间隔已更新为 " + _intervalSeconds + " 秒");
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void OnTick(object state)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0) return;
        try
        {
            lock (_sync)
            {
                foreach (BackupTask task in _config.Tasks.ToArray())
                {
                    if (!task.IsEnabled) continue;
                    if (string.IsNullOrWhiteSpace(task.BackupFolderPath)) continue;
                    foreach (SourceFileEntry entry in task.Files.ToArray())
                    {
                        ProcessFile(task, entry);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write("备份检查异常: " + ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private void ProcessFile(BackupTask task, SourceFileEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Path) || !File.Exists(entry.Path)) return;
        try
        {
            string hash = ComputeHash(entry.Path);
            if (string.Equals(hash, entry.LastHash, StringComparison.OrdinalIgnoreCase)) return;

            string fileName = Path.GetFileName(entry.Path);
            string directory = Path.Combine(task.BackupFolderPath, SanitizeFileName(fileName));
            Directory.CreateDirectory(directory);

            DateTime now = DateTime.Now;
            string newName = BackupPaths.BuildBackupName(fileName, now);
            string target = Path.Combine(directory, newName);

            int sequence = 1;
            while (File.Exists(target))
            {
                newName = BackupPaths.BuildBackupName(fileName, now, sequence++);
                target = Path.Combine(directory, newName);
            }

            File.Copy(entry.Path, target, false);
            PruneBackups(directory, task.MaxBackups, fileName);
            entry.LastHash = hash;
            _store.Save(_config);
            _version.Bump();
            AppLogger.Write("已备份 [" + task.Name + "] " + entry.Path + " -> " + target);
        }
        catch (Exception ex)
        {
            AppLogger.Write("备份失败 [" + task.Name + "] " + entry.Path + ": " + ex.Message);
        }
    }

    private static void PruneBackups(string directory, int maxBackups, string sourceFileName)
    {
        if (maxBackups <= 0) return;
        string[] files = Directory.GetFiles(directory)
            .Where(path => BackupPaths.IsBackupFile(path, sourceFileName))
            .ToArray();
        if (files.Length <= maxBackups) return;
        string[] oldest = files
            .OrderBy(path => BackupPaths.ParseBackupSortKey(path), StringComparer.OrdinalIgnoreCase)
            .Take(files.Length - maxBackups)
            .ToArray();
        foreach (string path in oldest)
        {
            try
            {
                File.Delete(path);
                AppLogger.Write("已删除旧副本: " + path);
            }
            catch (Exception ex)
            {
                AppLogger.Write("删除旧副本失败: " + path + ": " + ex.Message);
            }
        }
    }

    private static string ComputeHash(string path)
    {
        using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string SanitizeFileName(string name)
    {
        return BackupPaths.SanitizeFileName(name);
    }
}
