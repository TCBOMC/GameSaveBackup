using System;
using System.IO;

namespace GameSaveBackup.Services;

public static class AppLogger
{
    private static string _path;
    private static readonly object Sync = new object();

    public static void Configure(string path)
    {
        _path = path;
    }

    public static void Write(string message)
    {
        if (string.IsNullOrEmpty(_path)) return;
        lock (Sync)
        {
            try
            {
                FileInfo info = new FileInfo(_path);
                if (info.Exists && info.Length > 512 * 1024)
                {
                    File.Copy(_path, _path + ".old", true);
                    File.WriteAllText(_path, string.Empty);
                }
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine;
                File.AppendAllText(_path, line);
            }
            catch (Exception)
            {
                // 日志写入失败不应影响备份流程
            }
        }
    }
}
