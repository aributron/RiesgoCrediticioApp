using Avalonia;
using Avalonia.Controls;

namespace RiesgoFiscalApp.Controls;

// Columnas de igual ancho con filas de altura natural; se apilan en espacios reducidos.
public sealed class ResponsiveGridPanel : Panel
{
    public double MinimumItemWidth { get; set; } = 300;
    public double Gap { get; set; } = 12;

    private int Columns(double width) => double.IsFinite(width)
        ? Math.Max(1, Math.Min(Children.Count, (int)Math.Floor((width + Gap) / (MinimumItemWidth + Gap))))
        : 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = Columns(availableSize.Width);
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumItemWidth;
        var itemWidth = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        double height = 0, rowHeight = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(itemWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, Children[i].DesiredSize.Height);
            if ((i + 1) % columns == 0 || i == Children.Count - 1)
            {
                height += rowHeight + (i == Children.Count - 1 ? 0 : Gap);
                rowHeight = 0;
            }
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        var itemWidth = Math.Max(0, (finalSize.Width - Gap * (columns - 1)) / columns);
        double y = 0;
        for (var start = 0; start < Children.Count; start += columns)
        {
            var count = Math.Min(columns, Children.Count - start);
            var rowHeight = Children.Skip(start).Take(count).Max(child => child.DesiredSize.Height);
            for (var column = 0; column < count; column++)
                Children[start + column].Arrange(new Rect(column * (itemWidth + Gap), y, itemWidth, rowHeight));
            y += rowHeight + Gap;
        }
        return finalSize;
    }
}
