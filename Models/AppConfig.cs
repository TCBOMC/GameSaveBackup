using System.Collections.ObjectModel;

namespace GameSaveBackup.Models;

public class AppConfig
{
    public ObservableCollection<BackupTask> Tasks { get; set; } = new ObservableCollection<BackupTask>();
}
