using System.Windows;
using System.Windows.Media;

namespace MW3ModManager;

public sealed class CrosshairIcon : FrameworkElement
{
    private ModConfig _config = new();

    public int Kind { set => _config = new ModConfig { CrosshairStyle = value }; }

    public ModConfig Config { set { _config = value; InvalidateVisual(); } }

    /// <summary>Screen units per 1080p pixel.</summary>
    public double Unit { get; set; } = 1.7;

    protected override void OnRender(DrawingContext dc)
    {
        if (_config.CrosshairShow) Draw(dc, new Point(ActualWidth / 2, ActualHeight / 2), Unit, _config);
    }

    private static void Draw(DrawingContext dc, Point c, double unit, ModConfig config)
    {
        double size = config.CrosshairSize * unit;
        dc.PushOpacity(config.CrosshairOpacity);
        Brush white = Brushes.White;
        var edge = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0));

        if (config.CrosshairStyle == 2)
        {
            double radius = 13.9 * size, thick = 2.2 * unit;
            foreach (var (pen, _) in new[] { (new Pen(edge, thick + 2 * unit), 0), (new Pen(white, thick), 1) })
            {
                for (int i = 0; i < 4; ++i)
                {
                    double from = i * Math.PI / 2 + 0.20, to = (i + 1) * Math.PI / 2 - 0.20;
                    var arc = new StreamGeometry();
                    using (var g = arc.Open())
                    {
                        g.BeginFigure(new Point(c.X + radius * Math.Cos(from), c.Y + radius * Math.Sin(from)), false, false);
                        g.ArcTo(new Point(c.X + radius * Math.Cos(to), c.Y + radius * Math.Sin(to)),
                            new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                    }
                    dc.DrawGeometry(null, pen, arc);
                }
            }
            dc.DrawEllipse(edge, null, c, 1.6 * size + unit, 1.6 * size + unit);
            dc.DrawEllipse(white, null, c, 1.6 * size, 1.6 * size);
        }
        else
        {
            bool sharp = config.CrosshairStyle == 1;
            double gap = 3.5 * size, length = 6.5 * size, thick = (sharp ? 2.5 : 2) * unit;
            if (!sharp) gap = 7 * size;
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                Point a = new(c.X + dx * gap, c.Y + dy * gap), b = new(c.X + dx * (gap + length), c.Y + dy * (gap + length));
                var bar = new Rect(a, b);
                bar.Inflate(dx == 0 ? thick / 2 : 0, dy == 0 ? thick / 2 : 0);
                var border = bar;
                border.Inflate(unit, unit);
                if (sharp) dc.DrawRectangle(edge, null, border);
                dc.DrawRectangle(white, null, bar);
            }
            if (sharp)
            {
                dc.DrawEllipse(edge, null, c, size + unit, size + unit);
                dc.DrawEllipse(white, null, c, size, size);
            }
        }
        dc.Pop();
    }
}
