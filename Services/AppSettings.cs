using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace GameSaveBackup.Services;

public sealed class AppSettings
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "GameSaveBackup";

    public string Theme { get; set; } = "Default";
    public string NavigationStyle { get; set; } = "Left";
    public bool StartOnBoot { get; set; }

    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameSaveBackup", "ui-settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            AppSettings settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
            if (settings == null) return new AppSettings();
            if (settings.Theme != "Light" && settings.Theme != "Dark") settings.Theme = "Default";
            if (settings.NavigationStyle != "Top") settings.NavigationStyle = "Left";
            settings.StartOnBoot = IsStartupEnabled();
            return settings;
        }
        catch (Exception ex)
        {
            AppLogger.Write("读取界面设置失败: " + ex.Message);
            return new AppSettings();
        }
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

    public void ApplyStartup()
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true) ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (StartOnBoot)
            {
                string executable = Environment.ProcessPath;
                if (string.IsNullOrEmpty(executable)) throw new InvalidOperationException("无法确定程序路径");
                key.SetValue(RunValueName, "\"" + executable + "\" --backend", RegistryValueKind.String);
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
