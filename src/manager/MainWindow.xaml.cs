using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MW3ModManager;

public partial class MainWindow : Window
{
    private const string Custom = "Custom";

    private readonly Dictionary<object, UIElement> _pages = [];
    private readonly DispatcherTimer _toastTimer = new();
    private Action? _toastAction;
    private bool _presetUpdating;

    public MainWindow()
    {
        InitializeComponent();
        foreach (Preset preset in Presets.All) PresetBox.Items.Add(preset.Name);
        PresetBox.Items.Add(Custom);

        _toastTimer.Tick += (_, _) => HideToast();
        Session.StateChanged += RefreshState;
        Session.ValuesChanged += () => { if (_toastAction is not null) HideToast(); };
        Session.ValuesChanged += RefreshPreset;
        Session.Saved += FlashSaved;
        Session.Notice += (text, action, run) => ShowToast(text, action, run, 5);
        Session.Problem += text => ShowToast(text, "Close", null, 14);
        Updater.Changed += RefreshUpdate;

        SourceInitialized += (_, _) => BlendTitleBar();
        ContentRendered += (_, _) => _ = StartAsync();
        Activated += (_, _) => { if (Session.State is not null && !Session.Busy) _ = Session.RefreshAsync(); };
        StateChanged += (_, _) => Session.Pause(WindowState == WindowState.Minimized);
        Closed += (_, _) =>
        {
            Updater.Cancel();
            Session.Flush();
            Log.Info("Manager closed.");
        };

        NavHome.IsChecked = true;
        RefreshState();
        RefreshPreset();
        if (Session.JustUpdated) ShowDonate("Updated to " + UpdateService.CurrentVersionText);
    }

    private void Donate_Click(object sender, RoutedEventArgs e) => ShowDonate("Donate");

    private void ShowDonate(string title)
    {
        DonateTitle.Text = title;
        DonateOverlay.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() => DonateClose.Focus(), DispatcherPriority.Input);
    }

    private void Kofi_Click(object sender, RoutedEventArgs e) => OpenDonation("https://ko-fi.com/hybred");

    private void Patreon_Click(object sender, RoutedEventArgs e) => OpenDonation("https://www.patreon.com/c/Hybred");

    private void DonateClose_Click(object sender, RoutedEventArgs e) => DonateOverlay.Visibility = Visibility.Collapsed;

    private void OpenDonation(string url)
    {
        DonateOverlay.Visibility = Visibility.Collapsed;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        {
            Session.Fail("Couldn't open " + url, ex);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DonateOverlay.Visibility == Visibility.Visible)
        {
            DonateOverlay.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    private static async Task StartAsync()
    {
        await Session.FindGameAsync();
        if (Session.Config.CheckOnLaunch) await Updater.CheckAsync();
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_pages.TryGetValue(sender, out UIElement? page))
            _pages[sender] = page = MakePage(sender);

        PageTitleText.Text = (string)((RadioButton)sender).Content;
        Host.Content = page;
        PresetBox.Visibility = PresetLabel.Visibility = SavedText.Visibility = IsTuning ? Visibility.Visible : Visibility.Collapsed;
        RefreshBanner();

        if (SystemParameters.ClientAreaAnimation)
            Host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    private bool IsTuning => NavView.IsChecked == true || NavWeapon.IsChecked == true || NavCrosshair.IsChecked == true;

    private UIElement MakePage(object nav)
    {
        if (nav == NavView) return new ViewPage();
        if (nav == NavWeapon) return new WeaponPage();
        if (nav == NavCrosshair) return new CrosshairPage();
        if (nav == NavCoop) return new CoopPage();
        if (nav == NavGraphics) return new GraphicsPage();
        if (nav == NavSettings)
        {
            var settings = new SettingsPage();
            settings.PickFolder += PickFolder;
            return settings;
        }
        var home = new HomePage();
        home.PickFolder += PickFolder;
        return home;
    }

    private void RefreshState()
    {
        InstallState? state = Session.State;
        (string text, string colour) = state switch
        {
            null => ("Looking for the game", "Faint"),
            { GameDir: null } => ("Game not found", "Warn"),
            _ when Session.GameRunning => ("Game running", "Accent"),
            { Installed: false } => ("Mod not installed", "Warn"),
            _ => ("Mod " + InstallState.Number(state.ModVersion) + " installed", "Accent"),
        };
        StatusText.Text = text;
        StatusDot.Fill = (Brush)FindResource(colour);
        RefreshBanner();
    }

    private void RefreshBanner()
    {
        InstallState? state = Session.State;
        bool show = IsTuning && state is not null && !state.Installed;
        Banner.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;

        bool found = state!.GameDir is not null;
        BannerText.Text = found ? "These settings need the mod in your game folder." : "The game wasn't found.";
        BannerButton.Content = found ? "Install mod" : "Choose folder";
        BannerButton.IsEnabled = !Session.Busy;
    }

    private void Banner_Click(object sender, RoutedEventArgs e)
    {
        if (Session.State?.GameDir is null) PickFolder();
        else _ = Session.InstallModAsync();
    }

    private void RefreshUpdate()
    {
        ReleaseInfo? release = Updater.Available;
        UpdatePill.Visibility = release is null ? Visibility.Collapsed : Visibility.Visible;
        if (release is not null) UpdatePill.Content = "Update to " + release.Version.ToString(3);
    }

    private void UpdatePill_Click(object sender, RoutedEventArgs e) => NavSettings.IsChecked = true;

    private void RefreshPreset()
    {
        string name = Presets.All.FirstOrDefault(p => Session.Config.MatchesFeatureValues(p.Values))?.Name ?? Custom;
        if ((string?)PresetBox.SelectedItem == name) return;
        _presetUpdating = true;
        PresetBox.SelectedItem = name;
        _presetUpdating = false;
    }

    private void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_presetUpdating) return;
        Preset? preset = Presets.All.FirstOrDefault(p => p.Name == (string?)PresetBox.SelectedItem);
        if (preset is not null) Session.ApplyPreset(preset);
        else if (!Session.RestoreOwn()) RefreshPreset();
    }

    private async void PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Pick the Modern Warfare 3 folder" };
        if (Session.State?.GameDir is string current) dialog.InitialDirectory = current;
        if (dialog.ShowDialog(this) != true) return;

        if (!GameLocator.IsGameFolder(dialog.FolderName))
        {
            Log.Warn("Rejected game folder: " + dialog.FolderName);
            ShowToast("There's no " + GameLocator.ExeName + " in that folder", "Close", null, 10);
            return;
        }
        Log.Info("Game folder set to " + dialog.FolderName + ".");
        Session.RememberGameDir(dialog.FolderName);
        await Session.SetGameDirAsync(dialog.FolderName);
    }

    private void FlashSaved()
    {
        var fade = new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.4))),
                new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.7))),
            },
        };
        SavedText.BeginAnimation(OpacityProperty, fade);
    }

    private void ShowToast(string text, string? action, Action? run, double seconds)
    {
        ToastText.Text = text;
        ToastButton.Content = action;
        ToastButton.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        Toast.Padding = action is null ? new Thickness(18, 8, 18, 8) : new Thickness(18, 8, 8, 8);
        Toast.Visibility = Visibility.Visible;
        _toastAction = run;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        _toastTimer.Start();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        Toast.Visibility = Visibility.Collapsed;
        _toastAction = null;
    }

    private void Toast_Click(object sender, RoutedEventArgs e)
    {
        Action? run = _toastAction;
        HideToast();
        run?.Invoke();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll")]
    private static extern int SetWindowThemeAttribute(IntPtr window, int attribute, ref ulong options, int size);

    /// <summary>Gives the Windows title bar the sidebar's colour and hides its text.</summary>
    private void BlendTitleBar()
    {
        IntPtr window = new WindowInteropHelper(this).Handle;
        int dark = 1;
        DwmSetWindowAttribute(window, 20, ref dark, sizeof(int));

        // Only Windows 11 takes a colour. Windows 10 keeps its dark bar and title.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        Color rail = ((SolidColorBrush)FindResource("Rail")).Color;
        int colour = rail.R | rail.G << 8 | rail.B << 16;
        DwmSetWindowAttribute(window, 35, ref colour, sizeof(int));
        ulong hideTextAndIcon = 0x3UL | 0x3UL << 32;
        SetWindowThemeAttribute(window, 1, ref hideTextAndIcon, sizeof(ulong));
    }
}
