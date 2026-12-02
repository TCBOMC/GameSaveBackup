using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GameSaveBackup.Models;

namespace GameSaveBackup.Services;

public static class BackupPaths
{
    private static readonly Regex BackupNamePattern = new Regex(@"\[(\d{2})-(\d{2})-(\d{2})_(\d{2})-(\d{2})-(\d{2})(?:-(\d+))?\]$", RegexOptions.Compiled);
    private static readonly Regex BackupStampPattern = new Regex(@"^\d{2}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}(?:-\d+)?$", RegexOptions.Compiled);

    public static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        StringBuilder builder = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            builder.Append(Array.IndexOf(invalid, c) >= 0 || c < 32 ? '-' : c);
        }
        return builder.ToString().Trim(' ', '.');
    }

    public static string GetBackupDirectory(string backupFolderPath, string sourcePath)
    {
        return Path.Combine(backupFolderPath, SanitizeFileName(Path.GetFileName(sourcePath)));
    }

    public static string BuildBackupName(string sourceFileName, DateTime time, int sequence = 0)
    {
        string baseName = Path.GetFileNameWithoutExtension(sourceFileName);
        string extension = Path.GetExtension(sourceFileName).TrimStart('.');
        string stamp = time.ToString("yy-MM-dd_HH-mm-ss");
        string inner = sequence > 0 ? stamp + "-" + sequence : stamp;
        string suffix = string.IsNullOrEmpty(extension) ? string.Empty : "." + extension;
        return SanitizeFileName(baseName + "[" + inner + "]" + suffix);
    }

    public static string ParseBackupSortKey(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        Match match = BackupNamePattern.Match(name);
        if (!match.Success) return "~" + name;
        string stamp = match.Groups[1].Value + "-" + match.Groups[2].Value + "-" + match.Groups[3].Value + "-"
            + match.Groups[4].Value + "-" + match.Groups[5].Value + "-" + match.Groups[6].Value;
        string sequence = match.Groups[7].Success ? match.Groups[7].Value : "0";
        return stamp + "|" + sequence.PadLeft(6, '0');
    }

    public static bool IsBackupFile(string fileName, string sourceFileName)
    {
        string baseName = SanitizeFileName(Path.GetFileNameWithoutExtension(sourceFileName));
        string extension = Path.GetExtension(sourceFileName).TrimStart('.');
        string suffix = string.IsNullOrEmpty(extension) ? string.Empty : "." + SanitizeFileName(extension);
        string prefix = baseName + "[";
        string name = Path.GetFileName(fileName);
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        if (!name.EndsWith("]" + suffix, StringComparison.OrdinalIgnoreCase)) return false;
        string inner = name.Substring(prefix.Length, name.Length - prefix.Length - suffix.Length - 1);
        return BackupStampPattern.IsMatch(inner);
    }

    /// <summary>从备份文件名里解析出备份时间，解析失败返回 null。</summary>
    public static DateTime? TryParseBackupTime(string fileName)
    {
        Match match = BackupNamePattern.Match(Path.GetFileNameWithoutExtension(fileName));
        if (!match.Success) return null;
        try
        {
            int year = 2000 + int.Parse(match.Groups[1].Value);
            int month = int.Parse(match.Groups[2].Value);
            int day = int.Parse(match.Groups[3].Value);
            int hour = int.Parse(match.Groups[4].Value);
            int minute = int.Parse(match.Groups[5].Value);
            int second = int.Parse(match.Groups[6].Value);
            return new DateTime(year, month, day, hour, minute, second);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>现场扫描指定任务的所有副本，返回每条副本的源文件、文件名与备份时间；不持久化。</summary>
    public static List<BackupTimeEntry> CollectBackupTimes(BackupTask task)
    {
        List<BackupTimeEntry> entries = new List<BackupTimeEntry>();
        if (string.IsNullOrWhiteSpace(task.BackupFolderPath)) return entries;
        foreach (SourceFileEntry entry in task.Files)
        {
            if (string.IsNullOrWhiteSpace(entry.Path)) continue;
            string directory = GetBackupDirectory(task.BackupFolderPath, entry.Path);
            if (!Directory.Exists(directory)) continue;
            string sourceFileName = Path.GetFileName(entry.Path);
            try
            {
                foreach (string path in Directory.GetFiles(directory))
                {
                    if (!IsBackupFile(path, sourceFileName)) continue;
                    DateTime? time = TryParseBackupTime(Path.GetFileName(path));
                    if (!time.HasValue) continue;
                    entries.Add(new BackupTimeEntry
                    {
                        SourceFileName = sourceFileName,
                        FileName = Path.GetFileName(path),
                        Time = time.Value
                    });
                }
            }
            catch (Exception ex)
            {
                AppLogger.Write("读取副本时间失败: " + directory + ": " + ex.Message);
            }
        }
        return entries;
    }

    public static int CountCopies(BackupTask task)
    {
        if (string.IsNullOrWhiteSpace(task.BackupFolderPath)) return 0;
        int total = 0;
        foreach (SourceFileEntry entry in task.Files)
        {
            if (string.IsNullOrWhiteSpace(entry.Path)) continue;
            string directory = GetBackupDirectory(task.BackupFolderPath, entry.Path);
            if (!Directory.Exists(directory)) continue;
            try
            {
                string sourceFileName = Path.GetFileName(entry.Path);
                total += Directory.GetFiles(directory).Count(path => IsBackupFile(path, sourceFileName));
            }
            catch (Exception ex)
            {
                AppLogger.Write("统计副本数失败: " + directory + ": " + ex.Message);
            }
        }
        return total;
    }
}
