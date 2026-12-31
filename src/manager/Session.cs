using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace MW3ModManager;

public enum Renderer { Direct3D9, Direct3D11, Vulkan, Unknown }

/// <summary>What is on disk in the game folder at one moment.</summary>
public sealed record InstallState(
    string? GameDir,
    string? ModVersion,
    string? BundledVersion,
    Renderer Renderer,
    string? RendererVersion,
    bool ReShade,
    string? ReShadeVersion,
    string? ReShadeBlocker,
    CoopConfig.State Coop)
{
    public bool Installed => ModVersion is not null;

    public bool UpdatePending => Installed && BundledVersion is not null && ModVersion != BundledVersion;

    public static string Number(string? version) => version is null ? "" : version["MW3Mod ".Length..];
}

/// <summary>
/// The settings and game state every page shares. Events are raised on the UI
/// thread; disk and process work runs off it.
/// </summary>
internal static class Session
{
    private static readonly object DiskGate = new();
    private static readonly DispatcherTimer SaveTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private static readonly DispatcherTimer GameTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private static ModConfig? _undo;
    private static ModConfig? _own;
    private static bool _looking;

    public static ModConfig Config { get; private set; } = new();

    public static InstallState? State { get; private set; }

    public static bool GameRunning { get; private set; }

    /// <summary>True while files in the game folder are being changed.</summary>
    public static bool Busy { get; private set; }

    /// <summary>A setting changed, by hand or by a preset.</summary>
    public static event Action? ValuesChanged;

    /// <summary>All settings were replaced, so controls have to read them again.</summary>
    public static event Action? ValuesReplaced;

    public static event Action? StateChanged;

    public static event Action? Saved;

    public static event Action<string, string?, Action?>? Notice;

    public static event Action<string>? Problem;

    /// <summary>True on the first start after an update, never on a fresh install.</summary>
    public static bool JustUpdated { get; private set; }

    public static void Load()
    {
        bool firstRun = !File.Exists(ModConfig.SettingsPath);
        Config = ModConfig.Load();
        Config.DropOldSwitches();
        SaveTimer.Tick += (_, _) => Flush();
        GameTimer.Tick += (_, _) => _ = LookForGameAsync();
        bool known = Version.TryParse(Config.LastVersion, out Version? last);
        if (!known || last != UpdateService.CurrentVersion)
        {
            Config.LastVersion = UpdateService.CurrentVersion.ToString();
            JustUpdated = Save() && !firstRun && (!known || last < UpdateService.CurrentVersion);
        }
        Log.Info($"Settings: fov={Config.Fov}, aim={Config.AimZoom}, flinch={Config.FlinchStrength}, blur={Config.BlurStrength}, recoil={Config.RecoilStrength}, sway={Config.SwayStrength}, spread={Config.SpreadAccuracy}/{Config.SpreadAimAccuracy}/{Config.SpreadBloom}, crosshair={Config.CrosshairSize}/{Config.CrosshairOpacity}/{Config.CrosshairStyle}");
    }

    public static async Task FindGameAsync()
    {
        string? picked = Config.GameDir;
        string? found = await Task.Run(() => GameLocator.IsGameFolder(picked) ? picked : GameLocator.FindGame());
        Log.Info("Game folder: " + (found ?? "not found"));
        await SetGameDirAsync(found);
        await LookForGameAsync();
        GameTimer.Start();
    }

    public static void RememberGameDir(string gameDir)
    {
        Config.GameDir = gameDir;
        Save();
    }

    public static async Task SetGameDirAsync(string? gameDir)
    {
        await RefreshAsync(gameDir);

        // The game reads config.cfg before its first frame, so when it exists
        // it is the truth about the intro, not the ini.
        if (IntroOption.ConfigPath(gameDir) is string path && File.Exists(path))
        {
            Config.SkipIntro = IntroOption.IsSkipped(gameDir);
            ValuesReplaced?.Invoke();
        }

        Log.Info($"Installed mod: {State?.ModVersion ?? "none"}, bundled: {State?.BundledVersion ?? "missing"}, renderer: {State?.Renderer}, ReShade: {State?.ReShade}");
    }

    public static Task RefreshAsync() => RefreshAsync(State?.GameDir);

    private static async Task RefreshAsync(string? gameDir)
    {
        InstallState state = await Task.Run(() => { lock (DiskGate) return Read(gameDir); });
        if (state == State) return;
        State = state;
        StateChanged?.Invoke();
    }

    private static InstallState Read(string? gameDir)
    {
        var owner = RuntimeInstaller.Owner(gameDir);
        Renderer renderer = owner switch
        {
            RuntimeInstaller.D3d9Owner.DgVoodoo => Renderer.Direct3D11,
            RuntimeInstaller.D3d9Owner.Dxvk => Renderer.Vulkan,
            RuntimeInstaller.D3d9Owner.SomethingElse => Renderer.Unknown,
            _ => Renderer.Direct3D9,
        };
        string? version = renderer switch
        {
            Renderer.Direct3D11 => RuntimeInstaller.D3d11Version(gameDir),
            Renderer.Vulkan => RuntimeInstaller.DxvkVersion(gameDir),
            _ => null,
        };

        return new InstallState(
            gameDir,
            RuntimeInstaller.ProxyVersion(gameDir),
            RuntimeInstaller.BundledVersion,
            renderer,
            version,
            RuntimeInstaller.InstalledMode(gameDir) != RuntimeInstaller.ReShadeMode.None,
            RuntimeInstaller.ReShadeVersion(gameDir),
            RuntimeInstaller.ReShadeBlocker(gameDir),
            CoopConfig.Read(gameDir));
    }

    public static void Touch()
    {
        _undo = null;
        ValuesChanged?.Invoke();
        SaveTimer.Stop();
        SaveTimer.Start();
    }

    public static void ApplyPreset(Preset preset)
    {
        ModConfig before = Config.Copy();
        if (!Presets.All.Any(p => before.MatchesFeatureValues(p.Values))) _own = before;
        Config.CopyFeatureValuesFrom(preset.Values);
        Replaced();
        _undo = before;
        Log.Info("Preset applied: " + preset.Name);
        Tell(preset.Name + " applied", "Undo", Undo);
    }

    public static bool RestoreOwn()
    {
        if (_own is null) return false;
        Config.CopyFeatureValuesFrom(_own);
        _undo = null;
        Replaced();
        return true;
    }

    private static void Undo()
    {
        if (_undo is null) return;
        Config.CopyFeatureValuesFrom(_undo);
        _undo = null;
        Replaced();
        Log.Info("Preset undone.");
    }

    private static void Replaced()
    {
        ValuesReplaced?.Invoke();
        ValuesChanged?.Invoke();
        SaveTimer.Stop();
        Save();
    }

    /// <summary>Writes a pending change now instead of when the timer runs out.</summary>
    public static void Flush()
    {
        if (!SaveTimer.IsEnabled) return;
        SaveTimer.Stop();
        Save();
    }

    private static bool Save()
    {
        try
        {
            Config.Save();
            Saved?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail("Couldn't save your settings", ex);
            return false;
        }
    }

    /// <summary>Nothing is on screen while minimised, so stop looking for the game.</summary>
    public static void Pause(bool paused)
    {
        if (paused)
        {
            GameTimer.Stop();
            return;
        }
        GameTimer.Start();
        _ = LookForGameAsync();
    }

    private static async Task LookForGameAsync()
    {
        if (_looking || GameRunning) return;
        _looking = true;
        try
        {
            Process? game = await Task.Run(FindProcess);
            if (game is null) return;

            using (game)
            {
                SetRunning(true);
                try { await game.WaitForExitAsync(); }
                catch (Win32Exception)
                {
                    // An elevated game can't be waited on.
                    while (await Task.Run(IsRunning)) await Task.Delay(2000);
                }
            }

            SetRunning(false);
            // The game rewrites config.cfg when it exits.
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Warn("Lost track of the game: " + ex.Message);
            SetRunning(false);
        }
        finally
        {
            _looking = false;
        }
    }

    private static void SetRunning(bool running)
    {
        if (GameRunning == running) return;
        GameRunning = running;
        Log.Info(running ? "Game started." : "Game stopped.");
        StateChanged?.Invoke();
    }

    private static Process? FindProcess()
    {
        Process[] all = Process.GetProcessesByName("iw5sp");
        for (int i = 1; i < all.Length; ++i) all[i].Dispose();
        return all.Length > 0 ? all[0] : null;
    }

    private static bool IsRunning()
    {
        using Process? game = FindProcess();
        return game is not null;
    }

    /// <summary>True, with a message, when the game holds its files open.</summary>
    public static bool BlockedByGame()
    {
        if (!IsRunning()) return false;
        Log.Warn("Blocked because the game is running.");
        Problem?.Invoke("Close Modern Warfare 3 first");
        return true;
    }

    // Controls switch off while a change runs, and WPF drops the keyboard focus with them.
    private static void ReturnFocus(UIElement? focused)
    {
        if (focused is { IsEnabled: true, IsVisible: true } && Keyboard.FocusedElement is null or Window) focused?.Focus();
    }

    /// <summary>Runs one change to the game folder off the UI thread.</summary>
    public static async Task<bool> ChangeAsync(string log, string failure, Action<string> change, string? done = null)
    {
        if (State?.GameDir is not string gameDir || Busy || BlockedByGame()) return false;

        var focused = Keyboard.FocusedElement as UIElement;
        Busy = true;
        StateChanged?.Invoke();
        Log.Info(log);
        try
        {
            await Task.Run(() => { lock (DiskGate) change(gameDir); });
            if (done is not null) Tell(done);
            return true;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Fail(failure, ex);
            return false;
        }
        finally
        {
            Busy = false;
            await RefreshAsync();
            StateChanged?.Invoke();
            ReturnFocus(focused);
        }
    }

    public static Task<bool> InstallModAsync()
    {
        bool update = State?.UpdatePending == true;
        return ChangeAsync(update ? "Mod update requested." : "Mod install requested.", "Couldn't install the mod",
            dir => RuntimeInstaller.InstallProxy(dir), update ? "Mod updated" : "Mod installed");
    }

    public static Task<bool> RemoveModAsync() =>
        ChangeAsync("Mod remove requested.", "Couldn't remove the mod",
            dir => RuntimeInstaller.RemoveProxy(dir), "Mod removed");

    /// <summary>
    /// Downloads the wanted renderer before touching the current one, so a
    /// failed download leaves the game as it was.
    /// </summary>
    public static async Task SwitchRendererAsync(Renderer wanted, IProgress<double> progress, CancellationToken token)
    {
        if (State is not { GameDir: string gameDir } || Busy || BlockedByGame()) return;

        var focused = Keyboard.FocusedElement as UIElement;
        Busy = true;
        StateChanged?.Invoke();
        Log.Info("Renderer change requested: " + wanted + ".");
        string work = Path.Combine(Path.GetTempPath(), "MW3Mod", "renderer");
        try
        {
            string? dll = null, conf = null;
            if (wanted != Renderer.Direct3D9)
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
                if (wanted == Renderer.Vulkan)
                {
                    var release = await DxvkDownloader.FindLatestAsync(http, token);
                    dll = await DxvkDownloader.DownloadAsync(http, release, work, progress, token);
                }
                else
                {
                    var release = await DgVoodooDownloader.FindLatestAsync(http, token);
                    var payload = await DgVoodooDownloader.DownloadAsync(http, release, work, progress, token);
                    (dll, conf) = (payload.Dll, payload.Conf);
                }
            }

            await Task.Run(() => { lock (DiskGate) RuntimeInstaller.ReplaceRenderer(gameDir, dll, conf); });
            Tell("Renderer changed");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Log.Info("Renderer download cancelled.");
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Fail("Couldn't change the renderer", ex);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Temporary files left behind: " + ex.Message); }
            Busy = false;
            await RefreshAsync();
            StateChanged?.Invoke();
            ReturnFocus(focused);
        }
    }

    public static void Tell(string text, string? action = null, Action? run = null) => Notice?.Invoke(text, action, run);

    public static void Fail(string title, Exception ex)
    {
        Log.Error(title, ex);
        Problem?.Invoke(title + ". " + ex.Message);
    }

    private static bool IsExpected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException
            or JsonException or TaskCanceledException or InvalidDataException;
}
