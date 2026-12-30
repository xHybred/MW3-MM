using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace MW3ModManager;

/// <summary>Finds, downloads and starts manager updates.</summary>
internal static class Updater
{
    private static CancellationTokenSource? _cancel;
    private static UpdateDownload? _downloaded;

    public static ReleaseInfo? Available { get; private set; }

    public static string Status { get; private set; } = "";

    public static bool Busy => _cancel is not null;

    public static event Action? Changed;

    public static void Cancel() => _cancel?.Cancel();

    public static Task CheckAsync() => RunAsync("Couldn't check for updates", async token =>
    {
        Say("Looking for updates...");
        using HttpClient http = UpdateService.CreateHttpClient();
        ReleaseInfo release = await UpdateService.FindLatestAsync(http, token);
        bool newer = UpdateService.IsNewer(release);
        Available = newer ? release : null;
        Log.Info(newer ? "Update available: " + release.Tag + "." : "Up to date.");
        Say(newer ? $"Version {release.Version.ToString(3)} is out" : "Up to date");
    });

    public static Task InstallAsync() => RunAsync("Couldn't install the update", async token =>
    {
        if (Available is null) return;

        if (_downloaded is null || !File.Exists(_downloaded.Path) ||
            !UpdateService.HashFile(_downloaded.Path).Equals(_downloaded.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            using HttpClient http = UpdateService.CreateHttpClient();
            var progress = new Progress<double>(share =>
            {
                if (Busy) Say(share < 0 ? "Downloading..." : $"Downloading... {share:P0}");
            });
            Say("Downloading...");
            _downloaded = await UpdateService.DownloadAsync(http, Available, progress, token);
            Log.Info($"Update downloaded: {_downloaded.Path} (SHA-256 {_downloaded.Sha256}).");
        }

        Session.Flush();
        UpdateService.Install(_downloaded.Path, AppContext.BaseDirectory, true);
        Log.Info("Update installer started.");
        Application.Current.Shutdown();
    });

    private static async Task RunAsync(string failure, Func<CancellationToken, Task> work)
    {
        if (Busy) return;
        string before = Status;
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        try
        {
            await work(cancel.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Status = before;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log.Warn("Update cancelled.");
            Status = before;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException or InvalidDataException or OperationCanceledException or Win32Exception)
        {
            Log.Error(failure, ex);
            Status = failure + ". " + ex.Message;
        }
        finally
        {
            _cancel = null;
            Changed?.Invoke();
        }
    }

    private static void Say(string status)
    {
        Status = status;
        Changed?.Invoke();
    }
}
