using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GameSaveBackup.Models;

public class SourceFileEntry : INotifyPropertyChanged
{
    private string _path;
    private string _lastHash;

    public string Path
    {
        get => _path;
        set { if (_path == value) return; _path = value; OnPropertyChanged(); }
    }

    public string LastHash
    {
        get => _lastHash;
        set { if (_lastHash == value) return; _lastHash = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
