using System.Collections.Generic;
using System.Text.Json;
using GameSaveBackup.Models;

namespace GameSaveBackup.Services;

public static class IpcProtocol
{
    internal const string PipeName = "GameSaveBackup.IPC.v1";
    internal const string Ping = "ping";
    internal const string GetTasks = "get_tasks";
    internal const string SetTasks = "set_tasks";
    internal const string ToggleTask = "toggle_task";
    internal const string GetTaskBackupTimes = "get_task_backup_times";
    internal const string DeleteBackupCopy = "delete_backup_copy";
    internal const string GetInterval = "get_interval";
    internal const string SetInterval = "set_interval";
    internal const string ExitBackend = "exit_backend";

    internal static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public sealed class Request
    {
        public string Type { get; set; }
        public string Id { get; set; }
        public string SourceFileName { get; set; }
        public string BackupFileName { get; set; }
        public List<BackupTask> Tasks { get; set; }
        public int IntervalSeconds { get; set; }
    }

    public sealed class Response
    {
        public bool Ok { get; set; }
        public string Error { get; set; }
        public List<BackupTask> Tasks { get; set; }
        public int ConfigVersion { get; set; }
        public Dictionary<string, int> BackupCopies { get; set; }
        public List<BackupTimeEntry> BackupTimes { get; set; }
        public int IntervalSeconds { get; set; }
    }
}
