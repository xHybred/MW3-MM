using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace MW3ModManager;

public partial class SettingsPage : PageBase
{
    public SettingsPage()
    {
        InitializeComponent();
        Bind(Auto, c => c.CheckOnLaunch, (c, on) => c.CheckOnLaunch = on);
        Bind(Intro, c => c.SkipIntro, (c, on) => c.SkipIntro = on);
        OnToggled(Intro, on => _ = SetIntroAsync(on));

        Session.StateChanged += Refresh;
        Updater.Changed += RefreshUpdate;
        Start();
        Refresh();
        RefreshUpdate();
    }

    /// <summary>Asks the window for the folder picker.</summary>
    public event Action? PickFolder;

    private void Refresh()
    {
        InstallState? state = Session.State;
        bool free = state?.GameDir is not null && !Session.Busy && !Session.GameRunning;

        ModRow.Tag = state is not { Installed: true } ? "Not installed"
            : state.UpdatePending ? $"{InstallState.Number(state.ModVersion)} installed, {InstallState.Number(state.BundledVersion)} ready"
            : InstallState.Number(state.ModVersion) + " installed";
        if (Session.GameRunning) ModRow.Tag += ". Close the game to change it.";
        InstallButton.Content = state?.UpdatePending == true ? "Update" : "Install";
        InstallButton.Visibility = state is { Installed: true, UpdatePending: false } ? Visibility.Collapsed : Visibility.Visible;
        InstallButton.IsEnabled = free && state?.BundledVersion is not null;
        RemoveButton.Visibility = state?.Installed == true ? Visibility.Visible : Visibility.Collapsed;
        RemoveButton.IsEnabled = free;

        FolderRow.Tag = state?.GameDir ?? "Not found";
        OpenGameButton.IsEnabled = state?.GameDir is not null;
        bool started = state?.Coop.Exists == true;
        Intro.IsEnabled = free && started;
        Intro.Tag = Session.GameRunning ? "Close the game to change this."
            : started || state?.GameDir is null ? "Starts the game at the main menu." : "Start the game once to use this.";
    }

    private void RefreshUpdate()
    {
        UpdateRow.Header = "MW3 Mod Manager " + UpdateService.CurrentVersionText;
        UpdateRow.Tag = Updater.Status;
        UpdateButton.Content = Updater.Busy ? "Cancel" : Updater.Available is null ? "Check for updates" : "Install update";
        UpdateButton.Style = (Style)FindResource(!Updater.Busy && Updater.Available is not null ? "Primary" : typeof(System.Windows.Controls.Button));
    }

    private async Task SetIntroAsync(bool skip)
    {
        bool done = await Session.ChangeAsync("Skip intro: " + skip + ".", "Couldn't change the intro",
            dir => IntroOption.SetSkip(dir, skip));
        if (done) return;

        Session.Config.SkipIntro = !skip;
        Session.Touch();
        Quietly(() => Intro.IsChecked = !skip);
    }

    private void Install_Click(object sender, RoutedEventArgs e) => _ = Session.InstallModAsync();

    private void Remove_Click(object sender, RoutedEventArgs e) => _ = Session.RemoveModAsync();

    private void Folder_Click(object sender, RoutedEventArgs e) => PickFolder?.Invoke();

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        if (Updater.Busy) Updater.Cancel();
        else if (Updater.Available is null) _ = Updater.CheckAsync();
        else _ = Updater.InstallAsync();
    }

    private void OpenGame_Click(object sender, RoutedEventArgs e) => Open(Session.State!.GameDir!);

    private void Logs_Click(object sender, RoutedEventArgs e) => Open(ModConfig.LogDir);

    private void Data_Click(object sender, RoutedEventArgs e) => Open(ModConfig.DataDir);

    private void GitHub_Click(object sender, RoutedEventArgs e) => Open("https://github.com/" + UpdateService.Repository);

    private static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        {
            Session.Fail("Couldn't open " + target, ex);
        }
    }
}
