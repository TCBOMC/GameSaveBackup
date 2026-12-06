using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Xaml;

namespace GameSaveBackup;

public partial class App : Application
{
    public static App Instance { get; private set; }

    public AppConfig Config { get; private set; }
    public MainWindow HomeWindow { get; private set; }
    public string DataDirectory { get; private set; }
    public string IconsDirectory { get; private set; }

    public event Action<BackupTask> TaskChanged;

    public void NotifyTaskChanged(BackupTask task) => TaskChanged?.Invoke(task);

    private readonly IpcClient _client;
    private readonly SemaphoreSlim _saveLock = new SemaphoreSlim(1, 1);
    private readonly DispatcherTimer _watchdog;
    private int _saveVersion;
    private int _pingFailures;
    private int _knownConfigVersion = -1;
    private int _pendingSaves;
    private bool _applyingRemote;
    private bool _exiting;

    public App(AppConfig config, IpcClient client, int configVersion)
    {
        Instance = this;
        Config = config;
        _client = client;
        _knownConfigVersion = configVersion;
        DataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameSaveBackup");
        IconsDirectory = Path.Combine(DataDirectory, "Icons");
        Directory.CreateDirectory(IconsDirectory);
        InitializeComponent();
        UnhandledException += OnUnhandledException;
        foreach (BackupTask task in Config.Tasks)
        {
            task.RefreshIcon();
            AttachTask(task);
        }
        Config.Tasks.CollectionChanged += Tasks_CollectionChanged;
        _watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _watchdog.Tick += Watchdog_Tick;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            LocalizationService service = new LocalizationService();
            Resources["Loc"] = service;
            service.Initialize(AppSettings.Load().Language);
            AppLogger.Write("多语言初始化完成: " + service.CurrentLanguage + ", 语言数 " + service.Languages.Count);
        }
        catch (Exception ex)
        {
            AppLogger.Write("多语言初始化失败: " + ex);
        }
        HomeWindow = new MainWindow();
        HomeWindow.Activate();
        _watchdog.Start();
    }

    private void Tasks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (BackupTask task in e.NewItems.OfType<BackupTask>()) AttachTask(task);
        }
        if (e.OldItems != null)
        {
            foreach (BackupTask task in e.OldItems.OfType<BackupTask>()) DetachTask(task);
        }
    }

    private void AttachTask(BackupTask task)
    {
        task.PropertyChanged -= Task_PropertyChanged;
        task.PropertyChanged += Task_PropertyChanged;
    }

    private void DetachTask(BackupTask task)
    {
        task.PropertyChanged -= Task_PropertyChanged;
    }

    private void Task_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (_applyingRemote) return;
        if (e.PropertyName == nameof(BackupTask.IsEnabled)) _ = SaveConfigAsync();
    }

    public async Task SaveConfigAsync()
    {
        Interlocked.Increment(ref _pendingSaves);
        try
        {
            await SaveConfigCoreAsync();
        }
        finally
        {
            Interlocked.Decrement(ref _pendingSaves);
        }
    }

    private async Task SaveConfigCoreAsync()
    {
        int version = Interlocked.Increment(ref _saveVersion);
        await Task.Delay(150);
        if (version != Volatile.Read(ref _saveVersion)) return;
        await _saveLock.WaitAsync();
        try
        {
            List<BackupTask> snapshot = Config.Tasks.ToList();
            IpcProtocol.Request request = new IpcProtocol.Request
            {
                Type = IpcProtocol.SetTasks,
                Tasks = snapshot
            };
            IpcProtocol.Response response = await Task.Run(() => _client.Send(request));
            if (!response.Ok) AppLogger.Write("保存配置到后端失败: " + response.Error);
            else
            {
                _knownConfigVersion = response.ConfigVersion;
                ApplyBackupCopies(response.BackupCopies);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write("保存配置到后端异常: " + ex.Message);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private async void Watchdog_Tick(object sender, object e)
    {
        if (_exiting) return;
        bool alive = false;
        int remoteVersion = _knownConfigVersion;
        try
        {
            IpcProtocol.Response response = await Task.Run(() => _client.Send(new IpcProtocol.Request { Type = IpcProtocol.Ping }));
            alive = response.Ok;
            if (alive) remoteVersion = response.ConfigVersion;
        }
        catch (Exception ex)
        {
            AppLogger.Write("心跳检测后端异常: " + ex.Message);
        }
        if (_exiting) return;
        _pingFailures = alive ? 0 : _pingFailures + 1;
        if (_pingFailures >= 3)
        {
            AppLogger.Write("后端已退出，前端自动关闭");
            ExitApp();
            return;
        }
        if (!alive || remoteVersion == _knownConfigVersion) return;
        if (Volatile.Read(ref _pendingSaves) > 0) return;
        await RefreshFromBackendAsync();
    }

    private async Task RefreshFromBackendAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            if (_exiting) return;
            IpcProtocol.Response response = await Task.Run(() => _client.Send(new IpcProtocol.Request { Type = IpcProtocol.GetTasks }));
            if (!response.Ok)
            {
                AppLogger.Write("同步后端配置失败: " + response.Error);
                return;
            }
            ApplyRemoteTasks(response.Tasks ?? new List<BackupTask>());
            ApplyBackupCopies(response.BackupCopies);
            _knownConfigVersion = response.ConfigVersion;
            AppLogger.Write("前端已同步后端配置变更，版本: " + response.ConfigVersion);
        }
        catch (Exception ex)
        {
            AppLogger.Write("同步后端配置异常: " + ex.Message);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private void ApplyRemoteTasks(List<BackupTask> remoteTasks)
    {
        var distinct = remoteTasks.GroupBy(task => task.Id, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
        var remoteIds = new HashSet<string>(distinct.Select(task => task.Id), StringComparer.OrdinalIgnoreCase);
        var local = Config.Tasks;
        for (int i = local.Count - 1; i >= 0; i--)
        {
            if (!remoteIds.Contains(local[i].Id)) local.RemoveAt(i);
        }

        _applyingRemote = true;
        try
        {
            foreach (BackupTask remote in distinct)
            {
                BackupTask target = local.FirstOrDefault(item => item.Id == remote.Id);
                if (target == null)
                {
                    remote.RefreshIcon();
                    local.Add(remote);
                    continue;
                }
                SetIfChanged(target, remote);
            }
        }
        finally
        {
            _applyingRemote = false;
        }
    }

    private void ApplyBackupCopies(Dictionary<string, int> copies)
    {
        if (copies == null) return;
        foreach (BackupTask task in Config.Tasks)
        {
            if (copies.TryGetValue(task.Id, out int count)) task.BackupCopies = count;
            else task.BackupCopies = 0;
        }
    }

    private static void SetIfChanged(BackupTask target, BackupTask remote)
    {
        if (target.Name != remote.Name) target.Name = remote.Name;
        if (target.IconPath != remote.IconPath)
        {
            target.IconPath = remote.IconPath;
            target.RefreshIcon();
        }
        if (target.BackupFolderPath != remote.BackupFolderPath) target.BackupFolderPath = remote.BackupFolderPath;
        if (target.IsEnabled != remote.IsEnabled) target.IsEnabled = remote.IsEnabled;
        if (target.MaxBackups != remote.MaxBackups) target.MaxBackups = remote.MaxBackups;
        SyncFileEntries(target.Files, remote.Files);
    }

    private static void SyncFileEntries(ObservableCollection<SourceFileEntry> target, ObservableCollection<SourceFileEntry> remote)
    {
        var remotePaths = new HashSet<string>(remote.Select(item => item.Path), StringComparer.OrdinalIgnoreCase);
        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!remotePaths.Contains(target[i].Path)) target.RemoveAt(i);
        }
        foreach (SourceFileEntry entry in remote)
        {
            SourceFileEntry existing = target.FirstOrDefault(item => string.Equals(item.Path, entry.Path, StringComparison.OrdinalIgnoreCase));
            if (existing == null) target.Add(new SourceFileEntry { Path = entry.Path, LastHash = entry.LastHash });
            else if (existing.LastHash != entry.LastHash) existing.LastHash = entry.LastHash;
        }
    }

    /// <summary>按任务现场向后端请求该任务所有副本的时间，主页概览与详情页时间轴共用。</summary>
    public async Task<List<BackupTimeEntry>> GetTaskBackupTimesAsync(BackupTask task)
    {
        try
        {
            IpcProtocol.Response response = await Task.Run(() => _client.Send(new IpcProtocol.Request
            {
                Type = IpcProtocol.GetTaskBackupTimes,
                Id = task.Id
            }));
            if (!response.Ok)
            {
                AppLogger.Write("获取任务副本时间失败: " + response.Error);
                return new List<BackupTimeEntry>();
            }
            return response.BackupTimes ?? new List<BackupTimeEntry>();
        }
        catch (Exception ex)
        {
            AppLogger.Write("获取任务副本时间异常: " + ex.Message);
            return new List<BackupTimeEntry>();
        }
    }

    /// <summary>请求后端删除指定任务的指定存档的指定副本，返回是否成功及错误信息。</summary>
    public async Task<(bool ok, string error)> DeleteBackupCopyAsync(string taskId, string sourceFileName, string backupFileName)
    {
        try
        {
            IpcProtocol.Response response = await Task.Run(() => _client.Send(new IpcProtocol.Request
            {
                Type = IpcProtocol.DeleteBackupCopy,
                Id = taskId,
                SourceFileName = sourceFileName,
                BackupFileName = backupFileName
            }));
            if (response.Ok) return (true, null);
            AppLogger.Write("删除副本失败: " + response.Error);
            return (false, response.Error);
        }
        catch (Exception ex)
        {
            AppLogger.Write("删除副本异常: " + ex.Message);
            return (false, ex.Message);
        }
    }

    public async Task<int> GetBackupIntervalAsync()
    {
        try
        {
            IpcProtocol.Response response = await Task.Run(() => _client.Send(new IpcProtocol.Request { Type = IpcProtocol.GetInterval }));
            if (!response.Ok)
            {
                AppLogger.Write("获取备份间隔失败: " + response.Error);
                return AppSettings.DefaultBackupIntervalSeconds;
            }
            return response.IntervalSeconds >= AppSettings.MinBackupIntervalSeconds
                ? response.IntervalSeconds
                : AppSettings.DefaultBackupIntervalSeconds;
        }
        catch (Exception ex)
        {
            AppLogger.Write("获取备份间隔异常: " + ex.Message);
            return AppSettings.DefaultBackupIntervalSeconds;
        }
    }

    public async Task SetBackupIntervalAsync(int seconds)
    {
        try
        {
            IpcProtocol.Response response = await Task.Run(() => _client.Send(new IpcProtocol.Request
            {
                Type = IpcProtocol.SetInterval,
                IntervalSeconds = seconds
            }));
            if (!response.Ok) AppLogger.Write("设置备份间隔失败: " + response.Error);
        }
        catch (Exception ex)
        {
            AppLogger.Write("设置备份间隔异常: " + ex.Message);
        }
    }

    public void OpenEditor(BackupTask task)
    {
        IntPtr homeHwnd = new IntPtr(unchecked((long)HomeWindow.AppWindow.Id.Value));
        NativeMethods.EnableWindow(homeHwnd, false);

        TaskEditorWindow editor = new TaskEditorWindow(task);
        IntPtr editorHwnd = new IntPtr(unchecked((long)editor.AppWindow.Id.Value));
        NativeMethods.SetWindowLongPtr(editorHwnd, NativeMethods.GWLP_HWNDPARENT, homeHwnd);
        editor.Closed += (_, _) => NativeMethods.EnableWindow(homeHwnd, true);
        editor.Activate();
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _watchdog?.Stop();
        _client?.Dispose();
        Exit();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        AppLogger.Write("未处理异常: " + e.Exception);
        e.Handled = true;
    }
}
