using System;
using System.Linq;
using GameSaveBackup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace GameSaveBackup.Pages;

public sealed partial class SettingsPage : Page
{
    private AppSettings _settings;
    private bool _loaded;

    public LocalizationService Loc => LocalizationService.Instance;

    public string Copyright => "© 2026 TRSEIMC. " + Loc.Get("保留所有权利");

    public string WinAppSdkLabel => "Windows App SDK 2.6.6 (" + Loc.Get("实验性") + ")";

    public string Version
    {
        get
        {
            Version version = typeof(App).Assembly.GetName().Version;
            return version == null ? string.Empty : version.ToString();
        }
    }

    public SettingsPage()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        Loaded += SettingsPage_Loaded;
    }

    private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        // 每次进入设置页都重新扫描 lang 目录，用户自行放入的本地化文件会立即出现
        LocalizationService.Instance.ReloadLanguages();
        Bindings.Update();
        for (int i = 0; i < ThemeCombo.Items.Count; i++)
        {
            if ((ThemeCombo.Items[i] as ComboBoxItem)?.Tag?.ToString() == _settings.Theme)
            {
                ThemeCombo.SelectedIndex = i;
                break;
            }
        }
        for (int i = 0; i < NavigationCombo.Items.Count; i++)
        {
            if ((NavigationCombo.Items[i] as ComboBoxItem)?.Tag?.ToString() == _settings.NavigationStyle)
            {
                NavigationCombo.SelectedIndex = i;
                break;
            }
        }
        foreach (LanguageOption option in LocalizationService.Instance.Languages)
        {
            if (string.Equals(option.Code, _settings.Language, StringComparison.OrdinalIgnoreCase))
            {
                LanguageCombo.SelectedItem = option;
                break;
            }
        }
        if (LanguageCombo.SelectedItem == null && LocalizationService.Instance.Languages.Count > 0) LanguageCombo.SelectedItem = LocalizationService.Instance.Languages.First();
        StartupToggle.IsOn = _settings.StartOnBoot;
        CheckUpdatesToggle.IsOn = _settings.CheckForUpdates;
        IntervalNumberBox.Value = _settings.BackupIntervalSeconds;
        DefaultFolderBox.Text = _settings.DefaultBackupFolder;
        _loaded = true;
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        string theme = (ThemeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (string.IsNullOrEmpty(theme)) return;
        _settings.Theme = theme;
        App.Instance.HomeWindow.ApplyTheme(theme);
        _settings.Save();
    }

    private void NavigationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        string style = (NavigationCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (string.IsNullOrEmpty(style)) return;
        _settings.NavigationStyle = style;
        App.Instance.HomeWindow.ApplyNavigationStyle(style);
        _settings.Save();
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        if (LanguageCombo.SelectedItem is not LanguageOption option) return;
        _settings.Language = option.Code;
        _settings.Save();
        LocalizationService.Instance.SetLanguage(option.Code);
        Bindings.Update();
        RefreshComboBoxDisplays();
        App.Instance.HomeWindow.RefreshLocalization();
    }

    // ComboBox 收起时显示的选中项文本会缓存，语言切换后需重置选中项才能重新取到新文本
    private void RefreshComboBoxDisplays()
    {
        _loaded = false;
        try
        {
            RefreshComboBoxDisplay(ThemeCombo);
            RefreshComboBoxDisplay(NavigationCombo);
            RefreshComboBoxDisplay(LanguageCombo);
        }
        finally
        {
            _loaded = true;
        }
    }

    private static void RefreshComboBoxDisplay(ComboBox comboBox)
    {
        int index = comboBox.SelectedIndex;
        if (index < 0) return;
        comboBox.SelectedIndex = -1;
        if (index < comboBox.Items.Count) comboBox.SelectedIndex = index;
    }

    private void StartupToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        _settings.StartOnBoot = StartupToggle.IsOn;
        _settings.ApplyStartup();
        _settings.Save();
    }

    private void CheckUpdatesToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        _settings.CheckForUpdates = CheckUpdatesToggle.IsOn;
        _settings.Save();
    }

    private void IntervalNumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_loaded) return;
        int seconds = (int)Math.Round(sender.Value);
        if (seconds < AppSettings.MinBackupIntervalSeconds) seconds = AppSettings.MinBackupIntervalSeconds;
        _settings.BackupIntervalSeconds = seconds;
        _settings.Save();
        _ = App.Instance.SetBackupIntervalAsync(seconds);
    }

    private void DefaultFolderBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loaded) return;
        string folder = DefaultFolderBox.Text.Trim();
        if (string.IsNullOrEmpty(folder)) return;
        _settings.DefaultBackupFolder = AppSettings.NormalizeBackupFolder(folder);
        _settings.Save();
    }

    private async void BrowseDefaultFolder_Click(object sender, RoutedEventArgs e)
    {
        FolderPicker picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, new IntPtr(unchecked((long)App.Instance.HomeWindow.AppWindow.Id.Value)));
        StorageFolder folder = await picker.PickSingleFolderAsync();
        if (folder != null) DefaultFolderBox.Text = folder.Path;
    }

    private void CloneRepoCard_Click(object sender, RoutedEventArgs e)
    {
        DataPackage package = new DataPackage();
        package.SetText("git clone https://github.com/TCBOMC/GameSaveBackup");
        Clipboard.SetContent(package);
    }

    private async void IssueCard_Click(object sender, RoutedEventArgs e)
    {
        await Launcher.LaunchUriAsync(new Uri("https://github.com/TCBOMC/GameSaveBackup/issues/new"));
    }
}
