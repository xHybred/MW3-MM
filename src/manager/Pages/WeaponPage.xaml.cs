namespace MW3ModManager;

public partial class WeaponPage : PageBase
{
    public WeaponPage()
    {
        InitializeComponent();
        BindPercent(Hip, c => c.SpreadAccuracy, (c, v) => c.SpreadAccuracy = v);
        BindPercent(Aim, c => c.SpreadAimAccuracy, (c, v) => c.SpreadAimAccuracy = v);
        BindPercent(Bloom, c => c.SpreadBloom, (c, v) => c.SpreadBloom = v);
        BindPercent(Recoil, c => c.RecoilStrength, (c, v) => c.RecoilStrength = v);
        BindPercent(Sway, c => c.SwayStrength, (c, v) => c.SwayStrength = v);
        Bind(Flash, c => !c.FlashEnabled, (c, on) => c.FlashEnabled = !on);
        Bind(Depth, c => c.ViewmodelX, (c, v) => c.ViewmodelX = MathF.Round(v, 1));
        Bind(Side, c => c.ViewmodelZ, (c, v) => c.ViewmodelZ = MathF.Round(v, 1));
        Bind(Rise, c => c.ViewmodelY, (c, v) => c.ViewmodelY = MathF.Round(v, 1));
        Start();
    }
}
