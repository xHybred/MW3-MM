using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace MW3ModManager;

public partial class SettingSlider : UserControl
{
    private const double ThumbWidth = 18;

    private bool _changing;

    public SettingSlider() => InitializeComponent();

    public event Action<double>? Changed;

    public string Label
    {
        get => LabelText.Text;
        set
        {
            LabelText.Text = value;
            AutomationProperties.SetName(Inner, value);
        }
    }

    public string Hint
    {
        get => HintText.Text;
        set
        {
            HintText.Text = value;
            HintText.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public double Minimum { get => Inner.Minimum; set => Inner.Minimum = value; }

    public double Maximum { get => Inner.Maximum; set => Inner.Maximum = value; }

    public double Step
    {
        get => Inner.TickFrequency;
        set
        {
            Inner.TickFrequency = value;
            Inner.SmallChange = value;
            Inner.LargeChange = value * 5;
        }
    }

    /// <summary>What the game ships with, or NaN when no slider position means stock.</summary>
    public double Stock { get; set; } = double.NaN;

    public string Format { get; set; } = "0'%'";

    public string Low
    {
        get => LowText.Text;
        set { LowText.Text = value; Ends.Visibility = Visibility.Visible; }
    }

    public string High
    {
        get => HighText.Text;
        set { HighText.Text = value; Ends.Visibility = Visibility.Visible; }
    }

    public double Value
    {
        get => Inner.Value;
        set
        {
            _changing = true;
            Inner.Value = value;
            _changing = false;
            Render();
        }
    }

    private void Inner_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsInitialized || _changing) return;
        Render();
        Changed?.Invoke(Inner.Value);
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => Inner.Value = Stock;

    private void Lane_SizeChanged(object sender, SizeChangedEventArgs e) => Render();

    private void Render()
    {
        // The range is still half set while the page loads.
        if (Inner.Maximum <= Inner.Minimum || Lane.ActualWidth <= 0) return;

        bool hasStock = !double.IsNaN(Stock);
        bool atStock = hasStock && Math.Abs(Inner.Value - Stock) < Inner.TickFrequency / 2;
        ValueText.Text = Inner.Value.ToString(Format);
        ResetButton.Visibility = hasStock && !atStock ? Visibility.Visible : Visibility.Hidden;

        double from = At(hasStock ? Stock : Inner.Minimum);
        double to = At(Inner.Value);
        Fill.Margin = new Thickness(Math.Min(from, to), 0, 0, 0);
        Fill.Width = Math.Abs(to - from);

        bool inside = hasStock && Stock > Inner.Minimum && Stock < Inner.Maximum;
        StockMark.Visibility = inside ? Visibility.Visible : Visibility.Collapsed;
        StockMark.Margin = new Thickness(from - 1, 0, 0, 0);
    }

    private double At(double value)
    {
        double span = Math.Max(0, Lane.ActualWidth - ThumbWidth);
        return ThumbWidth / 2 + span * (value - Inner.Minimum) / (Inner.Maximum - Inner.Minimum);
    }
}
