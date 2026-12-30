using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MW3ModManager;

public partial class GraphicsPage : PageBase
{
    private CancellationTokenSource? _download;

    public GraphicsPage()
    {
        InitializeComponent();
        Session.StateChanged += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        InstallState? state = Session.State;
        bool free = state?.GameDir is not null && !Session.Busy && !Session.GameRunning;
        bool known = state?.Renderer != Renderer.Unknown;

        if (_download is null)
        {
            Quietly(() =>
            {
                D3d9.IsChecked = state?.Renderer == Renderer.Direct3D9;
                D3d11.IsChecked = state?.Renderer == Renderer.Direct3D11;
                Vulkan.IsChecked = state?.Renderer == Renderer.Vulkan;
            });
            RendererText.Text = state?.GameDir is null ? "Choose your game folder in Settings first."
                : Session.GameRunning ? "Close the game to change these."
                : !known ? "Another program's d3d9.dll is in the game folder. Remove it to choose a renderer here."
                : state.Renderer == Renderer.Direct3D11 ? "Using dgVoodoo " + state.RendererVersion
                : state.Renderer == Renderer.Vulkan ? "Using DXVK"
                : state.ReShade ? "Remove ReShade to use Vulkan." : "";
        }

        foreach (RadioButton tile in new[] { D3d9, D3d11, Vulkan })
        {
            tile.IsEnabled = free && known && (tile != Vulkan || state?.ReShade != true);
            tile.Opacity = tile.IsEnabled || tile.IsChecked == true ? 1 : 0.45;
        }
        FileButton.IsEnabled = free && known;
        FileButton.Visibility = _download is null ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = _download is null ? Visibility.Collapsed : Visibility.Visible;

        bool installed = state?.ReShade == true;
        ReShadeRow.Header = installed ? "Installed " + state!.ReShadeVersion : "Not installed";
        ReShadeRow.Tag = installed || state?.GameDir is null ? null : state.ReShadeBlocker ?? "Comes with presets and shaders.";
        ReShadeButton.Content = installed ? "Remove" : "Install";
        ReShadeButton.IsEnabled = free && (installed || state?.ReShadeBlocker is null);
    }

    private async void Renderer_Checked(object sender, RoutedEventArgs e)
    {
        Renderer wanted = sender == D3d11 ? Renderer.Direct3D11 : sender == Vulkan ? Renderer.Vulkan : Renderer.Direct3D9;
        if (_download is not null || Session.State is null || Session.State.Renderer == wanted) return;

        using var cancel = new CancellationTokenSource();
        _download = cancel;
        RendererText.Text = wanted == Renderer.Direct3D9 ? "Changing..." : "Downloading...";
        var progress = new Progress<double>(share =>
        {
            if (_download is not null) RendererText.Text = $"Downloading... {share:P0}";
        });
        await Session.SwitchRendererAsync(wanted, progress, cancel.Token);
        _download = null;
        Refresh();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _download?.Cancel();

    private async void File_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Pick the 64-bit d3d9.dll from DXVK or dgVoodoo 2",
            Filter = "d3d9.dll|d3d9.dll|DLL files|*.dll",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        string file = dialog.FileName;
        await Session.ChangeAsync("Renderer from file: " + file + ".", "Couldn't use that file",
            dir => RuntimeInstaller.ReplaceRenderer(dir, file, FindConf(file)), "Renderer changed");
    }

    // The zip keeps the conf at its root, often a few levels above the DLL.
    private static string? FindConf(string dll)
    {
        string? folder = Path.GetDirectoryName(dll);
        for (int depth = 0; depth < 4 && folder is not null; ++depth)
        {
            string conf = Path.Combine(folder, RuntimeInstaller.DgVoodooConfName);
            if (File.Exists(conf)) return conf;
            folder = Path.GetDirectoryName(folder);
        }
        return null;
    }

    private async void ReShade_Click(object sender, RoutedEventArgs e)
    {
        if (Session.State?.ReShade == true)
            await Session.ChangeAsync("ReShade remove requested.", "Couldn't remove ReShade",
                dir => RuntimeInstaller.RemoveReShade(dir), "ReShade removed");
        else
            await Session.ChangeAsync("ReShade install requested.", "Couldn't install ReShade",
                dir => RuntimeInstaller.InstallReShade(dir), "ReShade installed");
    }
}
