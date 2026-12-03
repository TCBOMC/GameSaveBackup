using Microsoft.UI;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace GameSaveBackup.Services;

internal static class TitleBarHelper
{
    // 参照 WinUI Gallery：窗口运行中切换主题时，标题栏三键颜色不会自动更新，需手动设置
    public static void ApplySystemThemeToCaptionButtons(Window window, ElementTheme currentTheme)
    {
        if (window.AppWindow == null) return;

        Color foreground = currentTheme == ElementTheme.Dark ? Colors.White : Colors.Black;
        window.AppWindow.TitleBar.ButtonForegroundColor = foreground;
        window.AppWindow.TitleBar.ButtonHoverForegroundColor = foreground;

        Color hoverBackground = currentTheme == ElementTheme.Dark
            ? Color.FromArgb(24, 255, 255, 255)
            : Color.FromArgb(24, 0, 0, 0);
        window.AppWindow.TitleBar.ButtonHoverBackgroundColor = hoverBackground;
    }
}
