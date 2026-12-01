using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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

    public BackupEngine(AppConfig config, ConfigStore store, object sync, ConfigVersion version)
    {
        _config = config;
        _store = store;
        _sync = sync;
        _version = version;
    }

    public void Start()
    {
        _timer = new Timer(OnTick, null, TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(1));
        AppLogger.Write("备份服务已启动，检查间隔 1 分钟");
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

            string baseName = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName).TrimStart('.');
            string stamp = DateTime.Now.ToString("yy:MM:dd-HH:mm").Replace(':', '-');
            string newName = baseName + "-" + stamp + (string.IsNullOrEmpty(extension) ? string.Empty : "." + extension);
            newName = SanitizeFileName(newName);
            string target = Path.Combine(directory, newName);

            int sequence = 1;
            while (File.Exists(target))
            {
                string sequenceName = baseName + "-" + stamp + "-" + sequence + (string.IsNullOrEmpty(extension) ? string.Empty : "." + extension);
                target = Path.Combine(directory, SanitizeFileName(sequenceName));
                sequence++;
            }

            File.Copy(entry.Path, target, false);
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

    private static string ComputeHash(string path)
    {
        using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        StringBuilder builder = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            builder.Append(Array.IndexOf(invalid, c) >= 0 || c < 32 ? '-' : c);
        }
        return builder.ToString().Trim(' ', '.');
    }
}
