using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GameSaveBackup.Models;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace GameSaveBackup.Services;

public static class ClipboardCopyService
{
    public static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "GameSaveBackup_Copy");

    public static async Task<bool> CopyAsync(IReadOnlyList<BackupTask> tasks)
    {
        if (tasks == null || tasks.Count == 0) return false;
        PrepareTempRoot();
        List<IStorageItem> items = new List<IStorageItem>();
        if (tasks.Count == 1)
        {
            foreach (string path in CopyTaskFiles(tasks[0], TempRoot))
            {
                items.Add(await StorageFile.GetFileFromPathAsync(path));
            }
        }
        else
        {
            HashSet<string> usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BackupTask task in tasks)
            {
                string name = string.IsNullOrWhiteSpace(task.Name) ? "任务" : task.Name;
                string folderName = UniqueName(BackupPaths.SanitizeFileName(name), usedNames);
                string dir = Path.Combine(TempRoot, folderName);
                Directory.CreateDirectory(dir);
                List<string> files = CopyTaskFiles(task, dir);
                if (files.Count == 0)
                {
                    try { Directory.Delete(dir); } catch { }
                    continue;
                }
                items.Add(await StorageFolder.GetFolderFromPathAsync(dir));
            }
        }
        if (items.Count == 0) return false;
        DataPackage package = new DataPackage();
        package.SetStorageItems(items);
        Clipboard.SetContent(package);
        AppLogger.Write("已复制 " + items.Count + " 项到剪贴板");
        return true;
    }

    /// <summary>复制指定文件的指定副本到剪贴板：以源文件原名放入临时目录，供详情页按时间点选取副本使用。</summary>
    public static async Task<bool> CopySpecificAsync(string backupFolderPath, string sourceFileName, string backupFileName)
    {
        if (string.IsNullOrWhiteSpace(backupFolderPath) || string.IsNullOrWhiteSpace(sourceFileName) || string.IsNullOrWhiteSpace(backupFileName)) return false;
        string directory = BackupPaths.GetBackupDirectory(backupFolderPath, sourceFileName);
        string source = Path.Combine(directory, backupFileName);
        if (!File.Exists(source))
        {
            AppLogger.Write("要复制的副本不存在: " + source);
            return false;
        }
        PrepareTempRoot();
        string target = Path.Combine(TempRoot, BackupPaths.SanitizeFileName(sourceFileName));
        try
        {
            File.Copy(source, target, true);
            DataPackage package = new DataPackage();
            package.SetStorageItems(new List<IStorageItem> { await StorageFile.GetFileFromPathAsync(target) });
            Clipboard.SetContent(package);
            AppLogger.Write("已复制指定副本到剪贴板: " + source);
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Write("复制指定副本失败: " + source + ": " + ex.Message);
            return false;
        }
    }

    /// <summary>批量复制多个文件的选中副本：以源文件名放进临时目录，所有文件平铺作为一个剪贴板项集合。</summary>
    public static async Task<bool> CopySelectedAsync(IReadOnlyList<(string backupFolderPath, string sourceFileName, string backupFileName)> selections)
    {
        if (selections == null || selections.Count == 0) return false;
        PrepareTempRoot();
        try
        {
            HashSet<string> usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<IStorageItem> items = new List<IStorageItem>();
            foreach ((string backupFolderPath, string sourceFileName, string backupFileName) in selections)
            {
                if (string.IsNullOrWhiteSpace(backupFolderPath) || string.IsNullOrWhiteSpace(sourceFileName) || string.IsNullOrWhiteSpace(backupFileName)) continue;
                string source = Path.Combine(BackupPaths.GetBackupDirectory(backupFolderPath, sourceFileName), backupFileName);
                if (!File.Exists(source))
                {
                    AppLogger.Write("要复制的副本不存在: " + source);
                    continue;
                }
                string cleanName = BackupPaths.SanitizeFileName(Path.GetFileName(sourceFileName));
                string target = Path.Combine(TempRoot, UniqueName(cleanName, usedNames));
                File.Copy(source, target, true);
                items.Add(await StorageFile.GetFileFromPathAsync(target));
            }
            if (items.Count == 0) return false;
            DataPackage package = new DataPackage();
            package.SetStorageItems(items);
            Clipboard.SetContent(package);
            AppLogger.Write("已复制 " + items.Count + " 个选中副本到剪贴板");
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Write("批量复制选中副本失败: " + ex.Message);
            return false;
        }
    }

    private static void PrepareTempRoot()
    {
        try
        {
            if (Directory.Exists(TempRoot))
            {
                foreach (string file in Directory.GetFiles(TempRoot))
                {
                    try { File.Delete(file); } catch { }
                }
                foreach (string dir in Directory.GetDirectories(TempRoot))
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
            else
            {
                Directory.CreateDirectory(TempRoot);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write("清理复制临时目录失败: " + ex.Message);
        }
    }

    private static List<string> CopyTaskFiles(BackupTask task, string targetDir)
    {
        List<string> result = new List<string>();
        if (string.IsNullOrWhiteSpace(task.BackupFolderPath)) return result;
        foreach (SourceFileEntry entry in task.Files)
        {
            if (string.IsNullOrWhiteSpace(entry.Path)) continue;
            string latest = FindLatestBackup(task.BackupFolderPath, entry.Path);
            if (latest == null) continue;
            string cleanName = Path.GetFileName(entry.Path);
            string target = Path.Combine(targetDir, cleanName);
            int sequence = 1;
            while (File.Exists(target))
            {
                string stem = Path.GetFileNameWithoutExtension(cleanName);
                target = Path.Combine(targetDir, stem + "-" + sequence++ + Path.GetExtension(cleanName));
            }
            try
            {
                File.Copy(latest, target, false);
                result.Add(target);
            }
            catch (Exception ex)
            {
                AppLogger.Write("复制副本失败: " + latest + ": " + ex.Message);
            }
        }
        return result;
    }

    private static string FindLatestBackup(string backupFolderPath, string sourcePath)
    {
        string directory = BackupPaths.GetBackupDirectory(backupFolderPath, sourcePath);
        if (!Directory.Exists(directory)) return null;
        string sourceName = Path.GetFileName(sourcePath);
        return Directory.GetFiles(directory)
            .Where(path => BackupPaths.IsBackupFile(path, sourceName))
            .OrderBy(path => BackupPaths.ParseBackupSortKey(path), StringComparer.OrdinalIgnoreCase)
            .LastOrDefault();
    }

    private static string UniqueName(string baseName, HashSet<string> used)
    {
        if (used.Add(baseName)) return baseName;
        int sequence = 2;
        while (!used.Add(baseName + "-" + sequence)) sequence++;
        return baseName + "-" + sequence;
    }
}
