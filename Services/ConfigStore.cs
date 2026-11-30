using System;
using System.IO;
using System.Text.Json;
using GameSaveBackup.Models;

namespace GameSaveBackup.Services;

public class ConfigStore
{
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _path;
    private readonly object _sync = new object();

    public ConfigStore(string path)
    {
        _path = path;
    }

    public AppConfig Load()
    {
        if (!File.Exists(_path)) return new AppConfig();
        try
        {
            string json = File.ReadAllText(_path);
            AppConfig config = JsonSerializer.Deserialize<AppConfig>(json, Options) ?? new AppConfig();
            foreach (BackupTask task in config.Tasks)
            {
                task.RefreshIcon();
            }
            return config;
        }
        catch (Exception ex)
        {
            AppLogger.Write("读取配置失败: " + ex.Message);
            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                string temp = _path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(config, Options));
                File.Move(temp, _path, true);
            }
            catch (Exception ex)
            {
                AppLogger.Write("保存配置失败: " + ex.Message);
            }
        }
    }
}
