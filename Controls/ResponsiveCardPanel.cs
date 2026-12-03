using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace GameSaveBackup.Controls;

public sealed class ResponsiveCardPanel : Panel
{
    private const double MinimumCellWidth = 316;
    private const double CellHeight = 176;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? MinimumCellWidth : availableSize.Width;
        int columns = GetColumnCount(width);
        double cellWidth = Math.Max(MinimumCellWidth, width / columns);
        foreach (UIElement child in Children) child.Measure(new Size(cellWidth, CellHeight));
        return new Size(columns * cellWidth, GetTotalHeight(columns));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = double.IsInfinity(finalSize.Width) ? MinimumCellWidth : finalSize.Width;
        int columns = GetColumnCount(width);
        double cellWidth = Math.Max(MinimumCellWidth, width / columns);
        for (int i = 0; i < Children.Count; i++)
        {
            int row = i / columns;
            int column = i % columns;
            Children[i].Arrange(new Rect(column * cellWidth, row * CellHeight, cellWidth, CellHeight));
        }
        return new Size(columns * cellWidth, GetTotalHeight(columns));
    }

    private static int GetColumnCount(double width)
    {
        return Math.Max(1, (int)Math.Floor(width / MinimumCellWidth));
    }

    private double GetTotalHeight(int columns)
    {
        if (Children.Count == 0) return 0;
        int rows = (Children.Count + columns - 1) / columns;
        return rows * CellHeight;
    }
}
