using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace GameSaveBackup.Services;

public sealed class AppSettings
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "GameSaveBackup";
    private const string BackendArgument = "--backend";

    public const int DefaultBackupIntervalSeconds = 60;
    public const int MinBackupIntervalSeconds = 1;

    public string Theme { get; set; } = "Default";
    public string NavigationStyle { get; set; } = "Left";
    public string Language { get; set; } = LocalizationService.SystemLanguage;
    public bool StartOnBoot { get; set; }
    public int BackupIntervalSeconds { get; set; } = DefaultBackupIntervalSeconds;

    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameSaveBackup", "ui-settings.json");

    public static AppSettings Load()
    {
        AppSettings settings;
        try
        {
            if (File.Exists(SettingsPath))
            {
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
                if (settings.Theme != "Light" && settings.Theme != "Dark") settings.Theme = "Default";
                if (settings.NavigationStyle != "Top") settings.NavigationStyle = "Left";
                if (settings.BackupIntervalSeconds < MinBackupIntervalSeconds) settings.BackupIntervalSeconds = DefaultBackupIntervalSeconds;
            }
            else settings = new AppSettings();
        }
        catch (Exception ex)
        {
            AppLogger.Write("读取界面设置失败: " + ex.Message);
            settings = new AppSettings();
        }
        settings.StartOnBoot = IsStartupEnabled();
        if (settings.StartOnBoot) NormalizeStartupCommand();
        return settings;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            AppLogger.Write("保存界面设置失败: " + ex.Message);
        }
    }

    public static bool IsStartupEnabled()
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string value && value.IndexOf("GameSaveBackup.exe", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch (Exception ex)
        {
            AppLogger.Write("读取开机自启状态失败: " + ex.Message);
            return false;
        }
    }

    private static string BuildStartupCommand()
    {
        string executable = Environment.ProcessPath;
        return string.IsNullOrEmpty(executable) ? null : "\"" + executable + "\" " + BackendArgument;
    }

    private static void NormalizeStartupCommand()
    {
        try
        {
            string expected = BuildStartupCommand();
            if (string.IsNullOrEmpty(expected)) return;
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            string current = key?.GetValue(RunValueName) as string;
            if (string.Equals(current, expected, StringComparison.OrdinalIgnoreCase)) return;
            (key ?? Registry.CurrentUser.CreateSubKey(RunKeyPath)).SetValue(RunValueName, expected, RegistryValueKind.String);
            AppLogger.Write("已修正开机自启命令为仅启动后端");
        }
        catch (Exception ex)
        {
            AppLogger.Write("修正开机自启命令失败: " + ex.Message);
        }
    }

    public static void ToggleStartup()
    {
        bool enabled = !IsStartupEnabled();
        AppSettings settings = new AppSettings { StartOnBoot = enabled };
        settings.ApplyStartup();
        AppLogger.Write("托盘切换开机自启为: " + enabled);
    }

    public void ApplyStartup()
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true) ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (StartOnBoot)
            {
                string command = BuildStartupCommand();
                if (string.IsNullOrEmpty(command)) throw new InvalidOperationException("无法确定程序路径");
                key.SetValue(RunValueName, command, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(RunValueName, false);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write("设置开机自启失败: " + ex.Message);
        }
    }
}
