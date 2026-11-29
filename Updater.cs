using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace XM2wBattery;

internal sealed record UpdateInfo(Version Version, string Tag, string PageUrl, string? ZipUrl);

/// <summary>Checks the GitHub releases of this project and can install a newer version.</summary>
internal static class Updater
{
    public const string Repo = "BockwurstWilly/XM2w-4k-v2-Windows-Tray";
    public static string ReleasesPage => $"https://github.com/{Repo}/releases";

    public static Version Current
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }
    }

#if SELFCONTAINED
    private const string AssetSuffix = "-win-x64.zip";
#else
    private const string AssetSuffix = "-win-x64-small.zip";
#endif

    private static HttpClient Client()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"XM2wBatteryTray/{Current}");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    /// <summary>Returns the latest release if it is newer than this version, otherwise null.</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        using var c = Client();
        using var doc = JsonDocument.Parse(await c.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return null;
        string? zip = null;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (name.EndsWith(AssetSuffix, StringComparison.OrdinalIgnoreCase)) zip = a.GetProperty("browser_download_url").GetString();
        }
        var info = new UpdateInfo(v, tag, root.GetProperty("html_url").GetString() ?? ReleasesPage, zip);
        return v > Current ? info : null;
    }

    /// <summary>
    /// Downloads the release zip, then starts a small script that waits for this process to exit,
    /// replaces the exe and starts the new version. The caller must exit the app afterwards.
    /// </summary>
    public static async Task InstallAsync(UpdateInfo info)
    {
        if (info.ZipUrl is null) throw new InvalidOperationException("The release has no matching download.");
        var exePath = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown program path.");
        var dir = Path.Combine(Path.GetTempPath(), "XM2wBatteryUpdate");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);

        var zipPath = Path.Combine(dir, "update.zip");
        using (var c = Client())
        using (var s = await c.GetStreamAsync(info.ZipUrl))
        using (var f = File.Create(zipPath))
            await s.CopyToAsync(f);

        var extract = Path.Combine(dir, "new");
        ZipFile.ExtractToDirectory(zipPath, extract);
        var newExe = Path.Combine(extract, "XM2wBattery.exe");
        if (!File.Exists(newExe) || new FileInfo(newExe).Length < 50_000)
            throw new InvalidDataException("The download does not contain XM2wBattery.exe.");

        int pid = Environment.ProcessId;
        var script = Path.Combine(dir, "update.cmd");
        File.WriteAllText(script,
            "@echo off\r\n" +
            ":wait\r\n" +
            $"tasklist /fi \"PID eq {pid}\" /nh | find \"{pid}\" >nul && (ping -n 2 127.0.0.1 >nul & goto wait)\r\n" +
            $"copy /y \"{newExe}\" \"{exePath}\" >nul || (ping -n 3 127.0.0.1 >nul & copy /y \"{newExe}\" \"{exePath}\" >nul)\r\n" +
            $"start \"\" \"{exePath}\"\r\n");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
    }

    public static void OpenPage(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
