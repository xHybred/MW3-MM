using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows;
using System.Xml;

namespace MW3ModManager;

public partial class CoopPage : PageBase
{
    private int? _cap;

    public CoopPage()
    {
        InitializeComponent();
        Bind(EndOnDeath, c => c.CoopEndOnDeath, (c, on) => c.CoopEndOnDeath = on);
        OnToggled(Lock, on => _ = SetLockAsync(on));
        Session.StateChanged += Refresh;
        Start();
        Refresh();
    }

    private void Refresh()
    {
        CoopConfig.State? state = Session.State?.Coop;
        bool exists = state?.Exists == true;
        CapBox.IsEnabled = ApplyButton.IsEnabled = Lock.IsEnabled = exists && !Session.Busy && !Session.GameRunning;
        if (!Session.Busy) Quietly(() => Lock.IsChecked = state?.ReadOnly == true);
        if (_cap != state?.FrameCap)
        {
            _cap = state?.FrameCap;
            CapBox.SelectedIndex = _cap == 120 ? 1 : 0;
        }
        bool installed = Session.State?.Installed == true;
        EndOnDeath.IsEnabled = installed;
        EndOnDeath.Tag = installed
            ? "Closes your game when the match is over for you, so the host isn't left with a ghost teammate. Works when you're not the host."
            : "Install the mod to use this.";

        ConfigText.Text = Session.State?.GameDir is null ? "Choose your game folder in Settings first."
            : !exists ? "Start the game once, then come back here."
            : Session.GameRunning ? "Close the game to change the first two."
            : state is { FrameCap: 60 or 120, Vsync: "1", MaxPackets: "100", PacketDup: "2" }
                ? $"The co-op game settings are on, capped at {state.FrameCap} FPS."
                : "The co-op game settings aren't on yet.";
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        int cap = CapBox.SelectedIndex == 1 ? 120 : CoopConfig.DefaultFrameCap;
        await Session.ChangeAsync($"Co-op settings requested with a {cap} FPS cap.", "Couldn't change the co-op settings",
            dir => CoopConfig.Apply(dir, cap), "Co-op settings applied");
    }

    private async Task SetLockAsync(bool on)
    {
        await Session.ChangeAsync("config.cfg read-only: " + on + ".", "Couldn't lock the settings",
            dir => CoopConfig.SetReadOnly(dir, on));
        Refresh();
    }

    private void Check_Click(object sender, RoutedEventArgs e) => _ = RunAsync("Check", NetworkTools.CheckAsync);

    private void Fix_Click(object sender, RoutedEventArgs e) => _ = RunAsync("Fix", NetworkTools.FixAsync);

    private async Task RunAsync(string name, Func<string?, IProgress<string>?, CancellationToken, Task<string>> work)
    {
        CheckButton.IsEnabled = FixButton.IsEnabled = false;
        ResultPanel.Visibility = Visibility.Visible;
        ReportPanel.Visibility = Visibility.Collapsed;
        ResultText.Text = "Checking your connection...";
        Log.Info("Network " + name + " requested.");
        try
        {
            string? dir = Session.State?.GameDir;
            var progress = new Progress<string>(text => { if (ReportPanel.Visibility != Visibility.Visible) ResultText.Text = text; });
            string report = await Task.Run(() => work(dir, progress, CancellationToken.None));
            ReportBox.Text = report;
            ReportPanel.Visibility = Visibility.Visible;
            ResultText.Text = Summary(report, name == "Fix");
            Log.Info("Network " + name + " finished. " + report.Replace(Environment.NewLine, " | "));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException
            or SocketException or TaskCanceledException or XmlException or Win32Exception)
        {
            Log.Error("Network " + name + " failed", ex);
            ResultText.Text = "That didn't work. " + ex.Message;
        }
        finally
        {
            CheckButton.IsEnabled = FixButton.IsEnabled = true;
        }
    }

    private static string Summary(string report, bool fix)
    {
        bool Has(string text) => report.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("No active IPv4")) return "You don't seem to be connected to a network.";
        string firewall = fix && !Has("Firewall: allowed") ? " Windows Firewall wasn't changed, so run this again and allow it." : "";
        const string Forward = "Forward TCP and UDP ports 3074 and 27014-27050 to this PC in its settings.";
        if (Has("CGNAT: likely"))
            return "Your internet provider shares one address between customers (CGNAT), so opening ports won't help. Let your partner host, or use a VPN you both join." + firewall;
        if (Has("Double NAT"))
            return "There's another router between yours and the internet, so opening ports won't help. Put one of them in bridge mode. If you only have one, let your partner host or use a VPN you both join." + firewall;
        if (Has("UPnP: no Internet Gateway Device"))
            return "Your router didn't answer. " + Forward + firewall;
        if (Has("Adapter warning"))
            return "Windows is using a VPN or virtual network. Turn it off and check again.";
        if (!fix) return "Your router can open the ports. Press Fix connection to do it.";
        if (Has(" 0 added")) return "Your router refused to open the ports. " + Forward + firewall;
        if (!Has(" 0 failed")) return "Your router only opened some of the ports. " + Forward + firewall;
        return firewall.Length > 0 ? "Your router opened the ports." + firewall : "Done. Your partner should run this too.";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ReportBox.Text);
            Session.Tell("Report copied");
        }
        catch (COMException ex)
        {
            Session.Fail("Couldn't copy the report", ex);
        }
    }
}
