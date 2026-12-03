using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace GameSaveBackup.Services;

public static class CardHoverHelper
{
    private sealed class OriginalBrushes
    {
        public Brush Background;
        public Brush BorderBrush;
    }

    public static void Enter(Border card, bool changeBorder)
    {
        if (card == null) return;
        card.Tag = new OriginalBrushes { Background = card.Background, BorderBrush = card.BorderBrush };
        if (TryGetBrush(card, "CardHoverBackgroundBrush", out Brush background)) card.Background = background;
        if (changeBorder && TryGetBrush(card, "CardHoverBorderBrush", out Brush border)) card.BorderBrush = border;
    }

    public static void Leave(Border card, bool changeBorder)
    {
        if (card?.Tag is not OriginalBrushes original) return;
        card.Background = original.Background;
        if (changeBorder) card.BorderBrush = original.BorderBrush;
        card.Tag = null;
    }

    private static bool TryGetBrush(Border card, string key, out Brush brush)
    {
        ResourceDictionary resources = Application.Current.Resources;
        string themeKey = new AccessibilitySettings().HighContrast
            ? "HighContrast"
            : card.ActualTheme == ElementTheme.Dark ? "Dark" : "Light";
        if (resources.ThemeDictionaries.TryGetValue(themeKey, out object dict) && dict is ResourceDictionary themeDict && themeDict.TryGetValue(key, out object value) && value is Brush result)
        {
            brush = result;
            return true;
        }
        brush = null;
        return false;
    }
}
