using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using GameSaveBackup.Services;

namespace GameSaveBackup.Models;

public class BackupTask : INotifyPropertyChanged
{
    private string _name;
    private string _iconPath;
    private string _backupFolderPath;
    private bool _isEnabled;
    private int _maxBackups = 60;
    private bool _isSelected;
    private int _backupCopies;
    private ImageSource _iconSource;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name
    {
        get => _name;
        set { if (_name == value) return; _name = value; OnPropertyChanged(); }
    }

    public string IconPath
    {
        get => _iconPath;
        set { if (_iconPath == value) return; _iconPath = value; OnPropertyChanged(); }
    }

    public string BackupFolderPath
    {
        get => _backupFolderPath;
        set { if (_backupFolderPath == value) return; _backupFolderPath = value; OnPropertyChanged(); }
    }

    public ObservableCollection<SourceFileEntry> Files { get; set; } = new ObservableCollection<SourceFileEntry>();

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            _isEnabled = value;
            OnPropertyChanged();
        }
    }

    public int MaxBackups
    {
        get => _maxBackups;
        set { if (_maxBackups == value) return; _maxBackups = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected == value) return; _isSelected = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public int BackupCopies
    {
        get => _backupCopies;
        set { if (_backupCopies == value) return; _backupCopies = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public ImageSource IconSource
    {
        get => _iconSource;
        set { if (_iconSource == value) return; _iconSource = value; OnPropertyChanged(); }
    }

    public void RefreshIcon()
    {
        IconSource = null;
        if (string.IsNullOrEmpty(IconPath) || !File.Exists(IconPath))
        {
            string fallback = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(fallback)) IconSource = new BitmapImage(new Uri(fallback));
            return;
        }
        try
        {
            BitmapImage image = new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache };
            image.UriSource = new Uri(IconPath);
            IconSource = image;
        }
        catch (Exception ex)
        {
            AppLogger.Write("任务图标加载失败: " + ex.Message);
            IconSource = null;
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
