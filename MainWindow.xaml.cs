using System;
using System.Collections.Specialized;
using System.IO;
using GameSaveBackup.Models;
using GameSaveBackup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace GameSaveBackup;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SetBackdrop();
        TaskList.ItemsSource = App.Instance.Config.Tasks;
        App.Instance.Config.Tasks.CollectionChanged += Tasks_CollectionChanged;
        UpdateEmptyState();
        SetWindowIcon();
    }

    private void SetBackdrop()
    {
        try
        {
            SystemBackdrop = new MicaBackdrop();
        }
        catch (Exception ex)
        {
            AppLogger.Write("云母背景设置失败: " + ex.Message);
        }
    }

    private void SetWindowIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            AppWindow.SetIcon(iconPath);
        }
        catch (Exception ex)
        {
            AppLogger.Write("窗口图标设置失败: " + ex.Message);
        }
    }

    private void Tasks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateEmptyState();
    }

    private void UpdateEmptyState()
    {
        bool empty = App.Instance.Config.Tasks.Count == 0;
        EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        TaskList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.OpenEditor(null);
    }

    private void EditButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BackupTask task) App.Instance.OpenEditor(task);
    }
}
