namespace MW3ModManager;

public partial class ViewPage : PageBase
{
    public ViewPage()
    {
        InitializeComponent();
        Bind(Fov, c => c.Fov, (c, v) => c.Fov = v);
        BindPercent(Zoom, c => c.AimZoom, (c, v) => c.AimZoom = v);
        Bind(Custom, c => c.AimEnabled, (c, on) => c.AimEnabled = on);
        Bind(Flat, c => c.AimFlat, (c, on) => c.AimFlat = on);
        Bind(Scale, c => c.Affected, (c, on) => c.Affected = on);
        BindPercent(Flinch, c => c.FlinchStrength, (c, v) => c.FlinchStrength = v);
        BindPercent(Blur, c => c.BlurStrength, (c, v) => c.BlurStrength = v);

        Session.ValuesChanged += Refresh;
        Start();
        Refresh();
    }

    private void Refresh() => Zoom.IsEnabled = Flat.IsEnabled = Session.Config.AimEnabled;
}
