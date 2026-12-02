using System;

namespace GameSaveBackup.Models;

/// <summary>一条副本记录：某个源文件在某时刻生成的一份备份，时间由备份文件名解析而来。</summary>
public sealed class BackupTimeEntry
{
    public string SourceFileName { get; set; }
    public DateTime Time { get; set; }
    public string FileName { get; set; }
}
