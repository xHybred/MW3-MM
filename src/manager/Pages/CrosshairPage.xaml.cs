using System.Windows;
using System.Windows.Controls;

namespace MW3ModManager;

public partial class CrosshairPage : PageBase
{
    public CrosshairPage()
    {
        InitializeComponent();
        Bind(Show, c => c.CrosshairShow, (c, on) => c.CrosshairShow = on);
        BindPercent(Size, c => c.CrosshairSize, (c, v) => c.CrosshairSize = v);
        BindPercent(Opacity100, c => c.CrosshairOpacity, (c, v) => c.CrosshairOpacity = v);
        Bind(Always, c => c.CrosshairAlwaysShow, (c, on) => c.CrosshairAlwaysShow = on);
        Bind(Dynamic, c => c.CrosshairDynamic, (c, on) => c.CrosshairDynamic = on);

        Session.ValuesChanged += Refresh;
        Session.ValuesReplaced += Refresh;
        Start();
        Refresh();
    }

    private RadioButton[] Styles => [Game, Sharp, Halo];

    private void Refresh()
    {
        ModConfig config = Session.Config;
        Styles[config.CrosshairStyle].IsChecked = true;
        Size.IsEnabled = Opacity100.IsEnabled = config.CrosshairShow;
        Always.IsEnabled = config.CrosshairShow && config.CrosshairStyle != 0;
        Dynamic.IsEnabled = config.CrosshairShow && config.CrosshairStyle == 0;
        Live.Config = config;
    }

    // The picture is the middle third of a screen, 640 wide at 1080p.
    private void Shot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        Shot.Height = Math.Round(e.NewSize.Width * 9 / 16);
        Live.Unit = e.NewSize.Width / 640;
        Live.InvalidateVisual();
    }

    private void Style_Checked(object sender, RoutedEventArgs e)
    {
        int style = Array.IndexOf(Styles, sender);
        if (style < 0 || style == Session.Config.CrosshairStyle) return;
        Session.Config.CrosshairStyle = style;
        Session.Touch();
    }
}
