using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GameSaveBackup.Services;

public static class CardHoverHelper
{
    public static void Enter(Border card) => SetOverlayOpacity(card, 1);

    public static void Leave(Border card) => SetOverlayOpacity(card, 0);

    private static void SetOverlayOpacity(Border card, double opacity)
    {
        if (card == null) return;
        if (FindByName(card, "HoverOverlay") is Border overlay) overlay.Opacity = opacity;
    }

    private static DependencyObject FindByName(DependencyObject root, string name)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element && element.Name == name) return element;
            if (FindByName(child, name) is DependencyObject found) return found;
        }
        return null;
    }
}
