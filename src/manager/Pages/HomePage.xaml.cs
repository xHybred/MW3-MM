using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace MW3ModManager;

public partial class HomePage : PageBase
{
    private readonly List<(Preset Preset, RadioButton Tile)> _tiles = [];

    public HomePage()
    {
        InitializeComponent();
        foreach (Preset preset in Presets.All) AddTile(preset);

        Session.StateChanged += RefreshState;
        Session.ValuesChanged += RefreshValues;
        Session.ValuesReplaced += RefreshValues;
        RefreshState();
        RefreshValues();
    }

    /// <summary>Asks the window for the folder picker.</summary>
    public event Action? PickFolder;

    // A short window gives the presets the room instead.
    private void Page_SizeChanged(object sender, SizeChangedEventArgs e) =>
        Hero.Height = Math.Clamp(e.NewSize.Height - 280, 208, 316);

    private void AddTile(Preset preset)
    {
        var tile = new RadioButton
        {
            Style = (Style)FindResource("Tile"),
            GroupName = "Preset",
            Margin = new Thickness(6, 0, 6, 0),
            Padding = new Thickness(16, 12, 14, 16),
            Content = new StackPanel
            {
                Children =
                {
                    new CrosshairIcon
                    {
                        Config = preset.Values, Unit = 1.3, Width = 40, Height = 40,
                        HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-2, 0, 0, 8),
                    },
                    new TextBlock { Text = preset.Name, FontWeight = FontWeights.SemiBold, FontSize = 15 },
                    new TextBlock { Text = $"{preset.Values.Fov:0}° FOV", Style = (Style)FindResource("Desc"), Margin = new Thickness(0, 2, 0, 0) },
                    new TextBlock { Text = preset.Description, Style = (Style)FindResource("Desc"), Margin = new Thickness(0, 6, 0, 0) },
                },
            },
        };
        AutomationProperties.SetName(tile, preset.Name);
        tile.Checked += (_, _) =>
        {
            if (!Session.Config.MatchesFeatureValues(preset.Values)) Session.ApplyPreset(preset);
        };
        _tiles.Add((preset, tile));
        PresetGrid.Children.Add(tile);
    }

    private void RefreshValues()
    {
        foreach (var (preset, tile) in _tiles)
            tile.IsChecked = Session.Config.MatchesFeatureValues(preset.Values);
    }

    private void RefreshState()
    {
        InstallState? state = Session.State;
        bool ready = state?.GameDir is not null;
        MainButton.Visibility = state is null ? Visibility.Hidden : Visibility.Visible;
        MainButton.IsEnabled = !Session.Busy && !Session.GameRunning;
        SecondButton.Visibility = ready && (!state!.Installed || state.UpdatePending) ? Visibility.Visible : Visibility.Collapsed;
        SecondButton.IsEnabled = !Session.Busy && !Session.GameRunning;

        (TitleText.Text, DetailText.Text, MainButton.Content) = state switch
        {
            null => ("Modern Warfare 3", "", ""),
            { GameDir: null } => ("Game not found", "Pick the folder that has iw5sp.exe in it.", "Choose folder"),
            { BundledVersion: null, Installed: false } => ("Mod file missing", "MW3Mod.dll isn't next to the manager. Install the manager again.", "Install mod"),
            { Installed: false } => ("Install the mod", Session.GameRunning ? "Close the game first." : "", "Install mod"),
            { UpdatePending: true } => ("Mod update ready", Session.GameRunning ? "Close the game to update." : $"You have {InstallState.Number(state.ModVersion)}. This one is {InstallState.Number(state.BundledVersion)}.", "Update mod"),
            _ when Session.GameRunning => ("Game running", "", "Playing"),
            _ => ("Ready to play", "You can change settings while you play.", "Play"),
        };
        DetailText.Visibility = DetailText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (state is { BundledVersion: null, Installed: false, GameDir: not null }) MainButton.IsEnabled = false;
    }

    private void Main_Click(object sender, RoutedEventArgs e)
    {
        if (Session.State is not { } state) return;
        if (state.GameDir is null) PickFolder?.Invoke();
        else if (!state.Installed || state.UpdatePending) _ = Session.InstallModAsync();
        else Play();
    }

    private void Second_Click(object sender, RoutedEventArgs e) => Play();

    private static void Play()
    {
        Session.Flush();
        try
        {
            Process.Start(new ProcessStartInfo("steam://rungameid/42680") { UseShellExecute = true });
            Session.Tell("Starting the game through Steam");
        }
        catch (Win32Exception ex)
        {
            Session.Fail("Couldn't start the game", ex);
        }
    }
}
