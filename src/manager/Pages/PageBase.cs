using System.Windows;
using System.Windows.Controls;

namespace MW3ModManager;

/// <summary>Connects controls to the shared settings, in both directions.</summary>
public class PageBase : UserControl
{
    private readonly List<Action> _pull = [];
    private bool _pulling;

    protected void Bind(SettingSlider slider, Func<ModConfig, double> read, Action<ModConfig, float> write)
    {
        slider.Changed += value => { write(Session.Config, (float)value); Session.Touch(); };
        _pull.Add(() => slider.Value = read(Session.Config));
    }

    /// <summary>A slider that shows a 0 to 1 setting as a percentage.</summary>
    protected void BindPercent(SettingSlider slider, Func<ModConfig, float> read, Action<ModConfig, float> write) =>
        Bind(slider, c => Math.Round(read(c) * 100), (c, value) => write(c, MathF.Round(value) / 100f));

    protected void Bind(CheckBox box, Func<ModConfig, bool> read, Action<ModConfig, bool> write)
    {
        OnToggled(box, on => { write(Session.Config, on); Session.Touch(); });
        _pull.Add(() => box.IsChecked = read(Session.Config));
    }

    /// <summary>Runs only for changes the player makes.</summary>
    protected void OnToggled(CheckBox box, Action<bool> changed)
    {
        void Handle(object sender, RoutedEventArgs e) { if (!_pulling) changed(box.IsChecked == true); }
        box.Checked += Handle;
        box.Unchecked += Handle;
    }

    /// <summary>Sets controls from code without counting it as a change.</summary>
    protected void Quietly(Action action)
    {
        _pulling = true;
        action();
        _pulling = false;
    }

    /// <summary>Call once, after the controls are bound.</summary>
    protected void Start()
    {
        void Pull() => Quietly(() => { foreach (Action pull in _pull) pull(); });
        Session.ValuesReplaced += Pull;
        Pull();
    }
}
