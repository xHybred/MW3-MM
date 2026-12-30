using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MW3ModManager;

public sealed class RowPanel : StackPanel
{
    private static readonly Pen Line = MakePen();

    private static Pen MakePen()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x27, 0x2D, 0x29)), 1);
        pen.Freeze();
        return pen;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        InvalidateVisual();
        return base.ArrangeOverride(arrangeSize);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double y = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (y > 0) dc.DrawLine(Line, new Point(20, y), new Point(Math.Max(20, ActualWidth - 20), y));
            y += child.DesiredSize.Height;
        }
    }
}
