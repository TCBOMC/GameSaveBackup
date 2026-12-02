using System;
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
